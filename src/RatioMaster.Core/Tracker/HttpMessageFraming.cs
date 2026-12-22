namespace RatioMaster.Core.Tracker
{
    using System.Globalization;
    using System.Text;

    /// <summary>
    /// Decides whether the bytes received so far form a complete HTTP response. Trackers behind keep-alive
    /// front ends (Cloudflare, nginx) never close the connection after answering an HTTP/1.1 request, so the
    /// reader must stop at the end of the message as declared by Content-Length or chunked encoding instead
    /// of waiting for EOF.
    /// </summary>
    public static class HttpMessageFraming
    {
        /// <summary>
        /// True when <paramref name="data"/> holds a whole response. False while more bytes may follow; also
        /// false for responses without length framing, which are complete only when the server closes.
        /// </summary>
        public static bool IsComplete(ReadOnlySpan<byte> data)
        {
            data = data[FinalResponseStart(data)..];
            var bodyStart = FindBodyStart(data);
            if (bodyStart < 0)
            {
                return false;
            }

            var headerText = Encoding.Latin1.GetString(data[..bodyStart]);
            var lines = headerText.Split(["\r\n", "\n"], StringSplitOptions.RemoveEmptyEntries);
            if (ParseStatusCode(lines.Length > 0 ? lines[0] : string.Empty) is 204 or 304)
            {
                return true;
            }

            string? transferEncoding = null;
            string? contentLength = null;
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon <= 0)
                {
                    continue;
                }

                var name = line[..colon].Trim();
                var value = line[(colon + 1)..].Trim();
                if (name.Equals("Transfer-Encoding", StringComparison.OrdinalIgnoreCase))
                {
                    transferEncoding = value;
                }
                else if (name.Equals("Content-Length", StringComparison.OrdinalIgnoreCase))
                {
                    contentLength = value;
                }
            }

            var body = data[bodyStart..];
            if (transferEncoding is not null && transferEncoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                return IsChunkedBodyComplete(body);
            }

            if (contentLength is not null && long.TryParse(contentLength, NumberStyles.Integer, CultureInfo.InvariantCulture, out var length) && length >= 0)
            {
                return body.Length >= length;
            }

            return false;
        }

        /// <summary>
        /// Gets where the answer itself starts. A server may send interim responses before it (103 Early Hints, for
        /// example), each a status line and headers without a body.
        /// </summary>
        public static int FinalResponseStart(ReadOnlySpan<byte> data)
        {
            var start = 0;
            while (true)
            {
                var length = FindBodyStart(data[start..]);
                if (length < 0 || ParseStatusCode(Encoding.Latin1.GetString(data.Slice(start, length)).Split('\r', '\n')[0]) is < 100 or >= 200)
                {
                    return start;
                }

                start += length;
            }
        }

        /// <summary>
        /// Gets the index of the first body byte, which is the one after the first empty line, or -1 while the header block is
        /// still incomplete. Lines may end with a line feed alone.
        /// </summary>
        public static int FindBodyStart(ReadOnlySpan<byte> data)
        {
            var next = 0;
            while (data[next..].IndexOf((byte)'\n') is >= 0 and var lineFeed)
            {
                next += lineFeed + 1;
                if (data[next..].StartsWith("\n"u8))
                {
                    return next + 1;
                }

                if (data[next..].StartsWith("\r\n"u8))
                {
                    return next + 2;
                }
            }

            return -1;
        }

        /// <summary>Gets the length that the first line of a chunk states, or null when it states none.</summary>
        internal static long? ParseChunkSize(ReadOnlySpan<byte> line) =>
            long.TryParse(Encoding.ASCII.GetString(line).Split(';')[0].Trim(), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var size) && size >= 0
                ? size
                : null;

        private static bool IsChunkedBodyComplete(ReadOnlySpan<byte> body)
        {
            var position = 0;
            while (true)
            {
                var lineEnd = body[position..].IndexOf("\r\n"u8);
                if (lineEnd < 0)
                {
                    return false;
                }

                if (ParseChunkSize(body.Slice(position, lineEnd)) is not { } chunkSize)
                {
                    // Malformed chunk size: let the caller read until the server closes.
                    return false;
                }

                position += lineEnd + 2;
                if (chunkSize == 0)
                {
                    // The last chunk is followed by optional trailers and a blank line.
                    var rest = body[position..];
                    return rest.StartsWith("\r\n"u8) || rest.IndexOf("\r\n\r\n"u8) >= 0;
                }

                // With the line break after it.
                if (chunkSize > body.Length - position - 2)
                {
                    return false;
                }

                position += (int)chunkSize + 2;
            }
        }

        private static int ParseStatusCode(string statusLine)
        {
            var parts = statusLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
                ? code
                : 0;
        }
    }
}
