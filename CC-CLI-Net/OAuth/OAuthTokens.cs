using System.Text.Json.Serialization;

namespace CC_CLI_Net.OAuth
{
    public sealed class OAuthTokens
    {
        [JsonPropertyName("access_token")]
        public string AccessToken { get; init; } = "";

        [JsonPropertyName("refresh_token")]
        public string? RefreshToken { get; init; }

        /// <summary>Expiry as milliseconds since Unix epoch (same convention as TypeScript's Date.now()).</summary>
        [JsonPropertyName("expires_at")]
        public long ExpiresAt { get; init; }

        [JsonPropertyName("scope")]
        public string? Scope { get; init; }

        /// <summary>
        /// Returns true when the token is expired or will expire within 5 minutes,
        /// mirroring the isOAuthTokenExpired() logic in src/services/oauth/client.ts.
        /// </summary>
        public bool IsExpired()
            => ExpiresAt > 0 &&
               DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + (5 * 60 * 1_000L) >= ExpiresAt;
    }
}
