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
    public class MatchController : BaseApiController
    {
        // GET: api/Match  (body: match_id)
        public HttpResponseMessage Get(JObject matchData)
        {
            try
            {
                Match m1 = Find(matchData, out HttpResponseMessage error);
                if (error != null) return error;

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    m1.match_id,
                    m1.league_id,
                    m1.match_time,
                    matchDateStr = MatchFormat.Date(m1.match_date),
                    m1.lat,
                    m1.lng,
                    m1.team_color1,
                    m1.team_color2
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // POST: api/Match  (body: league_id, match_date, match_time, lat, lng, team_color1, team_color2) - schedule a match
        public HttpResponseMessage Post(JObject matchData)
        {
            try
            {
                int? leagueId = Int(matchData, "league_id");
                if (leagueId == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id is required");

                League l1 = db.League.FirstOrDefault(l => l.league_id == leagueId.Value);
                if (l1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "League was not found");
                if (!IsManager(l1.league_id))
                    return Forbidden();

                DateTime matchDate;
                TimeSpan matchTime;
                if (matchData["match_date"] == null || !DateTime.TryParse((string)matchData["match_date"], out matchDate))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "match_date is missing or invalid");
                if (matchData["match_time"] == null || !TimeSpan.TryParse((string)matchData["match_time"], out matchTime))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "match_time is missing or invalid");

                Match m1 = new Match
                {
                    match_date = matchDate,
                    match_time = matchTime,
                    lng = (double?)matchData["lng"],
                    lat = (double?)matchData["lat"],
                    team_color1 = (string)matchData["team_color1"],
                    team_color2 = (string)matchData["team_color2"],
                    league_id = l1.league_id
                };
                db.Match.Add(m1);
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    m1.match_id,
                    matchDateStr = m1.match_date.Day + "/" + m1.match_date.Month + "/" + m1.match_date.Year,
                    m1.match_time,
                    m1.lng,
                    m1.lat,
                    m1.team_color1,
                    m1.team_color2,
                    m1.league_id
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // PUT: api/Match  (body: match_id + any of match_date, match_time, team_color1, team_color2)
        // Only the fields that are sent are changed (a missing date used to overwrite the match with 01/01/0001).
        public HttpResponseMessage Put(JObject matchData)
        {
            try
            {
                Match m1 = Find(matchData, out HttpResponseMessage error);
                if (error != null) return error;

                if (!IsManager(m1.league_id))
                    return Forbidden();

                if (matchData["match_date"] != null)
                {
                    DateTime d;
                    if (!DateTime.TryParse((string)matchData["match_date"], out d))
                        return Request.CreateResponse(HttpStatusCode.BadRequest, "match_date is invalid");
                    m1.match_date = d;
                }
                if (matchData["match_time"] != null)
                {
                    TimeSpan t;
                    if (!TimeSpan.TryParse((string)matchData["match_time"], out t))
                        return Request.CreateResponse(HttpStatusCode.BadRequest, "match_time is invalid");
                    m1.match_time = t;
                }
                if (matchData["team_color1"] != null) m1.team_color1 = (string)matchData["team_color1"];
                if (matchData["team_color2"] != null) m1.team_color2 = (string)matchData["team_color2"];
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    m1.match_id,
                    matchDateStr = MatchFormat.Date(m1.match_date),
                    m1.match_time,
                    m1.team_color1,
                    m1.team_color2,
                    m1.league_id
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // DELETE: api/Match  (body: match_id) - deletes the match and its result forms in one save
        public HttpResponseMessage Delete(JObject matchData)
        {
            try
            {
                Match m1 = Find(matchData, out HttpResponseMessage error);
                if (error != null) return error;

                if (!IsManager(m1.league_id))
                    return Forbidden();

                db.Active_in.RemoveRange(db.Active_in.Where(ac => ac.match_id == m1.match_id).ToList());
                WebAPI.Helpers.AttendanceStore.DeleteForMatches(db, "@p0", m1.match_id);
                db.Match.Remove(m1);
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    m1.match_id,
                    matchDateStr = MatchFormat.Date(m1.match_date),
                    m1.match_time,
                    m1.lng,
                    m1.lat,
                    m1.league_id
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        private Match Find(JObject data, out HttpResponseMessage error)
        {
            error = null;
            int? matchId = Int(data, "match_id");
            if (matchId == null)
            {
                error = Request.CreateResponse(HttpStatusCode.BadRequest, "match_id is required");
                return null;
            }
            Match m1 = db.Match.FirstOrDefault(m => m.match_id == matchId.Value);
            if (m1 == null)
                error = Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found");
            return m1;
        }
    }
}
