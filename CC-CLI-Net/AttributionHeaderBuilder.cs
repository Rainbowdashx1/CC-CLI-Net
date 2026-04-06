namespace CC_CLI_Net
{
    /// <summary>
    /// Builds the value of the <c>x-anthropic-billing-header</c> that is embedded
    /// inside the system prompt / request body.
    ///
    /// The <c>cch=00000</c> placeholder is written here and later replaced with the
    /// real xxHash64 token by <see cref="AnthropicMessageHandler"/> just before the
    /// request is sent — exactly like <c>getAttributionHeader</c> + <c>buildFetch</c>
    /// do in the original TypeScript implementation.
    /// </summary>
    public static class AttributionHeaderBuilder
    {
        /// <summary>
        /// Builds the full billing attribution header value.
        /// </summary>
        /// <param name="version">
        ///   Application version string including fingerprint
        ///   (e.g. <c>"2.1.87.abc123"</c>).
        /// </param>
        /// <param name="entrypoint">
        ///   Client entrypoint identifier (e.g. <c>"cli"</c>, <c>"sdk"</c>).
        ///   Defaults to <c>"unknown"</c> when <c>null</c>.
        /// </param>
        /// <param name="workload">
        ///   Optional workload hint for QoS routing
        ///   (e.g. <c>"cron"</c>). Omitted when <c>null</c>.
        /// </param>
        /// <returns>
        ///   The full header string, ready to embed in the request body.
        ///   The <c>cch=00000</c> placeholder will be replaced at request time.
        /// </returns>
        public static string Build(
            string version,
            string? entrypoint = null,
            string? workload = null)
        {
            var ep = entrypoint ?? Environment.GetEnvironmentVariable("ANTHROPIC_ENTRYPOINT") ?? "unknown";
            var workloadPair = workload is not null ? $" cc_workload={workload};" : string.Empty;

            return $"x-anthropic-billing-header: cc_version={version}; cc_entrypoint={ep}; {CchHasher.Placeholder};{workloadPair}";
        }
    }
}
