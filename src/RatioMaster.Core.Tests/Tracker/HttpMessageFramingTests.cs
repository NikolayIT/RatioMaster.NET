namespace RatioMaster.Core.Tests.Tracker
{
    using System.Text;

    using RatioMaster.Core.Tracker;

    public class HttpMessageFramingTests
    {
        [Fact]
        public void IncompleteHeadersAreNotComplete()
        {
            Assert.False(HttpMessageFraming.IsComplete(Bytes("HTTP/1.1 200 OK\r\nContent-Length: 5\r\n")));
        }

        [Fact]
        public void ContentLengthIsHonoured()
        {
            Assert.False(HttpMessageFraming.IsComplete(Bytes("HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\nd1:")));
            Assert.True(HttpMessageFraming.IsComplete(Bytes("HTTP/1.1 200 OK\r\nContent-Length: 5\r\n\r\nd1:ae")));
            Assert.True(HttpMessageFraming.IsComplete(Bytes("HTTP/1.1 200 OK\r\ncontent-length: 0\r\n\r\n")));
        }

        [Fact]
        public void ChunkedBodyIsCompleteAfterTheLastChunk()
        {
            const string head = "HTTP/1.1 200 OK\r\nTransfer-Encoding: chunked\r\n\r\n";
            Assert.False(HttpMessageFraming.IsComplete(Bytes(head + "3\r\nabc\r\n")));
            Assert.False(HttpMessageFraming.IsComplete(Bytes(head + "3\r\nabc\r\n0\r\n")));
            Assert.True(HttpMessageFraming.IsComplete(Bytes(head + "3\r\nabc\r\n0\r\n\r\n")));
            Assert.True(HttpMessageFraming.IsComplete(Bytes(head + "3;ext=1\r\nabc\r\n0\r\nX-Trailer: 1\r\n\r\n")));

            // Sizes no body can have; adding to them must not come out negative.
            Assert.False(HttpMessageFraming.IsComplete(Bytes(head + "7fffffff\r\nabc")));
            Assert.False(HttpMessageFraming.IsComplete(Bytes(head + "7fffffffffffffff\r\nabc\r\n0\r\n\r\n")));
        }

        [Fact]
        public void WithoutFramingTheMessageEndsOnlyWithTheConnection()
        {
            Assert.False(HttpMessageFraming.IsComplete(Bytes("HTTP/1.0 200 OK\r\nContent-Type: text/plain\r\n\r\nd1:ae")));
        }

        [Fact]
        public void BodilessStatusesAreCompleteAtTheHeaders()
        {
            Assert.True(HttpMessageFraming.IsComplete(Bytes("HTTP/1.1 204 No Content\r\n\r\n")));
            Assert.True(HttpMessageFraming.IsComplete(Bytes("HTTP/1.1 304 Not Modified\r\nContent-Length: 10\r\n\r\n")));
        }

        [Fact]
        public void InterimResponsesAreNotTheAnswer()
        {
            const string hints = "HTTP/1.1 100 Continue\r\n\r\nHTTP/1.1 103 Early Hints\r\nLink: </x>\r\n\r\n";
            Assert.False(HttpMessageFraming.IsComplete(Bytes(hints)));
            Assert.False(HttpMessageFraming.IsComplete(Bytes(hints + "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\n")));
            Assert.True(HttpMessageFraming.IsComplete(Bytes(hints + "HTTP/1.1 200 OK\r\nContent-Length: 2\r\n\r\nde")));
            Assert.Equal(hints.Length, HttpMessageFraming.FinalResponseStart(Bytes(hints + "HTTP/1.1 200 OK\r\n\r\n")));
        }

        [Fact]
        public void BareLineFeedsAreAcceptedAsHeaderTerminator()
        {
            Assert.True(HttpMessageFraming.IsComplete(Bytes("HTTP/1.1 200 OK\nContent-Length: 2\n\nok")));
        }

        /// <summary>Peers are any bytes, also those of two line breaks, and were taken for the end of the headers then.</summary>
        [Theory]
        [InlineData("HTTP/1.1 200 OK\n\n", "a\r\n\r\nb")]
        [InlineData("HTTP/1.1 200 OK\r\n\r\n", "a\n\nb")]
        [InlineData("HTTP/1.1 200 OK\nX: 1\n\r\n", "a\r\n\r\nb")]
        [InlineData("HTTP/1.1 200 OK\r\nX: 1\r\n\n", "")]
        public void TheBodyBeginsAfterTheFirstEmptyLine(string headers, string body)
        {
            Assert.Equal(headers.Length, HttpMessageFraming.FindBodyStart(Bytes(headers + body)));
            Assert.Equal(-1, HttpMessageFraming.FindBodyStart(Bytes(headers[..^1])));

            var response = TrackerResponse.Parse(Bytes(headers + body));
            Assert.Equal(200, response.StatusCode);
            Assert.Equal(body, Encoding.Latin1.GetString(response.Body));
            Assert.Equal(headers.TrimEnd(), response.RawHeaders);
        }

        private static byte[] Bytes(string text) => Encoding.Latin1.GetBytes(text);
    }
}
