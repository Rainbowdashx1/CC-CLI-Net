using System.Security.Cryptography;
using System.Text;

namespace CC_CLI_Net.OAuth
{
    /// <summary>
    /// PKCE (Proof Key for Code Exchange) helpers.
    /// Mirrors the code-verifier / code-challenge logic used in the TypeScript OAuth flow.
    /// </summary>
    internal static class PkceHelper
    {
        /// <summary>Generates a cryptographically random code verifier (32 random bytes, base64url).</summary>
        public static string GenerateVerifier()
            => Base64UrlEncode(RandomNumberGenerator.GetBytes(32));

        /// <summary>Derives the code challenge: base64url( SHA-256( verifier ) ).</summary>
        public static string GenerateChallenge(string verifier)
            => Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));

        private static string Base64UrlEncode(byte[] input)
            => Convert.ToBase64String(input)
                   .TrimEnd('=')
                   .Replace('+', '-')
                   .Replace('/', '_');
    }
}
