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

                User u1 = db.User.FirstOrDefault(u => u.email == email);

                if (u1 == null)
                {
                    logger.Info("ForgotPassword - no user registered with " + email);
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "We didn't find any user registered with this address");
                }

                string newPassword = PasswordHasher.GenerateTemporaryPassword();

                // Send first: the old password is only replaced if the email actually went out.
                try { EmailSender.SendNewPassword(u1.email, newPassword); }
                catch (Exception mailError) { return MailFailed(mailError); }

                u1.password = PasswordHasher.Hash(newPassword);
                db.SaveChanges();

                return Request.CreateResponse(HttpStatusCode.OK);
            }
            catch (Exception e)
            {
                return ServerError(e, "ForgotPassword failed");
            }
        }
    }
}
