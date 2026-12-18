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
    public class PlayerDiamondController : BaseApiController
    {
        // POST: api/PlayerDiamond  (body: user_id) - the player's rates for the radar chart. Nothing is saved.
        public HttpResponseMessage Post(JObject playerData)
        {
            try
            {
                int? userId = Int(playerData, "user_id");
                if (userId != null && !SharesLeagueWith(userId.Value)) return Forbidden();
                Player p1 = userId == null ? null : db.Player.FirstOrDefault(p => p.user_id == userId.Value);
                if (p1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Player Not Found, player No.: " + userId);

                var rates = ScoreCalculator.Calculate(p1);

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    p1.user_id,
                    p1.nickname,
                    attackRate = rates.Attack,
                    goalieRate = rates.Goalie,
                    teamPlayerRate = rates.TeamPlayer,
                    player_score = rates.Score
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
