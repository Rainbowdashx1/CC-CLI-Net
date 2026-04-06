namespace CC_CLI_Net.OAuth
{
    internal static class OAuthConstants
    {
        public const string BaseApiUrl = "https://api.anthropic.com";
        public const string AuthorizeUrl = "https://claude.com/cai/oauth/authorize";
        public const string TokenUrl = "https://platform.claude.com/v1/oauth/token";
        public const string ClientId = "9d1c250a-e61b-44d9-88ed-5944d1962f5e";

        // Same scopes as CLAUDE_AI_OAUTH_SCOPES in src/constants/oauth.ts
        public const string Scopes =
            "user:profile user:inference user:sessions:claude_code user:mcp_servers user:file_upload";

        // Required when authenticating with an OAuth Bearer token (not an API key)
        public const string OAuthBetaHeader = "oauth-2025-04-20";

        // Beta headers sent by getAllModelBetas() for firstParty non-Haiku models
        // (mirrors src/utils/betas.ts — these are the headers that identify the
        // request as Claude Code CLI and enable subscription billing)
        public const string ClaudeCodeBetaHeader = "claude-code-20250219";
        public const string InterleavedThinkingBeta = "interleaved-thinking-2025-05-14";
        public const string ContextManagementBeta = "context-management-2025-06-27";
        public const string PromptCachingScopeBeta = "prompt-caching-scope-2026-01-05";

        public const string AnthropicVersion = "2023-06-01";
        // Mirrors MACRO.VERSION from package.json (used in User-Agent header)
        public const string ClaudeCodeVersion = "2.1.87";

        // CLI system prompt prefix required by the server to identify the request as Claude Code CLI.
        // Without this prefix in the system array, 1P server rejects Sonnet/Opus with 429.
        // Source: src/constants/system.ts DEFAULT_PREFIX, verified in claude.ts verifyApiKey comment.
        public const string CliSyspromptPrefix = "You are Claude Code, Anthropic's official CLI for Claude.";

        public const string ModelHaiku45 = "claude-haiku-4-5-20251001";
        public const string ModelSonnet45 = "claude-sonnet-4-5-20250929";
        public const string ModelSonnet46 = "claude-sonnet-4-6";
        public const string ModelOpus46 = "claude-opus-4-6";

        public const string DefaultModel = ModelSonnet46;
        public const int DefaultMaxTokens = 8096;
    }
}
