using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class PlayersInTeamController : BaseApiController
    {
        // GET: api/PlayersInTeam  (body: team_id)
        // Returns the players that are currently in the team (empty slots are skipped; they used to crash the request).
        public HttpResponseMessage Get(JObject teamData)
        {
            try
            {
                int? teamId = Int(teamData, "team_id");
                if (teamId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "no Data recieved");
                if (!CanSeeTeam(teamId.Value)) return Forbidden();

                Fantasy_team fs = db.Fantasy_team.FirstOrDefault(f => f.team_id == teamId.Value);
                if (fs == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Team not found");

                List<int?> slots = new List<int?> { fs.player1, fs.player2, fs.player3, fs.player4 };
                List<int> ids = slots.Where(i => i != null).Select(i => i.Value).Distinct().ToList();

                var byId = db.Player.Where(p => ids.Contains(p.user_id)).ToList().ToDictionary(p => p.user_id);
                var managers = new HashSet<int>(db.Listed_in.Where(l => l.league_id == fs.league_id && l.is_manager && ids.Contains(l.user_id)).Select(l => l.user_id));

                var playersInTeam = slots.Where(i => i != null && byId.ContainsKey(i.Value))
                    .Select(i => byId[i.Value])
                    .Select(x => new
                    {
                        x.user_id,
                        x.nickname,
                        x.picture,
                        x.player_score,
                        x.games_played,
                        x.total_wins,
                        x.total_goals_scored,
                        x.total_assists,
                        x.total_pen_missed,
                        x.total_goals_recieved,
                        league_manager = managers.Contains(x.user_id)
                    }).ToList();

                return Request.CreateResponse(HttpStatusCode.OK, new { playersInTeam }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
