using System;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    /// <summary>Kept for the existing app: removing a player from a league (same as ManageLeague DELETE).</summary>
    public class DeletePLController : BaseApiController
    {
        // POST: api/DeletePL  (body: league_id, user_id)
        public HttpResponseMessage Post(JObject leagueData)
        {
            try
            {
                int? leagueId = Int(leagueData, "league_id"), userId = Int(leagueData, "user_id");
                if (leagueId == null || userId == null) return Request.CreateResponse(HttpStatusCode.BadRequest, "league_id and user_id are required");
                if (!IsSelf(userId) && !IsManager(leagueId.Value))
                    return Forbidden();
                return Respond(new LeagueService(db, logger).Leave(leagueId.Value, userId.Value));
            }
            catch (Exception e) { return Failed(e); }
        }
    }
}
