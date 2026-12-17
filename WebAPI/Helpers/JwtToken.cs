using System;
using System.Configuration;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json.Linq;

namespace WebAPI.Helpers
{
    /// <summary>
    /// Minimal HS256 JSON Web Token (RFC 7519) implementation, so no extra NuGet package is needed.
    /// The secret comes from Secrets.config (appSettings "Jwt.Secret", at least 32 characters).
    /// Only HS256 is accepted ("alg: none" and other algorithms are rejected), the signature is compared in constant time
    /// and the expiry is always checked.
    /// </summary>
    public static class JwtToken
    {
        public static readonly TimeSpan DefaultLifetime = TimeSpan.FromDays(14);

        public static string Create(int userId, TimeSpan? lifetime = null)
        {
            long now = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            long exp = now + (long)(lifetime ?? DefaultLifetime).TotalSeconds;

            string header = Base64UrlEncode(Encoding.UTF8.GetBytes("{\"alg\":\"HS256\",\"typ\":\"JWT\"}"));
            string payload = Base64UrlEncode(Encoding.UTF8.GetBytes(
                "{\"sub\":\"" + userId + "\",\"iat\":" + now + ",\"exp\":" + exp + "}"));

            string unsigned = header + "." + payload;
            return unsigned + "." + Base64UrlEncode(Sign(unsigned));
        }

        /// <summary>Returns the user id of a valid, unexpired token; otherwise null.</summary>
        public static int? Validate(string token)
        {
            try
            {
                if (string.IsNullOrEmpty(token)) return null;
                string[] parts = token.Split('.');
                if (parts.Length != 3) return null;

                JObject header = JObject.Parse(Encoding.UTF8.GetString(Base64UrlDecode(parts[0])));
                if ((string)header["alg"] != "HS256") return null;

                byte[] expected = Sign(parts[0] + "." + parts[1]);
                byte[] actual = Base64UrlDecode(parts[2]);
                if (!ConstantTimeEquals(expected, actual)) return null;

                JObject payload = JObject.Parse(Encoding.UTF8.GetString(Base64UrlDecode(parts[1])));
                long exp = (long)payload["exp"];
                if (DateTimeOffset.UtcNow.ToUnixTimeSeconds() >= exp) return null;

                int userId;
                return int.TryParse((string)payload["sub"], out userId) ? userId : (int?)null;
            }
            catch (Exception)
            {
                return null; // malformed token
            }
        }

        private static byte[] Sign(string data)
        {
            using (var hmac = new HMACSHA256(Secret()))
                return hmac.ComputeHash(Encoding.UTF8.GetBytes(data));
        }

        private static byte[] Secret()
        {
            string secret = ConfigurationManager.AppSettings["Jwt.Secret"];
            if (string.IsNullOrEmpty(secret) || secret.Length < 32)
                throw new InvalidOperationException("Jwt.Secret is missing or shorter than 32 characters. Add it to WebAPI/Secrets.config (see Secrets.config.example).");
            return Encoding.UTF8.GetBytes(secret);
        }

        private static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }

        private static string Base64UrlEncode(byte[] data)
        {
            return Convert.ToBase64String(data).TrimEnd('=').Replace('+', '-').Replace('/', '_');
        }

        private static byte[] Base64UrlDecode(string s)
        {
            s = s.Replace('-', '+').Replace('_', '/');
            switch (s.Length % 4)
            {
                case 2: s += "=="; break;
                case 3: s += "="; break;
            }
            return Convert.FromBase64String(s);
        }
    }
}
