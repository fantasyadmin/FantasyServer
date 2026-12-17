using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class ChangeResultsController : BaseApiController
    {
        // POST: api/ChangeResults  (body: user_id, match_id + the new result values)
        public HttpResponseMessage Post(JObject matchData)
        {
            try
            {
                int? userId = Int(matchData, "user_id"), matchId = Int(matchData, "match_id");
                if (userId == null || matchId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "user_id and match_id are required");

                Active_in ac1 = db.Active_in.FirstOrDefault(a => a.user_id == userId.Value && a.match_id == matchId.Value);
                if (ac1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Match results were not found");

                if (!IsManager(ac1.league_id))
                    return Forbidden();

                // Approved results are already counted in the player's totals and the fantasy points.
                if (ac1.apporval_status != 0)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "These results were already approved and can't be edited");

                string invalid = InvalidResults(matchData);
                if (invalid != null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, invalid);

                Active_in incoming = matchData.ToObject<Active_in>();
                ac1.assists = incoming.assists;
                ac1.goals_recieved = incoming.goals_recieved;
                ac1.goals_scored = incoming.goals_scored;
                ac1.match_color = incoming.match_color;
                ac1.pen_missed = incoming.pen_missed;
                if (matchData["wins"] != null) ac1.wins = incoming.wins;
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    ac1.user_id,
                    ac1.match_id,
                    ac1.league_id,
                    ac1.wins,
                    ac1.pen_missed,
                    ac1.match_color,
                    ac1.goals_scored,
                    ac1.goals_recieved,
                    ac1.assists
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
