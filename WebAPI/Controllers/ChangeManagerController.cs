using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class ChangeManagerController : BaseApiController
    {
        // POST: api/ChangeManager  (body: user_id [, league_id]) - make the player a manager of the caller's league
        public HttpResponseMessage Post(JObject playerData)
        {
            try
            {
                int? userId = Int(playerData, "user_id");
                if (userId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "user_id is required");

                Player p1 = db.Player.FirstOrDefault(p => p.user_id == userId.Value);
                if (p1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Player not found");

                // The nominee becomes a manager of the league(s) the CALLER manages (optionally narrowed with league_id),
                // not of every league they belong to.
                int? leagueId = Int(playerData, "league_id");
                var memberships = db.Listed_in.Where(l => l.user_id == userId.Value).ToList();
                if (leagueId != null) memberships = memberships.Where(l => l.league_id == leagueId.Value).ToList();
                if (memberships.Count == 0)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "The player is not a member of the league");

                memberships = memberships.Where(l => IsManager(l.league_id)).ToList();
                if (memberships.Count == 0)
                    return Forbidden();

                foreach (var m in memberships) m.is_manager = true;
                p1.league_manager = true;   // legacy flag = "manages at least one league"
                db.SaveChanges();
                return Request.CreateResponse(HttpStatusCode.OK);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
