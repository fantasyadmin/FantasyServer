using System;
using System.Net;
using System.Net.Http;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    /// <summary>
    /// POST api/Me  (body: optional league_id) - the same payload as LogIn for the signed-in user (identified by the token).
    /// The app uses it to restore a saved session, to refresh its data and to switch between the player's leagues.
    /// It also returns a fresh token (sliding session).
    /// </summary>
    public class MeController : BaseApiController
    {
        public HttpResponseMessage Post(JObject body)
        {
            try
            {
                int? me = CurrentUserId;
                if (me == null) return Forbidden();
                return Respond(new ProfileService(db).Build(me.Value, Int(body ?? new JObject(), "league_id")));
            }
            catch (Exception e)
            {
                return ServerError(e, "Me failed");
            }
        }
    }
}
