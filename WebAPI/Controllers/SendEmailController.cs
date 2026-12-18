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
    public class SendEmailController : BaseApiController
    {
        // POST: api/SendEmail
        // Receives email. Sends a confirmation code and stores it for the Register step.
        public HttpResponseMessage Post(JObject emailData)
        {
            logger.Trace("POST - SendEmailController");

            try
            {
                string email = ((string)emailData["email"] ?? "").Trim();
                if (email.Length == 0 || email.Length > 50 || !email.Contains("@"))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "A valid email is required");

                // Each request sends an email: cap it per address and per caller.
                if (!RateLimit.TryHit("code-ip:" + RateLimit.ClientIp(Request), 30, TimeSpan.FromHours(1)) ||
                    !RateLimit.TryHit("code:" + email, 5, TimeSpan.FromHours(1)))
                    return Request.CreateResponse((HttpStatusCode)429, "Too many emails were sent to this address. Try again in an hour.");

                // Tell the user now, not after they typed the code.
                if (db.User.Any(u => u.email == email))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Email already exist");

                int code = PasswordHasher.GenerateConfirmationCode();
                try { EmailSender.SendConfirmationCode(email, code); }
                catch (Exception mailError) { return MailFailed(mailError); }

                // Only the latest code per email is valid.
                var old = db.Confirm.Where(c => c.email == email).ToList();
                db.Confirm.RemoveRange(old);
                db.Confirm.Add(new Confirm { email = email, confirmation_code = code });
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK);
            }
            catch (Exception e)
            {
                return ServerError(e, "SendEmail failed");
            }
        }
    }
}
