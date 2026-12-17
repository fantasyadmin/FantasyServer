using System;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    public class ManageFantasyTeamController : BaseApiController
    {
        // GET: api/ManageFantasyTeam  (body: team_id)
        public HttpResponseMessage Get(JObject teamData)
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

        // POST: api/ManageFantasyTeam  (body: team_id, user_id = the player to BUY)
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

        // PUT: api/ManageFantasyTeam  (body: team_id, user_id = the player to SELL)
        public HttpResponseMessage Put(JObject teamData)
        {
            try
            {
                int? teamId = Int(teamData, "team_id"), playerId = Int(teamData, "user_id");
                if (teamId == null || playerId == null) return Request.CreateResponse(HttpStatusCode.BadRequest, "team_id and user_id are required");
                if (!OwnsTeam(teamId.Value)) return Forbidden();
                return Respond(new TeamService(db, logger).Sell(teamId.Value, playerId.Value));
            }
            catch (Exception e) { return Failed(e); }
        }
    }
}
