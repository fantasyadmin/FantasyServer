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
    public class JoinLeagueController : BaseApiController
    {
        // POST: api/JoinLeague  (body: league_id)
        // A signed-in player joins one more league: a membership (never a manager) plus a fresh fantasy team.
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                int? me = CurrentUserId;
                int? leagueId = Int(body, "league_id");
                if (me == null) return Forbidden();
                if (leagueId == null || leagueId.Value <= 0)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id is required");

                Player player = db.Player.FirstOrDefault(p => p.user_id == me.Value);
                if (player == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Player was not found");

                if (!db.League.Any(l => l.league_id == leagueId.Value))
                    return Request.CreateResponse(HttpStatusCode.NotFound, "League was not found");

                if (db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == leagueId.Value))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Already a member of this league");

                using (var tx = db.Database.BeginTransaction())
                {
                    try
                    {
                        db.Listed_in.Add(new Listed_in
                        {
                            league_id = leagueId.Value, user_id = me.Value, nickname = player.nickname,
                            registration_date = DateTime.Now, is_manager = false
                        });
                        if (!db.Fantasy_team.Any(f => f.user_id == me.Value && f.league_id == leagueId.Value))
                            db.Fantasy_team.Add(new Fantasy_team { user_id = me.Value, league_id = leagueId.Value, team_budget = GameEconomy.StartingBudget, team_points = 0 });
                        db.SaveChanges();
                        tx.Commit();
                    }
                    catch { tx.Rollback(); throw; }
                }

                return Request.CreateResponse(HttpStatusCode.OK, new { league_id = leagueId.Value }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return ServerError(e, "JoinLeague failed");
            }
        }
    }
}
