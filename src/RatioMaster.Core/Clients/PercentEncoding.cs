namespace RatioMaster.Core.Clients
{
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Percent-encoding as the emulated clients do it: ASCII letters and digits are kept, and so are the client's
    /// own unreserved characters (<see cref="ClientProfile.Unreserved"/>); every other byte becomes %xx. With no
    /// unreserved characters this is what the old app did (RandomStringGenerator.Generate(string, upperCase)).
    /// </summary>
    public static class PercentEncoding
    {
        /// <summary>What can stand in a value of a query as it is, besides letters and digits; "&amp;" and "+" mean something else there.</summary>
        private const string QuerySafe = "-_.!~*'():@/,;=$?";

        /// <summary>Percent-encodes the Latin-1 bytes of <paramref name="value"/>.</summary>
        public static string Encode(string value, bool upperCase = false, string unreserved = "")
        {
            ArgumentNullException.ThrowIfNull(value);
            ArgumentNullException.ThrowIfNull(unreserved);
            var builder = new StringBuilder(value.Length * 3);
            foreach (var ch in value)
            {
                AppendByte(builder, ch, upperCase, unreserved);
            }

            return builder.ToString();
        }

        /// <summary>Percent-encodes raw bytes.</summary>
        public static string Encode(ReadOnlySpan<byte> bytes, bool upperCase = false, string unreserved = "")
        {
            ArgumentNullException.ThrowIfNull(unreserved);
            var builder = new StringBuilder(bytes.Length * 3);
            foreach (var b in bytes)
            {
                AppendByte(builder, (char)b, upperCase, unreserved);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Brings a value somebody typed into the form it has in an announce, with the same bytes as <see cref="Decode"/> gets
        /// from it: its %xx escapes stay as they are, and what cannot stand in a query becomes one.
        /// </summary>
        public static string EscapeTyped(string value)
        {
            value = ToLatin1(value);
            var builder = new StringBuilder(value.Length + 8);
            for (var i = 0; i < value.Length; i++)
            {
                if (TryReadEscape(value, i, out _))
                {
                    builder.Append(value, i, 3);
                    i += 2;
                }
                else if (char.IsAsciiLetterOrDigit(value[i]) || QuerySafe.Contains(value[i], StringComparison.Ordinal))
                {
                    builder.Append(value[i]);
                }
                else
                {
                    AppendByte(builder, (char)(byte)value[i], upperCase: true, unreserved: string.Empty);
                }
            }

            return builder.ToString();
        }

        /// <summary>
        /// Turns a percent-encoded value back into its bytes; anything that is not a %xx escape is one Latin-1 byte, or the
        /// bytes of its UTF-8 when it is not in Latin-1.
        /// </summary>
        public static byte[] Decode(string value)
        {
            value = ToLatin1(value);
            var bytes = new List<byte>(value.Length);
            for (var i = 0; i < value.Length; i++)
            {
                if (TryReadEscape(value, i, out var escaped))
                {
                    bytes.Add(escaped);
                    i += 2;
                }
                else
                {
                    bytes.Add((byte)value[i]);
                }
            }

            return [.. bytes];
        }

        /// <summary>Puts the bytes of its UTF-8, as Latin-1 characters, in the place of every character that is not in Latin-1.</summary>
        private static string ToLatin1(string value)
        {
            ArgumentNullException.ThrowIfNull(value);
            return value.All(c => c <= byte.MaxValue)
                ? value
                : string.Concat(value.EnumerateRunes().Select(r => r.Value <= byte.MaxValue ? r.ToString() : Encoding.Latin1.GetString(Encoding.UTF8.GetBytes(r.ToString()))));
        }

        private static bool TryReadEscape(string value, int at, out byte escaped)
        {
            escaped = 0;
            return value[at] == '%' && at + 2 < value.Length
                && byte.TryParse(value.AsSpan(at + 1, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out escaped);
        }

        private static void AppendByte(StringBuilder builder, char ch, bool upperCase, string unreserved)
        {
            if (ch < 127 && (char.IsLetterOrDigit(ch) || unreserved.Contains(ch, StringComparison.Ordinal)))
            {
                builder.Append(ch);
                return;
            }

            builder.Append('%');
            var hex = Convert.ToString(ch, 16);
            if (upperCase)
            {
                hex = hex.ToUpperInvariant();
            }

            if (hex.Length == 1)
            {
                builder.Append('0');
            }

            builder.Append(hex);
        }
    }
}
