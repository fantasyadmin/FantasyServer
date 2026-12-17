using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;

namespace WebAPI.Controllers
{
    public class CreateNewLeagueController : BaseApiController
    {
        // POST: api/CreateNewLeague  (body: user_id, league_name, league_picture, league_rules, invite_url)
        // The league is saved BEFORE the membership row is created (the old code used league_id = 0 at that point).
        public HttpResponseMessage Post(JObject leagueData)
        {
            try
            {
                int? userId = Int(leagueData, "user_id");
                string name = (string)leagueData["league_name"];
                if (userId == null || string.IsNullOrWhiteSpace(name))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "user_id and league_name are required");

                if (!IsSelf(userId))
                    return Forbidden();

                Player p1 = db.Player.FirstOrDefault(p => p.user_id == userId.Value);
                if (p1 == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Player not found");

                using (var tx = db.Database.BeginTransaction())
                {
                    try
                    {
                        p1.league_manager = true;

                        League l = new League
                        {
                            league_name = name,
                            league_picture = (string)leagueData["league_picture"],
                            league_rules = (string)leagueData["league_rules"],
                            invite_url = (string)leagueData["invite_url"] ?? ""
                        };
                        db.League.Add(l);
                        db.SaveChanges();

                        db.Listed_in.Add(new Listed_in
                        {
                            user_id = p1.user_id,
                            registration_date = DateTime.Now,
                            league_id = l.league_id,
                            nickname = p1.nickname,
                            is_manager = true
                        });
                        db.SaveChanges();
                        tx.Commit();

                        logger.Info("League " + l.league_id + " created by user " + p1.user_id);
                        return Request.CreateResponse(HttpStatusCode.OK, new { l.league_id, l.league_name, l.league_picture, l.league_rules }, JsonMediaTypeFormatter.DefaultMediaType);
                    }
                    catch
                    {
                        tx.Rollback();
                        throw;
                    }
                }
            }
            catch (Exception e)
            {
                return Failed(e);
            }
        }
    }
}
