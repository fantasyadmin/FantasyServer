using System;
using System.Web.Http;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using ClassLibrary2;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    [AllowAnonymous]
    public class RegisterController : BaseApiController
    {
        private const int MinPasswordLength = 7;
        private const int MaxNicknameLength = 25; // Player.nickname is nvarchar(25) in the DB

        // POST: api/Register
        // Receives email, password, nickname, confirmation_code and (optionally) league_id to join.
        // Everything is created in ONE transaction: either the whole user/player/team exists or nothing does.
        public HttpResponseMessage Post(JObject userData)
        {
            logger.Trace("POST - RegisterController");

            try
            {
                string email = ((string)userData["email"] ?? "").Trim();
                string password = (string)userData["password"];
                string nickname = (string)userData["nickname"];
                int? code = (int?)userData["confirmation_code"];
                int? leagueId = (int?)userData["league_id"];

                if (email.Length == 0 || email.Length > 50 || string.IsNullOrEmpty(password) || string.IsNullOrWhiteSpace(nickname) || code == null)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "email, password, nickname and confirmation_code are required");

                nickname = nickname.Trim();
                if (nickname.Length > MaxNicknameLength)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Nickname is limited to " + MaxNicknameLength + " characters");

                if (password.Length < MinPasswordLength)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Password must be at least " + MinPasswordLength + " characters");

                if (LoginThrottle.IsLocked("code:" + email))
                    return Request.CreateResponse((HttpStatusCode)429, "Too many failed attempts. Try again in 15 minutes.");

                // Codes are single-use, expire after an hour, and 5 wrong tries lock the address for 15 minutes.
                bool validCode = db.Database.SqlQuery<int>(
                    "SELECT COUNT(*) FROM Confirm WHERE email = @p0 AND confirmation_code = @p1 AND created_at > DATEADD(HOUR, -1, SYSUTCDATETIME())",
                    email, code.Value).Single() > 0;
                if (!validCode)
                {
                    LoginThrottle.Failed("code:" + email);
                    logger.Info("Invalid confirmation code for " + email);
                    return Request.CreateResponse(HttpStatusCode.NotFound, "Invalid Confirmation Code");
                }

                if (db.User.Any(a => a.email == email))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Email already exist");

                League existing = leagueId == null ? null : db.League.FirstOrDefault(l => l.league_id == leagueId.Value);

                // A league number that does not exist used to silently create a new, empty league instead.
                if (leagueId != null && leagueId.Value != 0 && existing == null)
                    return Request.CreateResponse(HttpStatusCode.NotFound, "League was not found");

                using (var tx = db.Database.BeginTransaction())
                {
                    try
                    {
                        User u = new User { email = email, password = PasswordHasher.Hash(password) };
                        db.User.Add(u);
                        db.SaveChanges();

                        Player p = new Player { nickname = nickname, user_id = u.user_id, league_manager = existing == null, player_score = GameEconomy.StartPrice };
                        db.Player.Add(p);

                        League league = existing;
                        if (league == null)
                        {
                            league = new League { league_name = "", invite_url = "" };
                            db.League.Add(league);
                        }
                        db.SaveChanges();

                        db.Listed_in.Add(new Listed_in
                        {
                            league_id = league.league_id,
                            user_id = p.user_id,
                            nickname = p.nickname,
                            registration_date = DateTime.Now,
                            is_manager = existing == null   // the creator of a new league manages it
                        });
                        db.Fantasy_team.Add(new Fantasy_team { user_id = p.user_id, league_id = league.league_id, team_budget = GameEconomy.StartingBudget });

                        // The confirmation code is single-use.
                        db.Confirm.RemoveRange(db.Confirm.Where(c => c.email == email).ToList());
                        db.SaveChanges();

                        tx.Commit();

                        return Request.CreateResponse(HttpStatusCode.OK, new { u.user_id, p.nickname, league.league_id, token = JwtToken.Create(u.user_id) }, JsonMediaTypeFormatter.DefaultMediaType);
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
                return ServerError(e, "Register failed");
            }
        }
    }
}
