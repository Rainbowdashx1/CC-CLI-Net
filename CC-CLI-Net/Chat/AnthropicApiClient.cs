using CC_CLI_Net.OAuth;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;

namespace CC_CLI_Net.Chat
{
    public sealed class AnthropicApiClient : IDisposable
    {
        private readonly HttpClient _http;
        private OAuthTokens _tokens;

        public AnthropicApiClient(OAuthTokens tokens)
        {
            _tokens = tokens;

            // AnthropicMessageHandler intercepts /v1/messages requests and replaces
            // cch=00000 with the computed xxHash64 token before sending.
            _http = new HttpClient(new AnthropicMessageHandler())
            {
                BaseAddress = new Uri(OAuthConstants.BaseApiUrl),
                Timeout = TimeSpan.FromMinutes(10),
            };

            // Headers that every request needs (mirrors the TS SDK / getAllModelBetas() defaults).
            _http.DefaultRequestHeaders.Add("anthropic-version", OAuthConstants.AnthropicVersion);
            // Beta headers required for Claude Code CLI with OAuth subscription billing.
            // Mirrors getAllModelBetas() in src/utils/betas.ts for firstParty + interactive + Sonnet/Opus:
            //   claude-code-20250219        → identifies request as Claude Code CLI (enables subscription billing)
            //   oauth-2025-04-20            → required for Bearer token auth
            //   interleaved-thinking-…      → extended thinking support
            //   context-management-…        → context window management
            //   prompt-caching-scope-…      → required for cache_control.scope in system blocks (enables Sonnet with Pro)
            _http.DefaultRequestHeaders.Add("anthropic-beta", OAuthConstants.ClaudeCodeBetaHeader);
            _http.DefaultRequestHeaders.Add("anthropic-beta", OAuthConstants.OAuthBetaHeader);
            _http.DefaultRequestHeaders.Add("anthropic-beta", OAuthConstants.InterleavedThinkingBeta);
            _http.DefaultRequestHeaders.Add("anthropic-beta", OAuthConstants.ContextManagementBeta);
            _http.DefaultRequestHeaders.Add("anthropic-beta", OAuthConstants.PromptCachingScopeBeta);
            _http.DefaultRequestHeaders.Add("x-app", "cli");
            // Matches getUserAgent() in src/utils/http.ts — "claude-cli" in UA is used for log filtering
            _http.DefaultRequestHeaders.TryAddWithoutValidation(
                "User-Agent", $"claude-cli/{OAuthConstants.ClaudeCodeVersion} (ant, cli)");
            // Stable session ID sent with every request (mirrors X-Claude-Code-Session-Id in client.ts)
            _http.DefaultRequestHeaders.Add("X-Claude-Code-Session-Id", Guid.NewGuid().ToString());

            ApplyToken();
        }

        /// <summary>Replaces the stored access token (call after a silent refresh).</summary>
        public void UpdateToken(OAuthTokens tokens)
        {
            _tokens = tokens;
            ApplyToken();
        }

        /// <summary>
        /// Posts <paramref name="messages"/> to /v1/messages with streaming enabled
        /// and yields each text chunk as it arrives from the SSE stream.
        /// </summary>
        public async IAsyncEnumerable<string> StreamAsync(
            IReadOnlyList<object> messages,
            string? systemPrompt = null,
            string? model = null,
            int maxTokens = OAuthConstants.DefaultMaxTokens,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            var body = BuildRequestBody(messages, systemPrompt, model ?? OAuthConstants.DefaultModel, maxTokens);

            var request = new HttpRequestMessage(HttpMethod.Post, "/v1/messages")
            {
                Content = new StringContent(body, Encoding.UTF8, "application/json"),
            };
            request.Headers.TryAddWithoutValidation("Accept", "text/event-stream");
            // Per-request ID, mirrors buildFetch() x-client-request-id injection in client.ts
            request.Headers.TryAddWithoutValidation("x-client-request-id", Guid.NewGuid().ToString());

            using var response = await _http.SendAsync(
                request,
                HttpCompletionOption.ResponseHeadersRead,
                ct);

            // Safe to dispose the request after SendAsync — the response is independent.
            request.Dispose();

            if (!response.IsSuccessStatusCode)
            {
                var errBody = await response.Content.ReadAsStringAsync(ct);
                // Include response headers in the error for diagnosis
                var cfRay = response.Headers.TryGetValues("cf-ray", out var rays) ? rays.FirstOrDefault() : null;
                var reqId = response.Headers.TryGetValues("request-id", out var ids) ? ids.FirstOrDefault() : null;
                var detail = cfRay != null ? $" [cf-ray={cfRay}]" : reqId != null ? $" [request-id={reqId}]" : "";
                throw new HttpRequestException(
                    $"Anthropic API error ({(int)response.StatusCode} {response.StatusCode}){detail}: {errBody}");
            }

            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            using var reader = new StreamReader(stream, Encoding.UTF8);

            while (!ct.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync(ct);
                if (line is null) break;
                if (!line.StartsWith("data: ", StringComparison.Ordinal)) continue;

                var data = line["data: ".Length..];
                if (data == "[DONE]") break;

                var chunk = TryExtractTextDelta(data);
                if (chunk is not null)
                    yield return chunk;
            }
        }

