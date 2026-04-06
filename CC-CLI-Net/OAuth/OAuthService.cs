using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;

namespace CC_CLI_Net.OAuth
{
    /// <summary>
    /// Full PKCE OAuth 2.0 login flow, token exchange and token refresh.
    /// Mirrors src/services/oauth/client.ts: buildAuthUrl, exchangeCodeForTokens,
    /// refreshOAuthToken.
    /// </summary>
    public static class OAuthService
    {
        private static readonly HttpClient Http = new();

        // ── Login ────────────────────────────────────────────────────────────────

        /// <summary>
        /// Runs the full PKCE browser-based login flow:
        ///   1. Opens the Anthropic OAuth consent page in the default browser.
        ///   2. Starts a local HTTP listener to capture the callback.
        ///   3. Exchanges the authorization code for access + refresh tokens.
        /// </summary>
        public static async Task<OAuthTokens> LoginAsync(CancellationToken ct = default)
        {
            var port = FindFreePort();
            var redirectUri = $"http://localhost:{port}/callback";
            var verifier = PkceHelper.GenerateVerifier();
            var challenge = PkceHelper.GenerateChallenge(verifier);
            var state = Guid.NewGuid().ToString("N");

            var authUrl = BuildAuthUrl(redirectUri, challenge, state);

            Console.ForegroundColor = ConsoleColor.Cyan;
            Console.WriteLine("\nOpening browser for Anthropic authentication...");
            Console.ResetColor();
            Console.WriteLine($"If the browser does not open, visit:\n  {authUrl}\n");

            OpenBrowser(authUrl);

            var (code, returnedState) = await WaitForCallbackAsync(port, ct);

            if (returnedState != state)
                throw new InvalidOperationException("OAuth state mismatch — possible CSRF. Please try again.");

            Console.WriteLine("Authorization code received. Exchanging for tokens...");
            return await ExchangeCodeAsync(code, verifier, redirectUri, state, ct);
        }

        // ── Refresh ──────────────────────────────────────────────────────────────

        /// <summary>
        /// Refreshes the access token using the stored refresh_token grant.
        /// Mirrors refreshOAuthToken() in src/services/oauth/client.ts.
        /// </summary>
        public static async Task<OAuthTokens> RefreshAsync(OAuthTokens current, CancellationToken ct = default)
        {
            if (current.RefreshToken is null)
                throw new InvalidOperationException("No refresh token stored. Please log in again.");

            var body = JsonSerializer.Serialize(new
            {
                grant_type = "refresh_token",
                refresh_token = current.RefreshToken,
                client_id = OAuthConstants.ClientId,
                scope = OAuthConstants.Scopes,
            });

            using var response = await Http.PostAsync(
                OAuthConstants.TokenUrl,
                new StringContent(body, Encoding.UTF8, "application/json"),
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"Token refresh failed ({response.StatusCode}): {err}");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            return ParseTokenResponse(json, current.RefreshToken);
        }

        /// <summary>
        /// Returns a valid (non-expired) token, refreshing automatically when needed.
        /// Persists refreshed tokens to storage.
        /// </summary>
        public static async Task<OAuthTokens> EnsureValidAsync(OAuthTokens tokens, CancellationToken ct = default)
        {
            if (!tokens.IsExpired()) return tokens;

            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine("Access token expired, refreshing silently...");
            Console.ResetColor();

            var refreshed = await RefreshAsync(tokens, ct);
            TokenStorage.Save(refreshed);
            return refreshed;
        }

        // ── Private helpers ──────────────────────────────────────────────────────

        private static string BuildAuthUrl(string redirectUri, string challenge, string state)
        {
            static string E(string s) => Uri.EscapeDataString(s);

            // Mirrors buildAuthUrl() in src/services/oauth/client.ts
            return OAuthConstants.AuthorizeUrl
                 + $"?code=true"
                 + $"&client_id={E(OAuthConstants.ClientId)}"
                 + $"&response_type=code"
                 + $"&redirect_uri={E(redirectUri)}"
                 + $"&scope={E(OAuthConstants.Scopes)}"
                 + $"&code_challenge={E(challenge)}"
                 + $"&code_challenge_method=S256"
                 + $"&state={E(state)}";
        }

