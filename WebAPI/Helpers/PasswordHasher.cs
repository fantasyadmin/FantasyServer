using System;
using System.Security.Cryptography;
using System.Text;

namespace WebAPI.Helpers
{
    /// <summary>
    /// PBKDF2-SHA256 password hashing with a per-user salt.
    /// Format: v2$iterations$saltBase64$hashBase64
    /// Legacy hashes (plain unsalted SHA256, base64) are still verified, and callers
    /// should re-hash them with <see cref="Hash"/> after a successful login (see NeedsRehash).
    /// </summary>
    public static class PasswordHasher
    {
        private const string Prefix = "v2";
        private const int Iterations = 100000;
        private const int SaltSize = 16;
        private const int HashSize = 32;

        public static string Hash(string password)
        {
            byte[] salt = new byte[SaltSize];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(salt);
            byte[] hash = Derive(password, salt, Iterations);
            return string.Join("$", Prefix, Iterations, Convert.ToBase64String(salt), Convert.ToBase64String(hash));
        }

        public static bool Verify(string password, string stored)
        {
            if (password == null || string.IsNullOrEmpty(stored)) return false;

            if (stored.StartsWith(Prefix + "$"))
            {
                string[] parts = stored.Split('$');
                int iterations;
                if (parts.Length != 4 || !int.TryParse(parts[1], out iterations)) return false;
                byte[] salt, expected;
                try { salt = Convert.FromBase64String(parts[2]); expected = Convert.FromBase64String(parts[3]); }
                catch (FormatException) { return false; }
                return ConstantTimeEquals(Derive(password, salt, iterations), expected);
            }

            // Legacy format: unsalted SHA256 (kept so existing users can still sign in).
            // Encoding.Default is intentional here: it is what the old code used to create the hashes.
            using (var sha = SHA256.Create())
            {
                byte[] legacy = sha.ComputeHash(Encoding.Default.GetBytes(password));
                return ConstantTimeEquals(Encoding.ASCII.GetBytes(Convert.ToBase64String(legacy)), Encoding.ASCII.GetBytes(stored));
            }
        }

        public static bool NeedsRehash(string stored)
        {
            return string.IsNullOrEmpty(stored) || !stored.StartsWith(Prefix + "$");
        }

        /// <summary>Cryptographically random password made of unambiguous characters.</summary>
        public static string GenerateTemporaryPassword(int length = 10)
        {
            const string chars = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789";
            var result = new StringBuilder(length);
            using (var rng = RandomNumberGenerator.Create())
            {
                byte[] buf = new byte[4];
                for (int i = 0; i < length; i++)
                {
                    uint value;
                    do { rng.GetBytes(buf); value = BitConverter.ToUInt32(buf, 0); }
                    while (value >= uint.MaxValue - (uint.MaxValue % (uint)chars.Length)); // avoid modulo bias
                    result.Append(chars[(int)(value % (uint)chars.Length)]);
                }
            }
            return result.ToString();
        }

        /// <summary>Random 6-digit confirmation code (100000-999999).</summary>
        public static int GenerateConfirmationCode()
        {
            byte[] buf = new byte[4];
            using (var rng = RandomNumberGenerator.Create())
            {
                rng.GetBytes(buf);
                return 100000 + (int)(BitConverter.ToUInt32(buf, 0) % 900000);
            }
        }

        // .NET Framework computes PBKDF2 in managed code (~400 ms for 100,000 rounds), which made every
        // login slow and piled up when many players signed in together. Windows' own CNG implementation
        // gives byte-for-byte the same result about 10x faster, so the strength stays the same.
        private static bool nativeFailed;

        private static byte[] Derive(string password, byte[] salt, int iterations)
        {
            if (!nativeFailed)
            {
                try { return NativePbkdf2.Sha256(Encoding.UTF8.GetBytes(password), salt, iterations, HashSize); }
                catch (Exception) { nativeFailed = true; }   // not on Windows / CNG missing: fall back below
            }
            using (var kdf = new Rfc2898DeriveBytes(password, salt, iterations, HashAlgorithmName.SHA256))
                return kdf.GetBytes(HashSize);
        }

        private static class NativePbkdf2
        {
            private const int BCRYPT_ALG_HANDLE_HMAC_FLAG = 0x8;

            [System.Runtime.InteropServices.DllImport("bcrypt.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
            private static extern int BCryptOpenAlgorithmProvider(out IntPtr phAlgorithm, string pszAlgId, string pszImplementation, int dwFlags);

            [System.Runtime.InteropServices.DllImport("bcrypt.dll")]
            private static extern int BCryptCloseAlgorithmProvider(IntPtr hAlgorithm, int dwFlags);

            [System.Runtime.InteropServices.DllImport("bcrypt.dll")]
            private static extern int BCryptDeriveKeyPBKDF2(IntPtr hPrf, byte[] pbPassword, int cbPassword, byte[] pbSalt, int cbSalt,
                ulong cIterations, byte[] pbDerivedKey, int cbDerivedKey, int dwFlags);

            public static byte[] Sha256(byte[] password, byte[] salt, int iterations, int size)
            {
                IntPtr alg;
                int status = BCryptOpenAlgorithmProvider(out alg, "SHA256", null, BCRYPT_ALG_HANDLE_HMAC_FLAG);
                if (status != 0) throw new CryptographicException(status);
                try
                {
                    var key = new byte[size];
                    status = BCryptDeriveKeyPBKDF2(alg, password, password.Length, salt, salt.Length, (ulong)iterations, key, size, 0);
                    if (status != 0) throw new CryptographicException(status);
                    return key;
                }
                finally { BCryptCloseAlgorithmProvider(alg, 0); }
            }
        }

        private static bool ConstantTimeEquals(byte[] a, byte[] b)
        {
            if (a.Length != b.Length) return false;
            int diff = 0;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ b[i];
            return diff == 0;
        }
    }
}
