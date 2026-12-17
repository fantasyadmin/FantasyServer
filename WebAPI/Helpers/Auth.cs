using System;
using System.Collections.Concurrent;
using System.Configuration;
using System.Net;
using System.Net.Http;
using System.Net.Http.Formatting;
using System.Security.Claims;
using System.Threading;
using System.Threading.Tasks;
using System.Web;
using System.Web.Http;
using System.Web.Http.Controllers;
using System.Web.Http.Filters;

namespace WebAPI.Helpers
{
    public static class AuthSettings
    {
        /// <summary>Web.config appSettings "Auth.Enforce": set to "false" only to roll out the server before the app is updated.</summary>
        public static bool Enforce
        {
            get { return !string.Equals(ConfigurationManager.AppSettings["Auth.Enforce"], "false", StringComparison.OrdinalIgnoreCase); }
        }
    }

    /// <summary>Reads "Authorization: Bearer ..." and, when the token is valid, sets the request's user.</summary>
    public class JwtAuthHandler : DelegatingHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var auth = request.Headers.Authorization;
            if (auth != null && string.Equals(auth.Scheme, "Bearer", StringComparison.OrdinalIgnoreCase))
            {
                int? userId = JwtToken.Validate(auth.Parameter);
                if (userId != null)
                {
                    var identity = new ClaimsIdentity(new[] { new Claim(ClaimTypes.NameIdentifier, userId.Value.ToString()) }, "Bearer");
                    var principal = new ClaimsPrincipal(identity);
                    Thread.CurrentPrincipal = principal;
                    request.GetRequestContext().Principal = principal;
                    if (HttpContext.Current != null) HttpContext.Current.User = principal;
                }
            }
            return base.SendAsync(request, cancellationToken);
        }
    }

    /// <summary>
    /// Global filter: every API action requires a valid token unless the controller/action has [AllowAnonymous]
    /// (LogIn, Register, SendEmail, ForgotPassword).
    /// </summary>
    public class ApiAuthorizeAttribute : AuthorizeAttribute
    {
        protected override bool IsAuthorized(HttpActionContext actionContext)
        {
            return !AuthSettings.Enforce || base.IsAuthorized(actionContext);
        }

        protected override void HandleUnauthorizedRequest(HttpActionContext actionContext)
        {
            actionContext.Response = actionContext.Request.CreateResponse(HttpStatusCode.Unauthorized, "Please sign in again", JsonMediaTypeFormatter.DefaultMediaType);
        }
    }

    /// <summary>Slows down password guessing: 5 failed logins for an e-mail lock it for 15 minutes (in memory, per server process).</summary>
    public static class LoginThrottle
    {
        private const int MaxFailures = 5;
        private static readonly TimeSpan Window = TimeSpan.FromMinutes(15);
        private static readonly ConcurrentDictionary<string, Entry> entries = new ConcurrentDictionary<string, Entry>();

        private class Entry { public int Failures; public DateTime FirstFailure; }

        public static bool IsLocked(string email)
        {
            Entry e;
            if (!entries.TryGetValue(Key(email), out e)) return false;
            if (DateTime.UtcNow - e.FirstFailure > Window) { entries.TryRemove(Key(email), out e); return false; }
            return e.Failures >= MaxFailures;
        }

        public static void Failed(string email)
        {
            entries.AddOrUpdate(Key(email),
                k => new Entry { Failures = 1, FirstFailure = DateTime.UtcNow },
                (k, e) =>
                {
                    if (DateTime.UtcNow - e.FirstFailure > Window) return new Entry { Failures = 1, FirstFailure = DateTime.UtcNow };
                    e.Failures++;
                    return e;
                });
        }

        public static void Succeeded(string email)
        {
            Entry e;
            entries.TryRemove(Key(email), out e);
        }

        private static string Key(string email) { return (email ?? "").Trim().ToLowerInvariant(); }
    }
}