        private static async Task<(string Code, string State)> WaitForCallbackAsync(int port, CancellationToken ct)
        {
            using var listener = new HttpListener();
            // Prefix must end with '/' — we listen to all paths on this port.
            listener.Prefixes.Add($"http://localhost:{port}/");
            listener.Start();

            Console.WriteLine("Waiting for browser redirect...");

            // GetContextAsync doesn't accept a CancellationToken, so we race with a 5-min timeout.
            var contextTask = listener.GetContextAsync();
            var timeout = Task.Delay(TimeSpan.FromMinutes(5), ct);

            if (await Task.WhenAny(contextTask, timeout) == timeout)
                throw new TimeoutException("OAuth login timed out (5 min). Please try again.");

            var context = await contextTask;
            var qs = context.Request.QueryString;
            var code = qs["code"] ?? throw new InvalidOperationException("No 'code' in OAuth callback.");
            var st = qs["state"] ?? throw new InvalidOperationException("No 'state' in OAuth callback.");

            // Reply to the browser with a success page.
            const string html = """
            <html>
            <head><title>Claude – Authenticated</title></head>
            <body style="font-family:sans-serif;text-align:center;padding-top:80px">
              <h2>✅ Authentication successful!</h2>
              <p>You can close this tab and return to the console.</p>
            </body>
            </html>
            """;
            var bytes = Encoding.UTF8.GetBytes(html);
            context.Response.ContentType = "text/html; charset=utf-8";
            context.Response.ContentLength64 = bytes.Length;
            await context.Response.OutputStream.WriteAsync(bytes, ct);
            context.Response.Close();

            return (code, st);
        }

        private static async Task<OAuthTokens> ExchangeCodeAsync(
            string code, string verifier, string redirectUri, string state, CancellationToken ct)
        {
            // Mirrors exchangeCodeForTokens() — sends JSON, not form-encoded.
            var body = JsonSerializer.Serialize(new
            {
                grant_type = "authorization_code",
                code = code,
                redirect_uri = redirectUri,
                client_id = OAuthConstants.ClientId,
                code_verifier = verifier,
                state = state,
            });

            using var response = await Http.PostAsync(
                OAuthConstants.TokenUrl,
                new StringContent(body, Encoding.UTF8, "application/json"),
                ct);

            if (!response.IsSuccessStatusCode)
            {
                var err = await response.Content.ReadAsStringAsync(ct);
                throw new HttpRequestException($"Code exchange failed ({response.StatusCode}): {err}");
            }

            var json = await response.Content.ReadAsStringAsync(ct);
            return ParseTokenResponse(json, refreshToken: null);
        }

        private static OAuthTokens ParseTokenResponse(string json, string? refreshToken)
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var access = root.GetProperty("access_token").GetString()!;
            var refresh = root.TryGetProperty("refresh_token", out var rt) ? rt.GetString() : null;
            var expiresIn = root.GetProperty("expires_in").GetInt64();
            var scope = root.TryGetProperty("scope", out var sc) ? sc.GetString() : null;

            // Convert expires_in (seconds) → absolute Unix-ms timestamp, same as TypeScript.
            var expiresAt = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds() + expiresIn * 1_000L;

            return new OAuthTokens
            {
                AccessToken = access,
                RefreshToken = refresh ?? refreshToken,
                ExpiresAt = expiresAt,
                Scope = scope,
            };
        }

        private static void OpenBrowser(string url)
        {
            try
            {
                if (OperatingSystem.IsWindows())
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                else if (OperatingSystem.IsMacOS())
                    Process.Start("open", url);
                else
                    Process.Start("xdg-open", url);
            }
            catch { /* user will copy URL from console output */ }
        }

        private static int FindFreePort()
        {
            var l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }
    }
}
