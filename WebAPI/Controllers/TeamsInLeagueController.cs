using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class TeamsInLeagueController : BaseApiController
    {
        // POST: api/TeamsInLeague  (body: league_id)
        // Returns every fantasy team of the league with its (up to) four players.
        // Two queries in total (it used to run four extra queries for every team).
        public HttpResponseMessage Post(JObject teamData)
        {
            try
            {
                int? leagueId = Int(teamData, "league_id");
                if (leagueId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id is required");                if (!IsMember(leagueId.Value)) return Forbidden();

                var teams = db.Fantasy_team.Where(a => a.league_id == leagueId.Value)
                    .Select(x => new { x.user_id, x.team_id, x.league_id, x.team_points, x.team_budget, x.player1, x.player2, x.player3, x.player4 })
                    .ToList();

                List<int> ids = teams.SelectMany(t => new int?[] { t.player1, t.player2, t.player3, t.player4 })
                    .Where(i => i != null).Select(i => i.Value).Distinct().ToList();

                var managerIds = new HashSet<int>(db.Listed_in.Where(l => l.league_id == leagueId.Value && l.is_manager).Select(l => l.user_id));

                var cards = db.Player.Where(p => ids.Contains(p.user_id)).Select(x => new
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
                    league_manager = managerIds.Contains(x.user_id)
                }).ToList().ToDictionary(c => c.user_id);

                // Same shape as before: every slot is an array holding the player (or empty).
                Func<int?, object[]> slot = id => id != null && cards.ContainsKey(id.Value) ? new object[] { cards[id.Value] } : new object[0];

                var result = teams.Select(item => new
                {
                    item.user_id,
                    item.team_id,
                    item.league_id,
                    item.team_points,
                    item.team_budget,
                    pl1 = slot(item.player1),
                    pl2 = slot(item.player2),
                    pl3 = slot(item.player3),
                    pl4 = slot(item.player4)
                }).ToList();

                return Request.CreateResponse(HttpStatusCode.OK, result, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
