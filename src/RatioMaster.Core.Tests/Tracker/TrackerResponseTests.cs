namespace RatioMaster.Core.Tests.Tracker
{
    using System.Buffers.Binary;
    using System.IO.Compression;
    using System.Text;

    using RatioMaster.Core.Bencode;
    using RatioMaster.Core.Tracker;

    public class TrackerResponseTests
    {
        [Fact]
        public void ParsesPlainBencodeBody()
        {
            var response = TrackerResponse.Parse(Http("Content-Type: text/plain\r\n", SampleAnnounceBody()));

            Assert.Equal(200, response.StatusCode);
            Assert.NotNull(response.Dictionary);
            Assert.Equal(1800, response.Dictionary!.GetInteger("interval"));
            Assert.False(response.IsRedirect);
        }

        [Fact]
        public void ParsesGzipEncodedBody()
        {
            var body = SampleAnnounceBody();
            using var compressed = new MemoryStream();
            using (var gzip = new GZipStream(compressed, CompressionMode.Compress, leaveOpen: true))
            {
                gzip.Write(body);
            }

            var response = TrackerResponse.Parse(Http("Content-Encoding: gzip\r\n", compressed.ToArray()));

            Assert.NotNull(response.Dictionary);
            Assert.Equal(12, response.Dictionary!.GetInteger("complete"));
        }

        /// <summary>The compressions the emulated clients say they accept. Cloudflare answers with zstd to the ones that list it.</summary>
        [Theory]
        [InlineData("gzip")]
        [InlineData("deflate")]
        [InlineData("deflate", "raw")]
        [InlineData("br")]
        [InlineData("zstd")]
        public void ParsesEveryCompressionTheClientsAccept(string encoding, string? variant = null)
        {
            var response = TrackerResponse.Parse(Http($"Content-Encoding: {encoding}\r\n", Compress(SampleAnnounceBody(), variant ?? encoding)));

            Assert.NotNull(response.Dictionary);
            Assert.Equal(12, response.Dictionary.GetInteger("complete"));
        }

        /// <summary>Some servers announce a compression and send the body as it is, or forget the end of the stream.</summary>
        [Theory]
        [InlineData("gzip")]
        [InlineData("deflate")]
        [InlineData("br")]
        [InlineData("zstd")]
        public void ReadsABodyThatIsNotCompressedAfterAll(string encoding)
        {
            var response = TrackerResponse.Parse(Http($"Content-Encoding: {encoding}\r\n", SampleAnnounceBody()));

            Assert.NotNull(response.Dictionary);
            Assert.Equal(12, response.Dictionary.GetInteger("complete"));
        }

        [Fact]
        public void ReadsAGzipBodyWithoutItsChecksum()
        {
            var response = TrackerResponse.Parse(Http("Content-Encoding: gzip\r\n", Compress(SampleAnnounceBody(), "gzip")[..^8]));

            Assert.NotNull(response.Dictionary);
        }

        [Theory]
        [InlineData("gzip")]
        [InlineData("zstd")]
        public void DoesNotUnpackMoreThanAnAnswerCanBe(string encoding)
        {
            var response = TrackerResponse.Parse(Http($"Content-Encoding: {encoding}\r\n", Compress(new byte[50_000_000], encoding)));

            Assert.InRange(response.Body.Length, TrackerResponse.MaxLength, TrackerResponse.MaxLength + 100_000);
            Assert.Null(response.Dictionary);
        }

        [Theory]
        [InlineData("\r\n\n ")]
        [InlineData("\u00EF\u00BB\u00BF")] // a byte order mark
        public void SkipsBlanksBeforeTheDictionary(string blanks)
        {
            var response = TrackerResponse.Parse(Http(string.Empty, [.. Encoding.Latin1.GetBytes(blanks), .. SampleAnnounceBody()]));

            Assert.NotNull(response.Dictionary);
        }

        [Theory]
        [InlineData("de", true)]
        [InlineData("de\r\n", true)]
        [InlineData("d8:intervali60ee<!-- 5 ms -->", true)]
        [InlineData("denied", false)]
        public void AnEmptyDictionaryHasToBeTheWholeAnswer(string body, bool isAnswer)
        {
            var response = TrackerResponse.Parse(Http(string.Empty, Encoding.ASCII.GetBytes(body)));

            Assert.Equal(isAnswer, response.Dictionary is not null);
        }

        [Theory]
        [InlineData("<html>", true)]
        [InlineData("\r\ndatabase error", true)]
        [InlineData("denied", true)]
        [InlineData("d8:intervali60e", false)]
        [InlineData("d", false)]
        [InlineData("de", false)]
        [InlineData("\r\n", false)]
        [InlineData("", false)]
        public void ATextIsNoPartOfAnAnswer(string body, bool isPage) =>
            Assert.Equal(isPage, TrackerResponse.Parse(Http(string.Empty, Encoding.ASCII.GetBytes(body))).IsPage);

        [Fact]
        public void TakesTheAnswerAfterInterimResponses()
        {
            byte[] data = [.. "HTTP/1.1 103 Early Hints\r\nLink: </x>\r\n\r\n"u8, .. Http("X-Tracker: demo\r\n", SampleAnnounceBody())];

            var response = TrackerResponse.Parse(data);

            Assert.Equal(200, response.StatusCode);
            Assert.Equal("demo", response.Headers["X-Tracker"]);
            Assert.NotNull(response.Dictionary);
        }

        [Theory]
        [InlineData("7fffffff")]
        [InlineData("80000000")]
        [InlineData("ffffffffff;name=value")]
        public void ChunkSizesBeyondTheBodyAreCutToIt(string size)
        {
            byte[] body = [.. Encoding.ASCII.GetBytes(size + "\r\n"), .. SampleAnnounceBody()];

            var response = TrackerResponse.Parse(Http("Transfer-Encoding: chunked\r\n", body));

            Assert.NotNull(response.Dictionary);
        }

        /// <summary>Casting them to int made an interval of 4294967295 seconds -1, and so the shortest one allowed.</summary>
        [Theory]
        [InlineData(4294967295, int.MaxValue)]
        [InlineData(5000000000, int.MaxValue)]
        [InlineData(-1, null)]
        [InlineData(0, 0)]
        public void KeepsNumbersInRange(long sent, int? expected)
        {
            var dictionary = new BencodeDictionary().Set("interval", sent).Set("complete", sent).Set("incomplete", sent);
            var announce = AnnounceResponse.Parse(dictionary);
            var hash = new byte[20];
            var files = new BencodeDictionary().Set(Encoding.Latin1.GetString(hash), dictionary);
            var scrape = ScrapeResponse.Parse(new BencodeDictionary().Set("files", files), hash);

            Assert.Equal((expected, expected, expected), (announce.Interval, announce.Complete, announce.Incomplete));
            Assert.Equal((expected, expected), (scrape.Complete, scrape.Incomplete));
        }

        [Fact]
        public void ParsesChunkedBody()
        {
            var body = SampleAnnounceBody();
            var half = body.Length / 2;
            var chunked = new StringBuilder();
            chunked.Append(half.ToString("x")).Append("\r\n").Append(Encoding.Latin1.GetString(body, 0, half)).Append("\r\n");
            chunked.Append((body.Length - half).ToString("x")).Append("\r\n").Append(Encoding.Latin1.GetString(body, half, body.Length - half)).Append("\r\n");
            chunked.Append("0\r\n\r\n");

            var response = TrackerResponse.Parse(Http("Transfer-Encoding: chunked\r\n", Encoding.Latin1.GetBytes(chunked.ToString())));

            Assert.NotNull(response.Dictionary);
            Assert.Equal(1800, response.Dictionary!.GetInteger("interval"));
        }

        [Fact]
        public void DetectsRedirect()
        {
            var data = Encoding.Latin1.GetBytes("HTTP/1.1 302 Found\r\nLocation: http://other/announce\r\nContent-Length: 0\r\n\r\n");
            var response = TrackerResponse.Parse(data);

            Assert.Equal(302, response.StatusCode);
            Assert.True(response.IsRedirect);
            Assert.Equal("http://other/announce", response.Location);
            Assert.Null(response.Dictionary);
        }

        [Fact]
        public void ParsesFailureReason()
        {
            var body = new BencodeDictionary().Set("failure reason", "torrent not registered").ToBytes();
            var response = TrackerResponse.Parse(Http(string.Empty, body));
            var announce = AnnounceResponse.Parse(response.Dictionary!);

            Assert.True(announce.HasFailure);
            Assert.Equal("torrent not registered", announce.FailureReason);
        }

        /// <summary>It passed for a normal answer.</summary>
        [Theory]
        [InlineData("")]
        [InlineData(" \n")]
        public void ARefusalWithoutAReasonIsStillOne(string reason)
        {
            var dictionary = new BencodeDictionary().Set("failure reason", reason);

            var announce = AnnounceResponse.Parse(dictionary);
            var scrape = ScrapeResponse.Parse(dictionary, new byte[20]);

            Assert.True(announce.HasFailure);
            Assert.True(scrape.HasFailure);
            Assert.Equal("failure reason: \"\"", announce.FailureReason);
            Assert.Equal("failure reason: \"\"", scrape.FailureReason);
        }

        [Fact]
        public void ParsesCompactPeers()
        {
            var peers = new byte[12];
            new byte[] { 1, 2, 3, 4 }.CopyTo(peers, 0);
            BinaryPrimitives.WriteUInt16BigEndian(peers.AsSpan(4), 6881);
            new byte[] { 5, 6, 7, 8 }.CopyTo(peers, 6);
            BinaryPrimitives.WriteUInt16BigEndian(peers.AsSpan(10), 80);

            var body = new BencodeDictionary().Set("interval", 900).Set("peers", new BencodeString(peers)).ToBytes();
            var announce = AnnounceResponse.Parse(TrackerResponse.Parse(Http(string.Empty, body)).Dictionary!);

            Assert.Equal(2, announce.Peers.Count);
            Assert.Equal("1.2.3.4", announce.Peers[0].Ip);
            Assert.Equal(6881, announce.Peers[0].Port);
            Assert.Equal("5.6.7.8", announce.Peers[1].Ip);
            Assert.Equal(80, announce.Peers[1].Port);
        }

        [Fact]
        public void ParsesDictionaryPeers()
        {
            var peerList = new BencodeList(
            [
                new BencodeDictionary().Set("ip", "10.0.0.1").Set("port", 51413).Set("peer id", "-UT3320-abcdefghijkl"),
            ]);
            var body = new BencodeDictionary().Set("interval", 600).Set("peers", peerList).ToBytes();
            var announce = AnnounceResponse.Parse(TrackerResponse.Parse(Http(string.Empty, body)).Dictionary!);

            Assert.Single(announce.Peers);
            Assert.Equal("10.0.0.1", announce.Peers[0].Ip);
            Assert.Equal(51413, announce.Peers[0].Port);
            Assert.Equal("-UT3320-abcdefghijkl", announce.Peers[0].PeerId);
            Assert.Equal(600, announce.Interval);
        }

        [Fact]
        public void CollectsTheOtherValuesForLogging()
        {
            var body = new BencodeDictionary()
                .Set("interval", 1800)
                .Set("min interval", 900)
                .Set("tracker id", "abc")
                .Set("peers", "123456")
                .ToBytes();
            var announce = AnnounceResponse.Parse(TrackerResponse.Parse(Http(string.Empty, body)).Dictionary!);

            Assert.Equal(900, announce.MinInterval);
            Assert.Equal("abc", announce.TrackerId);
            Assert.Equal(["interval: 1800", "min interval: 900", "tracker id: abc"], announce.ExtraValues);
        }

        /// <summary>Each of them becomes a line of the log, and an answer has room for a hundred thousand.</summary>
        [Fact]
        public void DoesNotCollectMoreValuesThanAreWorthReading()
        {
            var dictionary = new BencodeDictionary().Set("\n" + new string('k', 100_000), 1);
            for (var i = 0; i < 1000; i++)
            {
                dictionary.Set("x" + i, i);
            }

            var values = AnnounceResponse.Parse(dictionary).ExtraValues;

            Assert.Equal(50, values.Count);
            Assert.StartsWith(" kkk", values[0], StringComparison.Ordinal);
            Assert.InRange(values[0].Length, 1000, 1010);
        }

        [Fact]
        public void KeepsHeadersAccessible()
        {
            var response = TrackerResponse.Parse(Http("Content-Type: text/plain; charset=utf-8\r\nX-Tracker: demo\r\n", SampleAnnounceBody()));
            Assert.Equal("demo", response.Headers["x-tracker"]);
            Assert.Contains("charset=utf-8", response.Headers["content-type"], StringComparison.Ordinal);
        }

        private static byte[] Http(string headers, byte[] body) =>
            [.. Encoding.Latin1.GetBytes("HTTP/1.1 200 OK\r\n" + headers + "\r\n"), .. body];

        private static byte[] Compress(byte[] body, string format)
        {
            using var output = new MemoryStream();
            using (Stream compressor = format switch
            {
                "gzip" => new GZipStream(output, CompressionMode.Compress, leaveOpen: true),
                "deflate" => new ZLibStream(output, CompressionMode.Compress, leaveOpen: true),
                "raw" => new DeflateStream(output, CompressionMode.Compress, leaveOpen: true),
                "br" => new BrotliStream(output, CompressionMode.Compress, leaveOpen: true),
                _ => new ZstdSharp.CompressionStream(output),
            })
            {
                compressor.Write(body);
            }

            return output.ToArray();
        }

        private static byte[] SampleAnnounceBody()
        {
            return new BencodeDictionary()
                .Set("interval", 1800)
                .Set("complete", 12)
                .Set("incomplete", 3)
                .ToBytes();
        }
    }
}
