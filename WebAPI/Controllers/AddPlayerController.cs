using System;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    /// <summary>Kept for the existing app: buying a player is the same operation as ManageFantasyTeam POST.</summary>
    public class AddPlayerController : BaseApiController
    {
        // POST: api/AddPlayer  (body: team_id, user_id = the player to buy)
        public HttpResponseMessage Post(JObject teamData)
        {
            try
            {
                int? teamId = Int(teamData, "team_id"), playerId = Int(teamData, "user_id");
                if (teamId == null || playerId == null) return Request.CreateResponse(HttpStatusCode.BadRequest, "team_id and user_id are required");
                if (!OwnsTeam(teamId.Value)) return Forbidden();
                return Respond(new TeamService(db, logger).Buy(teamId.Value, playerId.Value));
            }
            catch (Exception e) { return Failed(e); }
        }
    }
}
