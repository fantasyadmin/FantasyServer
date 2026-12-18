using System;
using System.Linq;
using System.Net;
using System.Net.Http;
using System.Web.Http;
using ClassLibrary2;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using WebAPI.Helpers;

namespace WebAPI.Controllers
{
    public class ChangePasswordController : BaseApiController
    {
        private const int MinPasswordLength = 7;

        // POST: api/ChangePassword
        // Receives user_id, old_password, password (the new one).
        public HttpResponseMessage Post(JObject userData)
        {
            logger.Trace("POST - ChangePasswordController");

            try
            {
                string oldPassword = (string)userData["old_password"];
                string newPassword = (string)userData["password"];
                int? userId = (int?)userData["user_id"];

                if (userId == null || string.IsNullOrEmpty(oldPassword) || string.IsNullOrEmpty(newPassword))
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "user_id, old_password and password are required");

                if (!IsSelf(userId))
                    return Forbidden();

                if (newPassword.Length < MinPasswordLength)
                    return Request.CreateResponse(HttpStatusCode.BadRequest, "Password must be at least " + MinPasswordLength + " characters");

                User u1 = db.User.FirstOrDefault(u => u.user_id == userId.Value);

                // Same answer for "no such user" and "wrong password" so ids can't be probed.
                if (u1 == null || !PasswordHasher.Verify(oldPassword, u1.password))
                    return Request.CreateResponse(HttpStatusCode.Unauthorized, "Current password is incorrect");

                u1.password = PasswordHasher.Hash(newPassword);
                db.SaveChanges();
                PasswordResetStore.Clear(db, u1.user_id);   // a temporary password still waiting must not work any more

                return Request.CreateResponse(HttpStatusCode.OK, "Password changed");
            }
            catch (Exception e)
            {
                return ServerError(e, "ChangePassword failed");
            }
        }
    }
}
