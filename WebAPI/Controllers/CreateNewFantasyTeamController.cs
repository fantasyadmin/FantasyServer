using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class CreateNewFantasyTeamController : BaseApiController
    {
        private const int StartingBudget = 100;

        // POST: api/CreateNewFantasyTeam  (body: user_id, league_id)
        public HttpResponseMessage Post(JObject teamData)
        {
            try
            {
                int? userId = Int(teamData, "user_id"), leagueId = Int(teamData, "league_id");
                if (userId == null || leagueId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "user_id and league_id are required");

                if (!IsSelf(userId))
                    return Forbidden();

                if (!db.Player.Any(p => p.user_id == userId.Value))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Player with user id: " + userId + " does not exist");

                if (!db.League.Any(l => l.league_id == leagueId.Value))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "League with league id: " + leagueId + " does not exist");

                // Only members of the league get a team there (JoinLeague / Register create the membership).
                if (!db.Listed_in.Any(l => l.user_id == userId.Value && l.league_id == leagueId.Value))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Player is not a member of this league");

                // One team per player per league: return the existing one instead of creating a duplicate.
                Fantasy_team fs = db.Fantasy_team.FirstOrDefault(f => f.user_id == userId.Value && f.league_id == leagueId.Value);
                if (fs == null)
                {
                    fs = new Fantasy_team { user_id = userId.Value, league_id = leagueId.Value, team_budget = StartingBudget, team_points = 0 };
                    db.Fantasy_team.Add(fs);
                    db.SaveChanges();
                    logger.Info("Fantasy team " + fs.team_id + " created for user " + fs.user_id + " in league " + fs.league_id);
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { fs.user_id, fs.team_id, fs.league_id }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
