using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class EditPlayerController : BaseApiController
    {
        private const int MaxPictureLength = 350; // Player.picture is nvarchar(350); we store the Cloudinary URL

        // GET: api/EditPlayer  (body: user_id)
        public HttpResponseMessage Get(JObject userData)
        {
            try
            {
                int? userId = Int(userData, "user_id");
                if (userId != null && !SharesLeagueWith(userId.Value)) return Forbidden();
                Player p = userId == null ? null : db.Player.FirstOrDefault(a => a.user_id == userId.Value);
                if (p == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Player not found");

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    p.user_id,
                    p.nickname,
                    p.picture,
                    p.games_played,
                    p.league_manager,
                    p.player_score,
                    p.total_assists,
                    p.total_goals_recieved,
                    p.total_goals_scored,
                    p.total_pen_missed,
                    p.total_wins
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // POST: api/EditPlayer  (body: user_id, picture)
        public HttpResponseMessage Post(JObject userData)
        {
            try
            {
                Player p1 = UpdatePicture(userData, out HttpResponseMessage error);
                if (error != null) return error;

                return Request.CreateResponse(HttpStatusCode.OK, new { p1.user_id, p1.nickname, p1.picture }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // PUT: api/EditPlayer  (body: user_id, picture)
        public HttpResponseMessage Put(JObject playerData)
        {
            try
            {
                Player p1 = UpdatePicture(playerData, out HttpResponseMessage error);
                if (error != null) return error;

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    p1.user_id,
                    p1.nickname,
                    p1.games_played,
                    p1.picture,
                    p1.total_assists,
                    p1.total_goals_recieved,
                    p1.total_goals_scored,
                    p1.total_pen_missed,
                    p1.total_wins
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }

        // Shared by POST and PUT. (PUT used to ignore the new picture unless the player already had one.)
        private Player UpdatePicture(JObject data, out HttpResponseMessage error)
        {
            error = null;
            int? userId = Int(data, "user_id");
            if (userId == null)
            {
                error = Request.CreateResponse(HttpStatusCode.BadRequest, "user_id is required");
                return null;
            }

            if (!IsSelf(userId))
            {
                error = Forbidden();
                return null;
            }

            Player p1 = db.Player.FirstOrDefault(p => p.user_id == userId.Value);
            if (p1 == null)
            {
                error = Request.CreateResponse(HttpStatusCode.NotFound, "Player not found");
                return null;
            }

            string picture = (string)data["picture"];
            if (picture != null && picture.Length > MaxPictureLength)
            {
                error = Request.CreateResponse(HttpStatusCode.BadRequest, "picture url is too long");
                return null;
            }

            if (!WebAPI.Helpers.CloudinarySigner.IsOurUrl(picture))
            {
                error = Request.CreateResponse(HttpStatusCode.BadRequest, "picture must be an uploaded image");
                return null;
            }

            p1.picture = string.IsNullOrEmpty(picture) ? null : picture;
            db.SaveChanges();
            return p1;
        }
    }
}
