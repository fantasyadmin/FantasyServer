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
    public class SmartCalcController : BaseApiController
    {
        // POST: api/SmartCalc  (body: user_id, match_id, apporval_status)
        // The league manager approves (1) or rejects (0 = delete) a player's match result; approving updates the player's totals and score.
        public HttpResponseMessage Post(JObject playerData)
        {
            try
            {
                int? userId = Int(playerData, "user_id"), matchId = Int(playerData, "match_id"), status = Int(playerData, "apporval_status");
                if (userId == null || matchId == null || status == null || status < 0 || status > 255)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "user_id, match_id and apporval_status are required");

                Active_in ac1 = db.Active_in.FirstOrDefault(a => a.user_id == userId.Value && a.match_id == matchId.Value);
                if (ac1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Match results were not found");

                if (!IsManager(ac1.league_id))
                    return Forbidden();

                Player p1 = db.Player.FirstOrDefault(p => p.user_id == ac1.user_id);
                if (p1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Player not found");

                if (status.Value == 0)
                {
                    if (ac1.apporval_status != 0)
                        return Request.CreateResponse(HttpStatusCode.BadRequest, "These results were already approved and can't be rejected");

                    db.Active_in.Remove(ac1);
                    db.SaveChanges();
                    return Request.CreateResponse(HttpStatusCode.OK, "Match Results for player " + p1.user_id + " and the Results form has been Deleted");
                }

                // Approving twice used to add the same match to the player's totals twice.
                if (ac1.apporval_status != 0)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "These results were already approved");

                ac1.apporval_status = (byte)status.Value;

                p1.games_played++;
                p1.total_assists += ac1.assists;
                p1.total_goals_recieved += ac1.goals_recieved;
                p1.total_goals_scored += ac1.goals_scored;
                p1.total_pen_missed += ac1.pen_missed;
                p1.total_wins += ac1.wins;

                // The price follows the player's form (max GameEconomy.MaxPriceMove per match).
                p1.player_score = GameEconomy.NextPrice(p1.player_score, p1);
                var rates = ScoreCalculator.Calculate(p1);

                // Every fantasy team of this league that owns the player earns his points for this match.
                int matchPoints = GameEconomy.MatchPoints(ac1);
                foreach (Fantasy_team team in db.Fantasy_team.Where(t => t.league_id == ac1.league_id &&
                    (t.player1 == p1.user_id || t.player2 == p1.user_id || t.player3 == p1.user_id || t.player4 == p1.user_id)).ToList())
                {
                    team.team_points += matchPoints;
                }

                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    p1.user_id,
                    p1.nickname,
                    ac1.apporval_status,
                    p1.games_played,
                    p1.total_assists,
                    p1.total_goals_recieved,
                    p1.total_goals_scored,
                    p1.total_pen_missed,
                    p1.total_wins,
                    attackRate = rates.Attack,
                    goalieRate = rates.Goalie,
                    teamPlayerRate = rates.TeamPlayer,
                    p1.player_score,
                    match_points = matchPoints
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
