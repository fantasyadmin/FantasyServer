using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using ClassLibrary2;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    [AllowAnonymous]
    public class ForgotPasswordController : BaseApiController
    {
        // POST: api/ForgotPassword
        // Receives email. Sends a new random password by email.
        public HttpResponseMessage Post(JObject emailData)
        {
            logger.Trace("POST - ForgotPasswordController");

            try
            {
                string email = ((string)emailData["email"] ?? "").Trim();
                if (string.IsNullOrWhiteSpace(email))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "email is required");

                // Each request sends an email: cap it per address and per caller.
                if (!RateLimit.TryHit("reset-ip:" + RateLimit.ClientIp(Request), 30, TimeSpan.FromHours(1)) ||
                    !RateLimit.TryHit("reset:" + email, 3, TimeSpan.FromHours(1)))
                    return Request.CreateResponse((HttpStatusCode)429, "Too many emails were sent to this address. Try again in an hour.");

                User u1 = db.User.FirstOrDefault(u => u.email == email);

                if (u1 == null)
                {
                    logger.Info("ForgotPassword - no user registered with " + email);
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "We didn't find any user registered with this address");
                }

                string newPassword = PasswordHasher.GenerateTemporaryPassword();

                // Send first: the temporary password is only stored if the email actually went out.
                try { EmailSender.SendNewPassword(u1.email, newPassword); }
                catch (Exception mailError) { return MailFailed(mailError); }

                // The current password is NOT replaced: whoever asked may not own the address. The temporary one
                // becomes the password the first time it is used to log in (see LogIn), and expires after a day.
                PasswordResetStore.Save(db, u1.user_id, PasswordHasher.Hash(newPassword));

                return Request.CreateResponse(HttpStatusCode.OK);
            }
            catch (Exception e)
            {
                return ServerError(e, "ForgotPassword failed");
            }
        }
    }
}
