using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    public class ManageLeagueController : BaseApiController
    {
        // GET: api/ManageLeague  (body: league_id)
        public HttpResponseMessage Get(JObject leagueData)
        {
            try
            {
                int? leagueId = (int?)leagueData["league_id"];
                if (leagueId != null && !IsMember(leagueId.Value)) return Forbidden();
                League l1 = leagueId == null ? null : db.League.FirstOrDefault(l => l.league_id == leagueId.Value);
                if (l1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Could not find League");

                var usres_in_league = LeagueMembers(l1.league_id);
                Listed_in manager = db.Listed_in.FirstOrDefault(l => l.league_id == l1.league_id && l.is_manager);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    l1.league_id,
                    l1.league_name,
                    l1.league_picture,
                    l1.league_rules,
                    usres_in_league,
                    user_id = manager == null ? (int?)null : manager.user_id
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // POST: api/ManageLeague  (body: league_id, user_id)  - add a player to a league
        public HttpResponseMessage Post(JObject leagueData)
        {
            try
            {
                int? leagueId = (int?)leagueData["league_id"];
                int? userId = (int?)leagueData["user_id"];
                if (leagueId == null || userId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id and user_id are required");

                if (!IsSelf(userId))
                    return Forbidden();

                Player p1 = db.Player.FirstOrDefault(p => p.user_id == userId.Value);
                League l1 = db.League.FirstOrDefault(l => l.league_id == leagueId.Value);
                if (p1 == null || l1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Player or League not found");

                if (db.Listed_in.Any(x => x.league_id == l1.league_id && x.user_id == p1.user_id))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Player is already a member of this league");

                db.Listed_in.Add(new Listed_in
                {
                    league_id = l1.league_id,
                    user_id = p1.user_id,
                    nickname = p1.nickname,
                    registration_date = DateTime.Now
                });
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    l1.league_id,
                    l1.league_name,
                    l1.league_picture,
                    l1.league_rules,
                    l1.invite_url,
                    usres_in_league = LeagueMembers(l1.league_id)
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // PUT: api/ManageLeague  (body: league_id) - clears the invite link of ONE league.
        // (It used to wipe the invite link of EVERY league in the database for any caller.)
        public HttpResponseMessage Put(JObject leagueData)
        {
            try
            {
                int? leagueId = (int?)leagueData["league_id"];
                League l1 = leagueId == null ? null : db.League.FirstOrDefault(l => l.league_id == leagueId.Value);
                if (l1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Could not find League");
                if (!IsManager(l1.league_id))
                    return Forbidden();

                l1.invite_url = "";
                db.SaveChanges();
                return Request.CreateResponse(HttpStatusCode.OK, "Victory", JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // DELETE: api/ManageLeague  (body: league_id, user_id) - remove a player from a league
        public HttpResponseMessage Delete(JObject leagueData)
        {
            try
            {
                int? leagueId = Int(leagueData, "league_id"), userId = Int(leagueData, "user_id");
                if (leagueId == null || userId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id and user_id are required");
                if (!IsSelf(userId) && !IsManager(leagueId.Value))
                    return Forbidden();
                return Respond(new LeagueService(db, logger).Leave(leagueId.Value, userId.Value));
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        private object LeagueMembers(int leagueId)
        {
            return new LeagueService(db, logger).Members(leagueId);
        }
    }
}
