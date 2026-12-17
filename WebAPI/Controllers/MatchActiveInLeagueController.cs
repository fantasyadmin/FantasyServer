using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class MatchActiveInLeagueController : BaseApiController
    {
        // POST: api/MatchActiveInLeague  (body: league_id) - result forms that wait for the manager's approval
        public HttpResponseMessage Post(JObject matchData)
        {
            try
            {
                int? leagueId = Int(matchData, "league_id");
                if (leagueId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id is required");

                if (!IsManager(leagueId.Value))
                    return Forbidden();

                var m1 = db.Active_in.Where(a => a.league_id == leagueId.Value && a.apporval_status == 0)
                    .Select(x => new { x.match_id, x.league_id, x.user_id, x.wins, x.assists, x.goals_recieved, x.goals_scored, x.match_color, x.pen_missed })
                    .ToList();

                return Request.CreateResponse(HttpStatusCode.OK, new { m1 }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
