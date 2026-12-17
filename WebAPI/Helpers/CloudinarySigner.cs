using System;
using System.Configuration;
using System.Security.Cryptography;
using System.Text;

namespace WebAPI.Helpers
{
    /// <summary>Signs Cloudinary uploads. The API secret stays on the server; the app gets a short-lived signature for one fixed upload.</summary>
    public static class CloudinarySigner
    {
        public const string Folder = "fantasy-league/players";
        public static string CloudName { get { return ConfigurationManager.AppSettings["Cloudinary.CloudName"]; } }
        private static string ApiKey { get { return ConfigurationManager.AppSettings["Cloudinary.ApiKey"]; } }
        private static string ApiSecret { get { return ConfigurationManager.AppSettings["Cloudinary.ApiSecret"]; } }

        public static bool Configured { get { return !string.IsNullOrEmpty(CloudName) && !string.IsNullOrEmpty(ApiKey) && !string.IsNullOrEmpty(ApiSecret); } }

        /// <summary>Everything the app must send to Cloudinary for a player's picture (one picture per player, replaced on every upload).</summary>
        public static object ForPlayer(int userId)
        {
            long timestamp = DateTimeOffset.UtcNow.ToUnixTimeSeconds();
            string publicId = "u" + userId;
            // Cloudinary signs the parameters sorted by name, joined as k=v&k=v, with the secret appended.
            string toSign = "folder=" + Folder + "&invalidate=true&overwrite=true&public_id=" + publicId + "&timestamp=" + timestamp;
            string signature;
            using (var sha = SHA1.Create())
                signature = BitConverter.ToString(sha.ComputeHash(Encoding.UTF8.GetBytes(toSign + ApiSecret))).Replace("-", "").ToLowerInvariant();

            return new
            {
                cloud_name = CloudName, api_key = ApiKey, timestamp, signature,
                folder = Folder, public_id = publicId, overwrite = true, invalidate = true
            };
        }

        /// <summary>A stored picture must be one of ours (or empty to remove it).</summary>
        public static bool IsOurUrl(string picture)
        {
            return string.IsNullOrEmpty(picture) || picture.StartsWith("https://res.cloudinary.com/" + CloudName + "/", StringComparison.Ordinal);
        }
    }
}
