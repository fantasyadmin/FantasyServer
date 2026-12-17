using System;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    /// <summary>Kept for the existing app: same as ManageFantasyTeam GET.</summary>
    public class GetFantasyTeamController : BaseApiController
    {
        // POST: api/GetFantasyTeam  (body: team_id)
        public HttpResponseMessage Post(JObject teamData)
        {
            try
            {
                int? teamId = Int(teamData, "team_id");
                if (teamId == null) return Request.CreateResponse(HttpStatusCode.BadRequest, "team_id is required");
                if (!CanSeeTeam(teamId.Value)) return Forbidden();
                return Respond(new TeamService(db, logger).Get(teamId.Value));
            }
            catch (Exception e) { return Failed(e); }
        }
    }
}
