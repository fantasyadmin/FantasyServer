using System;
using System.Linq;
using System.Net;
using System.Security.Claims;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;
using System.Web.Http;
using ClassLibrary2;
using NLog;

namespace WebAPI.Controllers
{
    /// <summary>
    /// Base class for all API controllers: one DbContext per request that is always disposed,
    /// and an error helper that logs the exception but never leaks stack traces to the client.
    /// </summary>
    public abstract class BaseApiController : ApiController
    {
        protected static readonly Logger logger = LogManager.GetCurrentClassLogger();

        protected readonly bgroup89_prod_Entities db = new bgroup89_prod_Entities();

        protected HttpResponseMessage ServerError(Exception e, string context)
        {
            // A number sent as text or a broken body is the caller's mistake, not ours: answer 400, not 500.
            if (IsBadInput(e))
            {
                logger.Info("Bad input (" + context + "): " + e.Message);
                return Request.CreateResponse(HttpStatusCode.BadRequest, "The request data is invalid");
            }
            logger.Error(e, context);
            return Request.CreateResponse(HttpStatusCode.InternalServerError, "Something went wrong, please try again later");
        }

        // ---------- who is calling, and what may they do ----------
        // When Auth.Enforce is "false" (rollout mode) these checks pass, exactly like before authentication existed.

        /// <summary>The user id from the JWT, or null when the caller is anonymous.</summary>
        protected int? CurrentUserId
        {
            get
            {
                var principal = User as ClaimsPrincipal;
                Claim claim = principal == null ? null : principal.FindFirst(ClaimTypes.NameIdentifier);
                int id;
                return claim != null && int.TryParse(claim.Value, out id) ? id : (int?)null;
            }
        }

        /// <summary>The caller is this user (a player may only change their own data).</summary>
        protected bool IsSelf(int? userId)
        {
            return !AuthSettings.Enforce || (CurrentUserId != null && CurrentUserId == userId);
        }

        /// <summary>The caller is a manager OF THIS LEAGUE (the flag belongs to the membership, not to the player).</summary>
        protected bool IsManager(int leagueId)
        {
            if (!AuthSettings.Enforce) return true;
            int? me = CurrentUserId;
            return me != null && db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == leagueId && l.is_manager);
        }

        /// <summary>The fantasy team belongs to the caller.</summary>
        protected bool OwnsTeam(int teamId)
        {
            if (!AuthSettings.Enforce) return true;
            int? me = CurrentUserId;
            return me != null && db.Fantasy_team.Any(t => t.team_id == teamId && t.user_id == me.Value);
        }

        /// <summary>The mail server refused or could not be reached: a temporary problem, said as such (502).</summary>
        /// <summary>The caller belongs to this league (any member may read the league's teams, matches and players).</summary>
        protected bool IsMember(int leagueId)
        {
            if (!AuthSettings.Enforce) return true;
            int? me = CurrentUserId;
            return me != null && db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == leagueId);
        }

        /// <summary>The caller may look at this fantasy team: it belongs to one of the caller's leagues.</summary>
        protected bool CanSeeTeam(int teamId)
        {
            if (!AuthSettings.Enforce) return true;
            int? me = CurrentUserId;
            return me != null && db.Fantasy_team.Any(t => t.team_id == teamId && db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == t.league_id));
        }

        /// <summary>The caller and this player play in at least one league together (or it is the caller).</summary>
        protected bool SharesLeagueWith(int userId)
        {
            if (!AuthSettings.Enforce) return true;
            int? me = CurrentUserId;
            if (me == null) return false;
            if (me.Value == userId) return true;
            return db.Listed_in.Any(a => a.user_id == me.Value && db.Listed_in.Any(b => b.user_id == userId && b.league_id == a.league_id));
        }

        protected HttpResponseMessage MailFailed(Exception e)
        {
            logger.Error(e, "Sending mail failed in " + GetType().Name);
            return Request.CreateResponse(HttpStatusCode.BadGateway, "Could not send the email");
        }

        protected HttpResponseMessage Forbidden()
        {
            return Request.CreateResponse(HttpStatusCode.Forbidden, "You are not allowed to do this");
        }

        /// <summary>Reads an optional integer property from the request body (null when missing).</summary>
        protected static int? Int(JObject body, string key)
        {
            return body == null ? null : (int?)body[key];
        }

        protected HttpResponseMessage Respond(ServiceResult result)
        {
            return Request.CreateResponse(result.Status, result.Body, JsonMediaTypeFormatter.DefaultMediaType);
        }

        /// <summary>
        /// Turns an unexpected exception into an honest answer: malformed input (a number sent as text, a broken body)
        /// is the caller's mistake (400), anything else is ours (500). The details are logged, never sent.
        /// </summary>
        protected HttpResponseMessage Failed(Exception e)
        {
            if (IsBadInput(e))
            {
                logger.Info("Bad input in " + GetType().Name + ": " + e.Message);
                return Request.CreateResponse(HttpStatusCode.BadRequest, "The request data is invalid");
            }
            return ServerError(e, "Request failed in " + GetType().Name);
        }

        private static bool IsBadInput(Exception e)
        {
            for (Exception x = e; x != null; x = x.InnerException)
                if (x is FormatException || x is InvalidCastException || x is OverflowException
                    || x is Newtonsoft.Json.JsonException)
                    return true;
            return false;
        }

        /// <summary>Result numbers a player reports for one match: whole, non-negative and realistic.</summary>
        protected static string InvalidResults(JObject body)
        {
            foreach (string key in new[] { "wins", "goals_scored", "assists", "pen_missed", "goals_recieved" })
            {
                int? v = body == null ? null : (int?)body[key];
                if (v != null && (v < 0 || v > 99)) return "Results must be whole numbers between 0 and 99";
            }
            return null;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) db.Dispose();
            base.Dispose(disposing);
        }
    }
}
