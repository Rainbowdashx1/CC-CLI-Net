# CC-CLI-Net

> **⚠️ Disclaimer:** This project is **not** the official Anthropic CLI (`claude`) and is **not affiliated with Anthropic** in any way.
> It is a simplified, independent C# / .NET 10 console client that connects to a Claude account via the same OAuth flow used internally by the official CLI.
> It currently has **fewer features** than the original `claude` CLI.

---

## 🗂️ Table of Contents

- [What is this?](#-what-is-this)
- [Origin / Credits](#-origin--credits)
- [How the authentication bypass works](#-how-the-authentication-bypass-works)
  - [OAuth 2.0 PKCE Flow](#1-oauth-20-pkce-flow)
  - [Beta headers and identity spoofing](#2-beta-headers-and-identity-spoofing)
  - [CCH Integrity Token (x-anthropic-billing-header)](#3-cch-integrity-token-x-anthropic-billing-header)
  - [System prompt prefix requirement](#4-system-prompt-prefix-requirement)
- [Project structure & code explanation](#-project-structure--code-explanation)
  - [Program.cs](#programcs--entry-point)
  - [OAuth/OAuthConstants.cs](#oauthoauthconstantscs)
  - [OAuth/OAuthService.cs](#oauthoauthservicecs)
  - [OAuth/OAuthTokens.cs](#oauthoauthtokenscs)
  - [OAuth/PkceHelper.cs](#oauthpkcehelpercs)
  - [OAuth/TokenStorage.cs](#oauthtokenstoragescs)
  - [CchHasher.cs](#cchhasherccs)
  - [AttributionHeaderBuilder.cs](#attributionheaderbuilderccs)
  - [AnthropicMessageHandler.cs](#anthropicmessagehandlercs)
  - [Chat/AnthropicApiClient.cs](#chatanthropicapiclientcs)
- [Requirements](#-requirements)
- [Getting started](#-getting-started)
- [Available commands (REPL)](#-available-commands-repl)
- [Supported models](#-supported-models)
- [Limitations vs the original CLI](#-limitations-vs-the-original-cli)
- [License](#-license)

---

## 🤔 What is this?

**CC-CLI-Net** is a lightweight .NET 10 console application that lets you chat with Claude models using **your existing Claude Pro/Max subscription** — without requiring an Anthropic API key.

It works by replicating the exact OAuth 2.0 authentication flow and HTTP request format that the official `claude` CLI uses internally, which allows the Anthropic API server to accept the connection as a legitimate Claude Code CLI session and route billing through your subscription instead of a pay-per-token API key.

**What it does:**
- Authenticates you with your Claude account in the browser (one-time login, tokens are saved locally).
- Silently refreshes the access token when it expires.
- Streams Claude responses in real time via Server-Sent Events (SSE).
- Maintains a conversation history within a session.

---

## 🙏 Origin / Credits

The technique used here was **first researched and published** by **[@paoloanzn](https://github.com/paoloanzn)** in the repository:

> 🔗 **https://github.com/paoloanzn/free-code**

That repository contains the original analysis of the Claude Code CLI source code (TypeScript / Bun), the reverse-engineering of the CCH integrity token, and the first working proof-of-concept of this OAuth bypass approach.

**CC-CLI-Net** is a port and adaptation of those findings to C# / .NET 10, with the original TypeScript source references preserved as comments throughout the code.

---

## 🔐 How the authentication bypass works

The official Anthropic API normally requires a paid API key (`sk-ant-...`).
The Claude Code CLI, however, uses a different authentication path: **OAuth 2.0 Bearer tokens** issued by `platform.claude.com`, which are tied to a Claude subscription rather than an API key.

This project replicates all the conditions the server checks to accept such a request.

### 1. OAuth 2.0 PKCE Flow

The login uses the **official Claude Code CLI OAuth client ID** (`9d1c250a-e61b-44d9-88ed-5944d1962f5e`) together with a standard PKCE (Proof Key for Code Exchange) flow against:

- **Authorization endpoint:** `https://claude.com/cai/oauth/authorize`
- **Token endpoint:** `https://platform.claude.com/v1/oauth/token`

The flow is:
1. A random code verifier and its SHA-256 challenge are generated.
2. The default browser is opened to the consent page.
3. A local HTTP listener captures the authorization code from the redirect (`http://localhost:{port}/callback`).
4. The code is exchanged for an `access_token` + `refresh_token`.
5. Tokens are saved to `~/.anthropic-cch-tokens.json`.

On subsequent runs the saved access token is used, and it is silently refreshed when it expires (within 5 minutes of expiry, mirroring the official CLI logic).

### 2. Beta headers and identity spoofing

For the Anthropic API server to route the request through subscription billing instead of API-key billing, every request must carry a specific set of `anthropic-beta` headers that identify it as a Claude Code CLI request:

| Header | Value | Purpose |
|---|---|---|
| `anthropic-version` | `2023-06-01` | API version |
| `anthropic-beta` | `claude-code-20250219` | Identifies request as Claude Code CLI — enables subscription billing |
| `anthropic-beta` | `oauth-2025-04-20` | Required for Bearer token auth |
| `anthropic-beta` | `interleaved-thinking-2025-05-14` | Extended thinking support |
| `anthropic-beta` | `context-management-2025-06-27` | Context window management |
| `anthropic-beta` | `prompt-caching-scope-2026-01-05` | Required for `cache_control.scope` in system blocks (enables Sonnet/Opus with Pro) |
| `x-app` | `cli` | Marks the client as CLI |
| `User-Agent` | `claude-cli/2.1.87 (ant, cli)` | Mirrors `getUserAgent()` from the official CLI |
| `X-Claude-Code-Session-Id` | (random UUID) | Session ID sent with every request |

These headers were identified by reading the TypeScript source of the official Claude Code CLI (`src/utils/betas.ts`, `src/utils/http.ts`, `src/services/api/client.ts`).

### 3. CCH Integrity Token (`x-anthropic-billing-header`)

Every `/v1/messages` request must include an integrity token embedded **inside the request body** (in the system prompt array), under the header name `x-anthropic-billing-header`. The format is:

```
x-anthropic-billing-header: cc_version=<version>; cc_entrypoint=<ep>; cch=<hash>;
```

The `cch` field is a 5-character zero-padded lowercase hex value computed as:

```
xxHash64(body_bytes, seed=0x6E52736AC806831E) & 0xFFFFF  →  5-char hex
```

This seed was **reverse-engineered from Bun's native HTTP stack** (the runtime used by the official CLI). The algorithm is:

1. Build the full request body JSON with the placeholder `cch=00000`.
2. Compute `xxHash64(UTF-8 body bytes, seed)`.
3. Mask to 20 bits (`& 0xFFFFF`), format as 5-char lowercase hex.
4. Replace the placeholder with the computed value before sending.

This is handled transparently by `AnthropicMessageHandler` (a `DelegatingHandler` in the `HttpClient` pipeline), which intercepts every request to `/v1/messages` that carries an `anthropic-version` header.

### 4. System prompt prefix requirement

The server **rejects Sonnet and Opus models with HTTP 429** unless the system prompt array begins with the exact string:

> `"You are Claude Code, Anthropic's official CLI for Claude."`

This prefix is sent as the second block of the system prompt array (the first block is the billing attribution header). This is required because the 1P server (`claude.ai` path) uses this string to verify the request is a legitimate Claude Code CLI request before allowing subscription billing.

Source: `src/constants/system.ts` `DEFAULT_PREFIX` and the `WARNING` comment in `verifyApiKey()` in `src/services/api/claude.ts` of the official CLI.

---

## 📁 Project structure & code explanation

```
CC-CLI-Net/
├── Program.cs                          # Entry point, REPL loop, auth bootstrap
├── CchHasher.cs                        # CCH integrity token computation (xxHash64)
├── AttributionHeaderBuilder.cs         # Builds x-anthropic-billing-header string
├── AnthropicMessageHandler.cs          # HttpClient pipeline: injects CCH token
├── Chat/
│   └── AnthropicApiClient.cs           # HTTP client: streams /v1/messages responses
└── OAuth/
    ├── OAuthConstants.cs               # All OAuth / API constants (URLs, client ID, headers)
    ├── OAuthService.cs                 # Login, token exchange, silent refresh
    ├── OAuthTokens.cs                  # Token model + expiry check
    ├── PkceHelper.cs                   # PKCE verifier / challenge generation
    └── TokenStorage.cs                 # Saves/loads tokens from ~/.anthropic-cch-tokens.json
```

---

### `Program.cs` — Entry point

The top-level program that:
1. Tries to load saved tokens from `~/.anthropic-cch-tokens.json`.
2. If none exist, starts the browser-based OAuth login.
3. Otherwise, silently refreshes the token if it is close to expiry.
4. Creates an `AnthropicApiClient` and enters the REPL chat loop.
5. Handles the commands `exit`, `quit`, `reset`, `logout`, and `debug`.
6. On HTTP 401, deletes the stored tokens and exits (forces re-login on next run).

---

### `OAuth/OAuthConstants.cs`

A static class holding every constant shared across the project:

- API and OAuth endpoint URLs.
- The OAuth `client_id` of the official Claude Code CLI.
- OAuth scopes: `user:profile user:inference user:sessions:claude_code user:mcp_servers user:file_upload`.
- All `anthropic-beta` header values.
- The `anthropic-version` value (`2023-06-01`).
- The CLI version string (`2.1.87`) used in the `User-Agent`.
- The required CLI system prompt prefix.
- Model identifiers for Haiku 4.5, Sonnet 4.5, Sonnet 4.6, and Opus 4.6.
- Default model (`claude-sonnet-4-6`) and `max_tokens` (`8096`).

---

### `OAuth/OAuthService.cs`

Implements the full OAuth 2.0 PKCE flow:

- **`LoginAsync()`** — Opens the Anthropic consent page in the browser, starts a local `HttpListener` to capture the redirect callback, exchanges the authorization code for tokens, and validates the `state` parameter against CSRF.
- **`RefreshAsync()`** — Posts a `refresh_token` grant to the token endpoint to get a new access token.
- **`EnsureValidAsync()`** — Checks whether the current token is expired (or within 5 minutes of expiry) and silently refreshes + saves it if needed.

The 5-minute pre-expiry refresh window mirrors the `isOAuthTokenExpired()` function in `src/services/oauth/client.ts` of the official CLI.

---

### `OAuth/OAuthTokens.cs`

Immutable record holding:
- `AccessToken` — Bearer token for API calls.
- `RefreshToken` — Optional token for silent renewal.
- `ExpiresAt` — Absolute Unix timestamp in **milliseconds** (matching the TypeScript `Date.now()` convention).
- `Scope` — Granted OAuth scopes.
- `IsExpired()` — Returns `true` when the token is expired or will expire within 5 minutes.

---

### `OAuth/PkceHelper.cs`

Generates the PKCE code verifier and code challenge:
- **Verifier:** 32 cryptographically random bytes, base64url-encoded.
- **Challenge:** `base64url(SHA-256(verifier))` — standard `S256` method.

---

### `OAuth/TokenStorage.cs`

Persists tokens to `~/.anthropic-cch-tokens.json` (JSON, pretty-printed) between sessions:
- **`Save()`** — Serializes and writes the token file.
- **`Load()`** — Deserializes the token file; returns `null` on missing or corrupt file.
- **`Delete()`** — Removes the token file (used by the `logout` command).

---

### `CchHasher.cs`

Reverse-engineered implementation of the CCH integrity token algorithm:

- **Seed:** `0x6E52736AC806831E` — extracted from Bun's native CCH implementation.
- **Algorithm:** `xxHash64(UTF-8 body bytes, seed) & 0xFFFFF` → 5-character zero-padded lowercase hex.
- Uses `System.IO.Hashing.XxHash64` from the `System.IO.Hashing` NuGet package.
- Result is read as little-endian `uint64` (matching Bun's byte order).

The placeholder `cch=00000` is embedded in the body first; the real value replaces it after hashing.

---

### `AttributionHeaderBuilder.cs`

Builds the full `x-anthropic-billing-header` string:

```
x-anthropic-billing-header: cc_version=<version>; cc_entrypoint=<entrypoint>; cch=00000;
```

The `cch=00000` placeholder is replaced at request time by `AnthropicMessageHandler`.
The `cc_entrypoint` defaults to the `ANTHROPIC_ENTRYPOINT` environment variable, or `"unknown"`.
An optional `cc_workload` field (e.g. `"cron"`) can be appended for QoS routing.

---

### `AnthropicMessageHandler.cs`

A `DelegatingHandler` that sits in the `HttpClient` pipeline and intercepts outgoing requests. It activates only when **all three** conditions are true (matching the original Bun native implementation):

1. The request URL path contains `/v1/messages`.
2. The request has an `anthropic-version` header.
3. The serialized body contains the `cch=00000` placeholder.

When activated, it reads the body, computes the CCH hash via `CchHasher`, replaces the placeholder, and re-sets the `Content` before forwarding the request. The original `Content-Type` is preserved.

---

### `Chat/AnthropicApiClient.cs`

The main HTTP client for the Anthropic Messages API:

- Built on top of `HttpClient` with `AnthropicMessageHandler` as the pipeline handler.
- Sets all required default headers (version, beta headers, `x-app`, `User-Agent`, `X-Claude-Code-Session-Id`).
- **`StreamAsync()`** — POSTs to `/v1/messages` with `stream: true`, reads the SSE stream line by line, and yields each `text_delta` chunk as it arrives. Includes per-request `x-client-request-id` (random UUID) mirroring `buildFetch()` in the official CLI.
- **`BuildRequestBody()`** — Serializes the request JSON. The system prompt is sent as an array of `TextBlockParam` objects (not a plain string) with `cache_control: {type: "ephemeral"}` blocks, mirroring `buildSystemPromptBlocks()` / `splitSysPromptPrefix()` in the TypeScript source.
- **`TryExtractTextDelta()`** — Parses one SSE `data:` line and extracts the visible text from `content_block_delta` / `text_delta` events.
- **`UpdateToken()`** — Replaces the `Authorization: Bearer` header after a silent token refresh.

---

## 📋 Requirements

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) or later
- A **Claude Pro or Max** subscription (the OAuth flow uses subscription billing)
- A web browser (for the one-time login)

---

## 🚀 Getting started

```bash
# Clone the repository
git clone https://github.com/<your-username>/CC-CLI-Net.git
cd CC-CLI-Net

# Build
dotnet build

# Run
dotnet run --project CC-CLI-Net
```

On first launch the browser will open the Anthropic OAuth consent page.
After you approve, tokens are saved to `~/.anthropic-cch-tokens.json` and the chat loop starts.

---

## 💬 Available commands (REPL)

| Command | Description |
|---|---|
| `exit` / `quit` | Exits the application |
| `reset` | Clears the conversation history |
| `logout` | Deletes the saved tokens and exits |
| `debug` | Prints token details and active headers |

---

## 🤖 Supported models

| Constant | Model ID |
|---|---|
| `ModelHaiku45` | `claude-haiku-4-5-20251001` |
| `ModelSonnet45` | `claude-sonnet-4-5-20250929` |
| `ModelSonnet46` | `claude-sonnet-4-6` *(default)* |
| `ModelOpus46` | `claude-opus-4-6` |

To change the model, update `OAuthConstants.DefaultModel` in `OAuth/OAuthConstants.cs`.

---

## ⚖️ Limitations vs the original CLI

The official `claude` CLI is a full-featured agentic coding assistant. This project is intentionally minimal:

| Feature | `claude` CLI | CC-CLI-Net |
|---|---|---|
| Chat / streaming | ✅ | ✅ |
| Conversation history (in-session) | ✅ | ✅ |
| OAuth login & silent refresh | ✅ | ✅ |
| File editing / agentic tools | ✅ | ❌ |
| MCP server support | ✅ | ❌ |
| Project memory / CLAUDE.md | ✅ | ❌ |
| Image / file upload | ✅ | ❌ |
| Extended thinking (UI) | ✅ | ❌ |
| Slash commands | ✅ | ❌ |
| Bash / code execution | ✅ | ❌ |
| Multi-turn tool use | ✅ | ❌ |
| Cost tracking | ✅ | ❌ |

---

## 📄 License

[MIT](LICENSE) © Rainbowdashx1
