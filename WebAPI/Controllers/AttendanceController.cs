using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    /// <summary>"Am I coming?" for a match (status yes / no / none) and the live roster of answers.</summary>
    public class AttendanceController : BaseApiController
    {
        // POST: api/Attendance  (body: match_id, status = yes | no | none)
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                int? me = CurrentUserId; int? matchId = Int(body, "match_id");
                string status = ((string)body["status"] ?? "").Trim().ToLowerInvariant();
                if (me == null) return Forbidden();
                if (matchId == null || (status != "yes" && status != "no" && status != "none"))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "match_id and status (yes, no or none) are required");

                AttendanceStore.EnsureSchema(db);
                var m = db.Match.FirstOrDefault(x => x.match_id == matchId.Value);
                if (m == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found");
                if (!db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == m.league_id)) return Forbidden();
                if (m.match_date.Date + m.match_time < DateTime.Now)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "The match already started");

                AttendanceStore.SetStatus(db, m.match_id, me.Value, status);
                return Request.CreateResponse(HttpStatusCode.OK, AttendanceStore.Roster(db, m, me.Value, IsManager(m.league_id)), JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e) { return ServerError(e, "Attendance failed"); }
        }
    }

    public class RosterController : BaseApiController
    {
        // POST: api/Roster  (body: match_id)
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                int? me = CurrentUserId; int? matchId = Int(body, "match_id");
                if (me == null) return Forbidden();
                if (matchId == null) return Request.CreateResponse(HttpStatusCode.BadRequest, "match_id is required");

                AttendanceStore.EnsureSchema(db);
                var m = db.Match.FirstOrDefault(x => x.match_id == matchId.Value);
                if (m == null) return Request.CreateResponse(HttpStatusCode.NotFound, "Match was not found");
                if (!db.Listed_in.Any(l => l.user_id == me.Value && l.league_id == m.league_id)) return Forbidden();

                return Request.CreateResponse(HttpStatusCode.OK, AttendanceStore.Roster(db, m, me.Value, IsManager(m.league_id)), JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e) { return ServerError(e, "Roster failed"); }
        }
    }
}
