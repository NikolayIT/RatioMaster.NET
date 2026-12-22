namespace RatioMaster.Core.Tracker
{
    using System.Globalization;
    using System.IO.Compression;
    using System.Text;

    using RatioMaster.Core.Bencode;

    using ZstdSharp;
    using ZstdSharp.Unsafe;

    /// <summary>A parsed raw HTTP tracker response: status, headers, decoded body and its bencode dictionary.</summary>
    public sealed class TrackerResponse
    {
        /// <summary>The largest answer read, packed or not; libtorrent stops at 1 MB. Nothing larger is a tracker's.</summary>
        internal const int MaxLength = 4 * 1024 * 1024;

        /// <summary>The largest window (8 MB) a zstd answer may ask for, as in browsers (RFC 9659); zstd itself allows 128 MB.</summary>
        private const int MaxZstdWindowLog = 23;

        private TrackerResponse(
            int statusCode,
            string statusLine,
            string rawHeaders,
            IReadOnlyDictionary<string, string> headers,
            byte[] body,
            BencodeDictionary? dictionary)
        {
            this.StatusCode = statusCode;
            this.StatusLine = statusLine;
            this.RawHeaders = rawHeaders;
            this.Headers = headers;
            this.Body = body;
            this.Dictionary = dictionary;
        }

        public int StatusCode { get; }

        public string StatusLine { get; }

        public string RawHeaders { get; }

        public IReadOnlyDictionary<string, string> Headers { get; }

        /// <summary>Gets the decoded body (dechunked and decompressed).</summary>
        public byte[] Body { get; }

        /// <summary>Gets the bencode dictionary parsed from the body, or null when the body was not bencode.</summary>
        public BencodeDictionary? Dictionary { get; }

        public bool IsRedirect => this.StatusCode is >= 300 and < 400 && this.Location is not null;

        public string? Location => this.Headers.TryGetValue("location", out var value) ? value : null;

        public static TrackerResponse Parse(byte[] data)
        {
            ArgumentNullException.ThrowIfNull(data);
            data = data[HttpMessageFraming.FinalResponseStart(data)..];

            var (headerLength, bodyStart) = FindHeaderBoundary(data);
            var rawHeaders = Encoding.Latin1.GetString(data, 0, headerLength);
            var lines = rawHeaders.Split(["\r\n", "\n"], StringSplitOptions.None);
            var statusLine = lines.Length > 0 ? lines[0] : string.Empty;
            var statusCode = ParseStatusCode(statusLine);

            var headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var line in lines.Skip(1))
            {
                var colon = line.IndexOf(':');
                if (colon > 0)
                {
                    headers[line[..colon].Trim()] = line[(colon + 1)..].Trim();
                }
            }

            var bodyBytes = data.AsSpan(bodyStart).ToArray();
            if (headers.TryGetValue("transfer-encoding", out var te) && te.Contains("chunked", StringComparison.OrdinalIgnoreCase))
            {
                bodyBytes = Dechunk(bodyBytes);
            }

            if (headers.TryGetValue("content-encoding", out var ce))
            {
                bodyBytes = Decompress(bodyBytes, ce);
            }

            var dictionary = statusCode is < 300 or >= 400 ? ReadDictionary(bodyBytes) : null;
            return new TrackerResponse(statusCode, statusLine, rawHeaders, headers, bodyBytes, dictionary);
        }

        /// <summary>
        /// Reads the tracker's answer, or returns null when it is none. What follows it is ignored, as the clients do, but not
        /// after an empty one: a plain "denied" or "deleted" begins like that.
        /// </summary>
        private static BencodeDictionary? ReadDictionary(ReadOnlySpan<byte> body)
        {
            body = SkipBlank(body);
            try
            {
                return BencodeParser.Parse(body, out var length) is BencodeDictionary dictionary
                    && (dictionary.Count > 0 || SkipBlank(body[length..]).IsEmpty)
                    ? dictionary
                    : null;
            }
            catch (BencodeException)
            {
                return null;
            }
        }

        /// <summary>Skips the line breaks or byte order mark a tracker's script can leave in front of its answer.</summary>
        private static ReadOnlySpan<byte> SkipBlank(ReadOnlySpan<byte> body)
        {
            if (body.StartsWith("\uFEFF"u8))
            {
                body = body[3..];
            }

            return body.TrimStart(" \t\r\n"u8);
        }

        private static (int HeaderLength, int BodyStart) FindHeaderBoundary(byte[] data)
        {
            for (var i = 0; i + 3 < data.Length; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n' && data[i + 2] == '\r' && data[i + 3] == '\n')
                {
                    return (i, i + 4);
                }
            }

            for (var i = 0; i + 1 < data.Length; i++)
            {
                if (data[i] == '\n' && data[i + 1] == '\n')
                {
                    return (i, i + 2);
                }
            }

            return (data.Length, data.Length);
        }

        private static int ParseStatusCode(string statusLine)
        {
            var parts = statusLine.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            return parts.Length >= 2 && int.TryParse(parts[1], NumberStyles.Integer, CultureInfo.InvariantCulture, out var code)
                ? code
                : 0;
        }

        private static byte[] Dechunk(byte[] body)
        {
            using var output = new MemoryStream();
            var position = 0;
            while (position < body.Length)
            {
                var lineEnd = IndexOfCrlf(body, position);
                if (lineEnd < 0)
                {
                    break;
                }

                var sizeText = Encoding.ASCII.GetString(body, position, lineEnd - position).Split(';')[0].Trim();
                if (!int.TryParse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var chunkSize) || chunkSize <= 0)
                {
                    break;
                }

                position = lineEnd + 2;
                chunkSize = Math.Min(chunkSize, body.Length - position);
                output.Write(body, position, chunkSize);
                position += chunkSize + 2; // skip the chunk data and its trailing CRLF
            }

            return output.ToArray();
        }

        private static int IndexOfCrlf(byte[] data, int start)
        {
            for (var i = start; i + 1 < data.Length; i++)
            {
                if (data[i] == '\r' && data[i + 1] == '\n')
                {
                    return i;
                }
            }

            return -1;
        }

        /// <summary>Unpacks a body in any of the ways the clients say they accept, up to <see cref="MaxLength"/> bytes.</summary>
        private static byte[] Decompress(byte[] body, string contentEncoding)
        {
            using var input = new MemoryStream(body);
            using var decompressor = Decompressor(contentEncoding.Trim().ToLowerInvariant(), body, input);
            if (decompressor is null)
            {
                return body;
            }

            using var output = new MemoryStream();
            try
            {
                var buffer = new byte[16 * 1024];
                while (output.Length < MaxLength && decompressor.Read(buffer) is > 0 and var read)
                {
                    output.Write(buffer, 0, read);
                }
            }
            catch (Exception ex) when (ex is InvalidDataException or InvalidOperationException or EndOfStreamException or ZstdException)
            {
                // Cut off or damaged, or not packed at all, whatever the header says: go on with what came out of it, or
                // with the body as it is.
                if (output.Length == 0)
                {
                    return body;
                }
            }

            return output.ToArray();
        }

        private static Stream? Decompressor(string encoding, byte[] body, Stream input)
        {
            switch (encoding)
            {
                case "gzip" or "x-gzip":
                    return new GZipStream(input, CompressionMode.Decompress);

                // The name stands for the zlib format, but some servers send the deflate data alone.
                case "deflate" or "x-deflate":
                    return body.Length > 1 && (body[0] & 0x0F) == 8 && ((body[0] << 8) | body[1]) % 31 == 0
                        ? new ZLibStream(input, CompressionMode.Decompress)
                        : new DeflateStream(input, CompressionMode.Decompress);
                case "br":
                    return new BrotliStream(input, CompressionMode.Decompress);
                case "zstd":
                    var zstd = new DecompressionStream(input);
                    zstd.SetParameter(ZSTD_dParameter.ZSTD_d_windowLogMax, MaxZstdWindowLog);
                    return zstd;
                default:
                    return null;
            }
        }
    }
}
