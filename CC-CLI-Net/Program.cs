using CC_CLI_Net.Chat;
using CC_CLI_Net.OAuth;

Console.OutputEncoding = System.Text.Encoding.UTF8;

// ── Banner ─────────────────────────────────────────────────────────────────
Console.ForegroundColor = ConsoleColor.Magenta;
Console.WriteLine("╔══════════════════════════════════════════╗");
Console.WriteLine("║       Claude Console  (C# / .NET 10)     ║");
Console.WriteLine("╚══════════════════════════════════════════╝");
Console.ResetColor();

// ── 1. Authentication ──────────────────────────────────────────────────────
var tokens = TokenStorage.Load();

if (tokens is null)
{
    Console.WriteLine($"\nNo saved credentials found at {TokenStorage.StoragePath}");
    Console.WriteLine("Starting OAuth login flow...");
    tokens = await OAuthService.LoginAsync();
    TokenStorage.Save(tokens);

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"\n✅ Login successful! Tokens saved to {TokenStorage.StoragePath}");
    Console.ResetColor();
}
else
{
    tokens = await OAuthService.EnsureValidAsync(tokens);

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"\n✅ Loaded saved credentials from {TokenStorage.StoragePath}");
    Console.ResetColor();
}

// ── 2. Chat loop ───────────────────────────────────────────────────────────
using var client = new AnthropicApiClient(tokens);
var history = new List<object>();

Console.ForegroundColor = ConsoleColor.Yellow;
Console.WriteLine($"\nModel   : {OAuthConstants.DefaultModel}");
Console.WriteLine("Commands: 'exit' to quit · 'reset' to clear history · 'logout' to remove saved tokens");
Console.WriteLine(new string('─', 50));
Console.ResetColor();

while (true)
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.Write("\nYou: ");
    Console.ResetColor();

    var input = Console.ReadLine();

    if (input is null)
        break;

    switch (input.Trim().ToLowerInvariant())
    {
        case "exit":
        case "quit":
            goto done;

        case "reset":
            history.Clear();
            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine("[Conversation history cleared]");
            Console.ResetColor();
            continue;

        case "logout":
            TokenStorage.Delete();
            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine("[Tokens deleted. Restart the app to log in again]");
            Console.ResetColor();
            goto done;

        case "debug":
            Console.ForegroundColor = ConsoleColor.DarkCyan;
            Console.WriteLine($"[Token] AccessToken[:40]: {tokens.AccessToken[..Math.Min(40, tokens.AccessToken.Length)]}...");
            Console.WriteLine($"[Token] Scope:     {tokens.Scope}");
            Console.WriteLine($"[Token] ExpiresAt: {DateTimeOffset.FromUnixTimeMilliseconds(tokens.ExpiresAt):O}");
            Console.WriteLine($"[Token] Expired:   {tokens.IsExpired()}");
            Console.WriteLine($"[Headers] anthropic-version: {CC_CLI_Net.OAuth.OAuthConstants.AnthropicVersion}");
            Console.WriteLine($"[Headers] anthropic-beta:    {CC_CLI_Net.OAuth.OAuthConstants.ClaudeCodeBetaHeader}, {CC_CLI_Net.OAuth.OAuthConstants.OAuthBetaHeader}");
            Console.WriteLine($"[Headers] User-Agent:        claude-cli/{CC_CLI_Net.OAuth.OAuthConstants.ClaudeCodeVersion} (ant, cli)");
            Console.ResetColor();
            continue;
    }

    if (string.IsNullOrWhiteSpace(input))
        continue;

    history.Add(new { role = "user", content = input });

    Console.ForegroundColor = ConsoleColor.Green;
    Console.Write("\nClaude: ");
    Console.ResetColor();

    var fullReply = new System.Text.StringBuilder();

    try
    {
        // Silently refresh the token before each request if it has expired.
        tokens = await OAuthService.EnsureValidAsync(tokens);
        client.UpdateToken(tokens);

        await foreach (var chunk in client.StreamAsync(history))
        {
            Console.Write(chunk);
            fullReply.Append(chunk);
        }

        Console.WriteLine();
        history.Add(new { role = "assistant", content = fullReply.ToString() });
    }
    catch (HttpRequestException ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\n[HTTP error] {ex.Message}");
        Console.ResetColor();

        // Remove the user message that caused the failure so the history stays clean.
        history.RemoveAt(history.Count - 1);

        if (ex.Message.Contains("401"))
        {
            Console.ForegroundColor = ConsoleColor.DarkYellow;
            Console.WriteLine("Session expired. Run the app again to log in.");
            Console.ResetColor();
            TokenStorage.Delete();
            break;
        }
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\n[Error] {ex.Message}");
        Console.ResetColor();
        history.RemoveAt(history.Count - 1);
    }
}

done:
Console.ForegroundColor = ConsoleColor.Magenta;
Console.WriteLine("\nGoodbye!");
Console.ResetColor();
