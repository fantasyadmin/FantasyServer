using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    public class NextMatchController : BaseApiController
    {
        // POST: api/NextMatch  (body: league_id) - the earliest match of the league that has not started yet.
        // (Previously a match that already took place earlier today was still returned as the "next" one.)
        public HttpResponseMessage Post(JObject matchData)
        {
            try
            {
                int? leagueId = Int(matchData, "league_id");
                if (leagueId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id is required");                if (!IsMember(leagueId.Value)) return Forbidden();

                DateTime now = DateTime.Now;
                DateTime today = DateTime.Today;

                var m1 = db.Match.Where(m => m.league_id == leagueId.Value && m.match_date >= today).ToList()
                    .Select(m => new { Match = m, At = m.match_date.Date + m.match_time })
                    .Where(x => x.At >= now)
                    .OrderBy(x => x.At)
                    .Select(x => x.Match)
                    .FirstOrDefault();

                if (m1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "There is no upcoming Match in League " + leagueId);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    m1.match_id,
                    m1.league_id,
                    m1.match_time,
                    matchDateStr = m1.match_date.Day + "/" + m1.match_date.Month + "/" + m1.match_date.Year,
                    m1.lat,
                    m1.lng,
                    color1 = MatchFormat.FirstWord(m1.team_color1),
                    color2 = MatchFormat.FirstWord(m1.team_color2)
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
