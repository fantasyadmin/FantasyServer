using System;
using System.Web.Http;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using Newtonsoft.Json.Linq;
using ClassLibrary2;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    [AllowAnonymous]
    public class LogInController : BaseApiController
    {
        // POST: api/LogIn/5
        // Receives email, password. Returns OK + the user's player / league / fantasy team data.
        public HttpResponseMessage Post(JObject userData)
        {
            logger.Trace("POST - LogInController");

            try
            {
                string email = ((string)userData["email"] ?? "").Trim();
                string password = (string)userData["password"];

                if (string.IsNullOrWhiteSpace(email) || string.IsNullOrEmpty(password))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "email and password are required");

                if (LoginThrottle.IsLocked(email))
                    return Request.CreateResponse((HttpStatusCode)429, "Too many failed attempts. Try again in 15 minutes.");

                // Look the user up by email only, then verify the salted hash.
                User u1 = db.User.FirstOrDefault(u => u.email == email);

                bool ok = u1 != null && PasswordHasher.Verify(password, u1.password);
                string pending = null;
                if (u1 != null && !ok)
                {
                    // A temporary password from "forgot password" waits on the side until it is used.
                    pending = PasswordResetStore.Pending(db, u1.user_id);
                    ok = pending != null && PasswordHasher.Verify(password, pending);
                }
                bool usedTemporary = ok && pending != null;

                if (!ok)
                {
                    LoginThrottle.Failed(email);
                    logger.Info("POST - failed login for " + email);
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, "Wrong email or password");
                }

                LoginThrottle.Succeeded(email);

                if (usedTemporary)
                {
                    // The owner of the mailbox proved it: the temporary password becomes the password.
                    u1.password = pending;
                    db.SaveChanges();
                    PasswordResetStore.Clear(db, u1.user_id);
                }
                else if (PasswordHasher.NeedsRehash(u1.password))
                {
                    // Silently upgrade legacy (unsalted SHA256) hashes to PBKDF2.
                    u1.password = PasswordHasher.Hash(password);
                    db.SaveChanges();
                }

                return Respond(new ProfileService(db).Build(u1.user_id, null));
            }
            catch (Exception e)
            {
                return ServerError(e, "LogIn failed");
            }
        }
    }
}
