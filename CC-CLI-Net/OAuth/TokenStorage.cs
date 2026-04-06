using System.Text.Json;

namespace CC_CLI_Net.OAuth
{
    /// <summary>
    /// Persists OAuth tokens to ~/.anthropic-cch-tokens.json between sessions.
    /// </summary>
    public static class TokenStorage
    {
        private static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            ".anthropic-cch-tokens.json");

        public static void Save(OAuthTokens tokens)
        {
            var json = JsonSerializer.Serialize(tokens, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(FilePath, json);
        }

        public static OAuthTokens? Load()
        {
            if (!File.Exists(FilePath)) return null;
            try
            {
                var json = File.ReadAllText(FilePath);
                return JsonSerializer.Deserialize<OAuthTokens>(json);
            }
            catch { return null; }
        }

        public static void Delete()
        {
            if (File.Exists(FilePath))
                File.Delete(FilePath);
        }

        public static string StoragePath => FilePath;
    }
}
