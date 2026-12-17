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
    public class ResetLeagueController : BaseApiController
    {
        // POST: api/ResetLeague  (body: league_id) - new season: clears result forms, player stats and fantasy teams of the league.
        // Everything is saved once, so a failure can no longer leave the league half reset (it used to save after every row).
        public HttpResponseMessage Post(JObject leagueData)
        {
            try
            {
                int? leagueId = Int(leagueData, "league_id");
                League l1 = leagueId == null ? null : db.League.FirstOrDefault(l => l.league_id == leagueId.Value);
                if (l1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Could not find League");

                if (!IsManager(l1.league_id))
                    return Forbidden();

                int lid = l1.league_id;

                WebAPI.Helpers.AttendanceStore.DeleteForMatches(db, "select match_id from dbo.Match where league_id=@p0", lid);
                db.Active_in.RemoveRange(db.Active_in.Where(a => a.league_id == lid).ToList());

                var memberIds = db.Listed_in.Where(p => p.league_id == lid).Select(p => p.user_id).ToList();
                foreach (Player p1 in db.Player.Where(p => memberIds.Contains(p.user_id)).ToList())
                {
                    p1.games_played = 0;
                    p1.player_score = GameEconomy.StartPrice;
                    p1.total_assists = 0;
                    p1.total_goals_recieved = 0;
                    p1.total_goals_scored = 0;
                    p1.total_pen_missed = 0;
                    p1.total_wins = 0;
                }

                foreach (Fantasy_team fs1 in db.Fantasy_team.Where(f => f.league_id == lid).ToList())
                {
                    fs1.player1 = null;
                    fs1.player2 = null;
                    fs1.player3 = null;
                    fs1.player4 = null;
                    fs1.team_budget = GameEconomy.StartingBudget;
                    fs1.team_points = 0;
                }

                db.SaveChanges();
                logger.Info("League " + lid + " was reset");

                var usres_in_league = db.Listed_in.Join(db.Fantasy_team, f => f.user_id, p => p.user_id, (f, p) => new { Listed_in = f, Fantasy_team = p })
                    .Where(fp => fp.Listed_in.league_id == lid)
                    .GroupBy(g => g.Fantasy_team.user_id)
                    .Select(x => new
                    {
                        x.FirstOrDefault().Listed_in.user_id,
                        x.FirstOrDefault().Listed_in.nickname,
                        x.FirstOrDefault().Listed_in.Player.player_score,
                        x.FirstOrDefault().Listed_in.Player.games_played,
                        x.FirstOrDefault().Listed_in.Player.total_assists,
                        x.FirstOrDefault().Listed_in.Player.total_goals_recieved,
                        x.FirstOrDefault().Listed_in.Player.total_goals_scored,
                        x.FirstOrDefault().Listed_in.Player.total_pen_missed,
                        x.FirstOrDefault().Listed_in.Player.total_wins,
                        x.FirstOrDefault().Listed_in.Player.picture,
                        x.FirstOrDefault().Fantasy_team.team_id,
                        x.FirstOrDefault().Fantasy_team.team_points
                    }).ToList();

                return Request.CreateResponse(HttpStatusCode.OK, new { usres_in_league }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