        // ── Helpers ───────────────────────────────────────────────────────────────

        private static string BuildRequestBody(
            IReadOnlyList<object> messages,
            string? userSystemPrompt,
            string model,
            int maxTokens)
        {
            // Embed the attribution header (with cch=00000 placeholder) into the
            // system prompt. AnthropicMessageHandler replaces cch=00000 with the
            // real xxHash64 token before the request leaves the process.
            var attribution = AttributionHeaderBuilder.Build(version: "csharp-1.0.0", entrypoint: "cli");

            // The system prompt MUST be sent as an array of TextBlockParam objects, not a plain string.
            // This mirrors buildSystemPromptBlocks() in src/services/api/claude.ts (line 3213) which calls
            // splitSysPromptPrefix() to produce the blocks.
            //
            // Block structure (from splitSysPromptPrefix in src/utils/api.ts):
            //   [0] attribution header  → cacheScope: null  (no cache_control)
            //   [1] CLI prefix          → cacheScope: 'org' (cache_control: {type:"ephemeral"})
            //   [2] user system prompt  → cacheScope: 'org' (cache_control: {type:"ephemeral"})
            //
            // CRITICAL: The CLI prefix "You are Claude Code, Anthropic's official CLI for Claude."
            // is REQUIRED. Without it the 1P server (claude.ai) rejects Sonnet/Opus with 429 because
            // it cannot identify the request as a legitimate Claude Code CLI request.
            // Source: WARNING comment in verifyApiKey() in src/services/api/claude.ts line 540.
            var cacheControl = new { type = "ephemeral" };

            var systemBlocks = new List<object>
        {
            // Block 0: attribution — no cache_control (cacheScope: null)
            new { type = "text", text = attribution },
            // Block 1: CLI prefix — cache_control ephemeral (cacheScope: 'org')
            new { type = "text", text = OAuthConstants.CliSyspromptPrefix, cache_control = cacheControl },
        };

            if (userSystemPrompt is not null)
            {
                // Block 2: user system prompt — cache_control ephemeral (cacheScope: 'org')
                systemBlocks.Add(new { type = "text", text = userSystemPrompt, cache_control = cacheControl });
            }

            return JsonSerializer.Serialize(new
            {
                model,
                max_tokens = maxTokens,
                system = systemBlocks,
                messages,
                stream = true,
            });
        }

        /// <summary>
        /// Parses one SSE data line and extracts the text delta if it is a
        /// content_block_delta / text_delta event (the only events that carry
        /// visible text).
        /// </summary>
        private static string? TryExtractTextDelta(string data)
        {
            try
            {
                using var doc = JsonDocument.Parse(data);
                var root = doc.RootElement;

                if (!root.TryGetProperty("type", out var typeProp)
                    || typeProp.GetString() != "content_block_delta")
                    return null;

                if (!root.TryGetProperty("delta", out var delta)) return null;

                if (!delta.TryGetProperty("type", out var deltaType)
                    || deltaType.GetString() != "text_delta")
                    return null;

                return delta.TryGetProperty("text", out var text) ? text.GetString() : null;
            }
            catch { return null; }
        }

        private void ApplyToken()
            => _http.DefaultRequestHeaders.Authorization =
                   new AuthenticationHeaderValue("Bearer", _tokens.AccessToken);

        public void Dispose() => _http.Dispose();
    }
}
