using System;
using System.Collections.Concurrent;
using System.Configuration;
using System.Linq;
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

    /// <summary>
    /// "At most N times per window" counters, kept in memory (enough for one server; a restart forgets them).
    /// Used for actions that send email, so nobody can flood an inbox or use up the mail quota.
    /// </summary>
    public static class RateLimit
    {
        private static readonly ConcurrentDictionary<string, ConcurrentQueue<DateTime>> hits = new ConcurrentDictionary<string, ConcurrentQueue<DateTime>>();

        /// <summary>Records one hit for the key and returns false if the key already used up its allowance.</summary>
        public static bool TryHit(string key, int max, TimeSpan window)
        {
            var q = hits.GetOrAdd((key ?? "").Trim().ToLowerInvariant(), k => new ConcurrentQueue<DateTime>());
            lock (q)
            {
                DateTime now = DateTime.UtcNow, oldest;
                while (q.TryPeek(out oldest) && now - oldest > window) q.TryDequeue(out oldest);
                if (q.Count >= max) return false;
                q.Enqueue(now);
                return true;
            }
        }

        /// <summary>The caller's IP address (as IIS sees it).</summary>
        public static string ClientIp(HttpRequestMessage request)
        {
            object ctx;
            if (request.Properties.TryGetValue("MS_HttpContext", out ctx) && ctx is HttpContextWrapper)
                return ((HttpContextWrapper)ctx).Request.UserHostAddress ?? "?";
            return "?";
        }
    }

    /// <summary>
    /// A temporary password from "forgot password" waits here instead of replacing the real one, so a stranger
    /// who knows someone's email cannot lock them out: the old password keeps working until the new one is used.
    /// </summary>
    public static class PasswordResetStore
    {
        private static bool ready;
        private static readonly object gate = new object();
        public static readonly TimeSpan Lifetime = TimeSpan.FromHours(24);

        private static void EnsureSchema(ClassLibrary2.bgroup89_prod_Entities db)
        {
            if (ready) return;
            lock (gate)
            {
                if (ready) return;
                db.Database.ExecuteSqlCommand(@"
IF OBJECT_ID('dbo.Password_reset') IS NULL
CREATE TABLE dbo.Password_reset(
  user_id int NOT NULL CONSTRAINT PK_Password_reset PRIMARY KEY,
  password_hash varchar(200) NOT NULL,
  created_at datetime2 NOT NULL CONSTRAINT DF_Password_reset_created DEFAULT SYSUTCDATETIME());");
                ready = true;
            }
        }

        public static void Save(ClassLibrary2.bgroup89_prod_Entities db, int userId, string hash)
        {
            EnsureSchema(db);
            db.Database.ExecuteSqlCommand(
                "MERGE dbo.Password_reset WITH (HOLDLOCK) t USING (SELECT @p0 user_id) s ON t.user_id=s.user_id " +
                "WHEN MATCHED THEN UPDATE SET password_hash=@p1, created_at=SYSUTCDATETIME() " +
                "WHEN NOT MATCHED THEN INSERT(user_id,password_hash) VALUES(@p0,@p1);", userId, hash);
        }

        /// <summary>The waiting temporary password's hash, if it is still fresh.</summary>
        public static string Pending(ClassLibrary2.bgroup89_prod_Entities db, int userId)
        {
            EnsureSchema(db);
            return db.Database.SqlQuery<string>(
                "SELECT password_hash FROM dbo.Password_reset WHERE user_id=@p0 AND created_at > DATEADD(SECOND, -@p1, SYSUTCDATETIME())",
                userId, (int)Lifetime.TotalSeconds).FirstOrDefault();
        }

        public static void Clear(ClassLibrary2.bgroup89_prod_Entities db, int userId)
        {
            EnsureSchema(db);
            db.Database.ExecuteSqlCommand("DELETE FROM dbo.Password_reset WHERE user_id=@p0", userId);
        }
    }
}
