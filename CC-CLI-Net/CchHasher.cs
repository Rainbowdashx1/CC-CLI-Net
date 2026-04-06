using System.Buffers.Binary;
using System.IO.Hashing;
using System.Text;

namespace CC_CLI_Net
{
    /// <summary>
    /// Computes the CCH (Client Content Hash) integrity token included in
    /// the x-anthropic-billing-header.
    ///
    /// Algorithm (reverse-engineered from Bun's native HTTP stack):
    ///   xxHash64(body_bytes, seed) &amp; 0xFFFFF  →  5-char zero-padded lowercase hex.
    /// </summary>
    public static class CchHasher
    {
        /// <summary>Seed reverse-engineered from Bun's native CCH implementation.</summary>
        private const ulong Seed = 0x6E52736AC806831E;

        /// <summary>20-bit mask → 5 hex characters.</summary>
        private const ulong Mask = 0xFFFFF;

        /// <summary>Placeholder present in the body before the hash is computed.</summary>
        public const string Placeholder = "cch=00000";

        /// <summary>
        /// Computes the CCH hash over <paramref name="body"/> (which must already
        /// contain the <c>cch=00000</c> placeholder) and returns a 5-character
        /// zero-padded lowercase hex string.
        /// </summary>
        public static string Compute(string body)
        {
            var bytes = Encoding.UTF8.GetBytes(body);

            // XxHash64.Hash writes the result in little-endian byte order.
            var hashBytes = XxHash64.Hash(bytes, unchecked((long)Seed));
            var hashValue = BinaryPrimitives.ReadUInt64LittleEndian(hashBytes);

            return (hashValue & Mask).ToString("x5");
        }

        /// <summary>
        /// Replaces the first occurrence of <c>cch=00000</c> with <c>cch=&lt;value&gt;</c>.
        /// </summary>
        public static string ReplacePlaceholder(string body, string cch)
            => body.Replace(Placeholder, $"cch={cch}", StringComparison.Ordinal);

        /// <summary>Returns <c>true</c> when <paramref name="body"/> contains the placeholder.</summary>
        public static bool HasPlaceholder(string body)
            => body.Contains(Placeholder, StringComparison.Ordinal);
    }
}
