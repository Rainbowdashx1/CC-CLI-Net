using System.Text;

namespace CC_CLI_Net
{
    /// <summary>
    /// <see cref="DelegatingHandler"/> that mirrors the <c>buildFetch</c> wrapper
    /// from <c>src/services/api/client.ts</c>.
    ///
    /// Before every outbound request it checks three conditions (matching the
    /// original Bun native implementation):
    /// <list type="number">
    ///   <item>The URL path contains <c>/v1/messages</c>.</item>
    ///   <item>The request carries an <c>anthropic-version</c> header.</item>
    ///   <item>The serialised body contains the <c>cch=00000</c> placeholder.</item>
    /// </list>
    /// When all three match, the handler computes the CCH token via
    /// <see cref="CchHasher.Compute"/> and replaces the placeholder before
    /// forwarding the request.
    /// </summary>
    public sealed class AnthropicMessageHandler : DelegatingHandler
    {
        public AnthropicMessageHandler()
            : base(new HttpClientHandler()) { }

        public AnthropicMessageHandler(HttpMessageHandler innerHandler)
            : base(innerHandler) { }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            if (NeedsSignature(request))
            {
                var body = await request.Content!.ReadAsStringAsync(cancellationToken);

                if (CchHasher.HasPlaceholder(body))
                {
                    var cch = CchHasher.Compute(body);
                    var signed = CchHasher.ReplacePlaceholder(body, cch);

                    var mediaType = request.Content.Headers.ContentType?.MediaType
                                    ?? "application/json";

                    // Replace the content preserving the original Content-Type.
                    request.Content = new StringContent(signed, Encoding.UTF8, mediaType);
                }
            }

            return await base.SendAsync(request, cancellationToken);
        }

        // Activation conditions matching the original Bun implementation.
        private static bool NeedsSignature(HttpRequestMessage request)
            => request.Content is not null
               && (request.RequestUri?.AbsolutePath.Contains("/v1/messages", StringComparison.Ordinal) ?? false)
               && request.Headers.Contains("anthropic-version");
    }
}
