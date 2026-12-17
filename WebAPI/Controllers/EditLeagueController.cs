using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class EditLeagueController : BaseApiController
    {
        // POST: api/EditLeague  (body: league_id + any of league_name, league_picture, invite_url, league_rules)
        // Empty / missing text fields mean "keep the current value".
        public HttpResponseMessage Post(JObject leagueData)
        {
            try
            {
                int? leagueId = Int(leagueData, "league_id");
                League l1 = leagueId == null ? null : db.League.FirstOrDefault(l => l.league_id == leagueId.Value);
                if (l1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Could not find League");

                if (!IsManager(l1.league_id))
                    return Forbidden();

                string name = (string)leagueData["league_name"];
                string picture = (string)leagueData["league_picture"];
                string invite = (string)leagueData["invite_url"];

                if (!string.IsNullOrEmpty(name)) l1.league_name = name;
                if (!string.IsNullOrEmpty(picture)) l1.league_picture = picture;
                if (!string.IsNullOrEmpty(invite)) l1.invite_url = invite;
                if (leagueData["league_rules"] != null) l1.league_rules = (string)leagueData["league_rules"];
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK, new
                {
                    l1.league_id,
                    l1.league_name,
                    l1.league_picture,
                    l1.league_rules,
                    l1.invite_url
                }, JsonMediaTypeFormatter.DefaultMediaType);
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
