using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    public class LastMatchController : BaseApiController
    {
        // POST: api/LastMatch  (body: league_id) - the most recent match of the league that already started.
        public HttpResponseMessage Post(JObject matchData)
        {
            try
            {
                int? leagueId = Int(matchData, "league_id");
                if (leagueId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id is required");                if (!IsMember(leagueId.Value)) return Forbidden();

                DateTime now = DateTime.Now;
                DateTime today = DateTime.Today;
                TimeSpan time = now - today;

                var m1 = db.Match.Where(m => m.league_id == leagueId.Value && m.match_date <= today).ToList()
                    .Select(m => new { Match = m, At = m.match_date.Date + m.match_time })
                    .Where(x => x.At <= now)
                    .OrderByDescending(x => x.At)
                    .Select(x => x.Match)
                    .FirstOrDefault();

                if (m1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "There was no Match in League " + leagueId + " that already took place");

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    m1.match_id,
                    m1.league_id,
                    m1.match_time,
                    matchDateStr = m1.match_date.Day + "/" + m1.match_date.Month + "/" + m1.match_date.Year,
                    m1.lat,
                    m1.lng,
                    color1 = MatchFormat.FirstWord(m1.team_color1),
                    color2 = MatchFormat.FirstWord(m1.team_color2),
                    time
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
