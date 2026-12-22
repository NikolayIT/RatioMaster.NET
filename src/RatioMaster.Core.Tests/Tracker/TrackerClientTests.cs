namespace RatioMaster.Core.Tests.Tracker
{
    using System.Security.Authentication;
    using System.Text;

    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tracker;

    /// <summary>
    /// The engine treats <see cref="TrackerException"/> as "this announce did not happen, retry later". Anything
    /// else escaping the client would end the session's run loop, so every failure must arrive as that type.
    /// </summary>
    public class TrackerClientTests
    {
        private static readonly ClientProfile Profile = ClientProfileCatalog.Load().GetByName("uTorrent 3.6.0");
        private static readonly byte[] InfoHash = Enumerable.Range(0, 20).Select(i => (byte)(i + 1)).ToArray();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task ReportsARefusedCertificateAsATrackerException()
        {
            var client = ClientOver(new ThrowingTransport(new AuthenticationException("The remote certificate is invalid.")));

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.AnnounceAsync(Profile, "https://tracker.test/announce", Values(), TrackerEvent.Started, ProxySettings.None, false, Ct));

            Assert.Contains("not trusted", error.Message, StringComparison.Ordinal);
            Assert.Contains("Ignore TLS certificate errors", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task WrapsUnexpectedTransportFailuresForAnnounceAndScrape()
        {
            var client = ClientOver(new ThrowingTransport(new InvalidOperationException("boom")));

            var announce = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.None, ProxySettings.None, false, Ct));
            var scrape = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.ScrapeAsync(Profile, "http://tracker.test/announce", "%01", InfoHash, ProxySettings.None, false, Ct));

            Assert.Contains("boom", announce.Message, StringComparison.Ordinal);
            Assert.Contains("boom", scrape.Message, StringComparison.Ordinal);
            Assert.IsType<InvalidOperationException>(announce.InnerException);
        }

        /// <summary>The Tracker tab said of a scrape that it brought 0 peers.</summary>
        [Fact]
        public async Task OnlyAnAcceptedAnnounceHasANumberOfPeers()
        {
            Assert.Equal(1, (await ExchangeAsync("d5:peers6:123456e")).PeerCount);
            Assert.Equal(0, (await ExchangeAsync("d5:peers0:e")).PeerCount);
            Assert.Null((await ExchangeAsync("d14:failure reason2:noe")).PeerCount);

            var scrape = await ClientOver(new ScriptedTransport("HTTP/1.1 200 OK\r\n\r\nd5:filesdee"u8.ToArray()))
                .ScrapeAsync(Profile, "http://tracker.test/announce", "%01", InfoHash, ProxySettings.None, false, Ct);
            Assert.Null(scrape.Exchange.PeerCount);

            static async Task<TrackerExchange> ExchangeAsync(string answer)
            {
                var client = ClientOver(new ScriptedTransport(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\n\r\n" + answer)));
                return (await client.AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.None, ProxySettings.None, false, Ct)).Exchange;
            }
        }

        /// <summary>
        /// A web page in the tracker's place, an error page or a parked domain's, used to pass for an accepted announce:
        /// the torrent went on "uploading" to a tracker that never heard of it.
        /// </summary>
        [Theory]
        [InlineData("HTTP/1.1 403 Forbidden", "<html><title>403</title></html>", "HTTP/1.1 403 Forbidden")]
        [InlineData("HTTP/1.1 200 OK", "<html>This domain is for sale</html>", "HTTP/1.1 200 OK")]
        [InlineData("HTTP/1.1 400 Bad Request", "Unknown\tpasskey\n", "HTTP/1.1 400 Bad Request: Unknown passkey")]
        [InlineData("HTTP/1.1 200 OK", "", "HTTP/1.1 200 OK")]
        [InlineData("HTTP/1.1 403 Forbidden", "denied\r\n", "HTTP/1.1 403 Forbidden: denied")]
        [InlineData("HTTP/1.1 200 OK", "deleted torrent", "HTTP/1.1 200 OK: deleted torrent")]
        [InlineData("HTTP/1.1 302 Found\r\nLocation: ftp://x/", "", "HTTP/1.1 302 Found")]
        public async Task AnAnswerThatIsNotATrackersIsAFailure(string head, string body, string expected)
        {
            var client = ClientOver(new ScriptedTransport(Encoding.ASCII.GetBytes(head + "\r\n\r\n" + body)));

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.Started, ProxySettings.None, false, Ct));

            Assert.Equal("Announce to http://tracker.test/announce failed: The server did not answer like a tracker: " + expected, error.Message);
            Assert.NotNull(error.Exchange);
            Assert.True(error.Exchange.WasAnswered);
            Assert.Equal("started", error.Exchange.Kind);
            Assert.Equal("The server did not answer like a tracker: " + expected, error.Exchange.Result);
            Assert.Equal(head, error.Exchange.ResponseHeaders);
        }

        [Fact]
        public async Task ATrackersFailureReasonCountsWhateverTheStatus()
        {
            var client = ClientOver(new ScriptedTransport(Encoding.ASCII.GetBytes("HTTP/1.1 403 Forbidden\r\n\r\nd14:failure reason6:bannede")));

            var outcome = await client.AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.Started, ProxySettings.None, false, Ct);

            Assert.Equal("banned", outcome.Response.FailureReason);
        }

        /// <summary>A tracker may have nothing to say to a torrent that leaves, but an error is still one, and so is a web page.</summary>
        [Theory]
        [InlineData("HTTP/1.1 200 OK\r\n\r\n", true)]
        [InlineData("HTTP/1.1 200 OK\r\n\r\n\r\n", true)]
        [InlineData("HTTP/1.1 500 Oops\r\n\r\n", false)]
        [InlineData("HTTP/1.1 200 OK\r\n\r\n<html>Please sign in</html>", false)]
        public async Task AStoppedAnnounceNeedsNoContentInTheAnswer(string answer, bool isAccepted)
        {
            var announce = ClientOver(new ScriptedTransport(Encoding.ASCII.GetBytes(answer)))
                .AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.Stopped, ProxySettings.None, false, Ct);

            if (!isAccepted)
            {
                await Assert.ThrowsAsync<TrackerException>(() => announce);
                return;
            }

            var outcome = await announce;
            Assert.False(outcome.Response.HasFailure);
            Assert.Equal("OK", outcome.Exchange.Result);
        }

        [Fact]
        public async Task AnExchangeDoesNotKeepHeadersWithoutLimit()
        {
            var answer = Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nX: " + new string('x', 50_000) + "\r\n\r\nd8:intervali60ee");

            var outcome = await ClientOver(new ScriptedTransport(answer)).AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.None, ProxySettings.None, false, Ct);

            Assert.Equal(60, outcome.Response.Interval);
            Assert.Equal(8 * 1024, outcome.Exchange.ResponseHeaders?.Length);
        }

        [Fact]
        public async Task AFailedConnectionIsAnExchangeWithoutAnAnswer()
        {
            var client = ClientOver(new ThrowingTransport(new IOException("gone")));

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.None, ProxySettings.None, false, Ct));

            Assert.NotNull(error.Exchange);
            Assert.False(error.Exchange.WasAnswered);
            Assert.Equal("announce", error.Exchange.Kind);
            Assert.EndsWith("gone", error.Exchange.Result, StringComparison.Ordinal);
            Assert.StartsWith("http://tracker.test/announce?info_hash=", error.Exchange.RequestUrl, StringComparison.Ordinal);
        }

        /// <summary>Many trackers have no scrape page. That is no error for the torrent, but not "OK" either.</summary>
        [Fact]
        public async Task AScrapePageThatDoesNotExistIsShownInTheTrackerTabOnly()
        {
            var client = ClientOver(new ScriptedTransport("HTTP/1.1 404 Not Found\r\n\r\n<html></html>"u8.ToArray()));

            var outcome = await client.ScrapeAsync(Profile, "http://tracker.test/announce", "%01", InfoHash, ProxySettings.None, false, Ct);

            Assert.Null(outcome.Response);
            Assert.Equal("The server did not answer like a tracker: HTTP/1.1 404 Not Found", outcome.Exchange.Result);
        }

        [Fact]
        public async Task ReportsAnUnsupportedTrackerUrlWithoutConnecting()
        {
            var transport = new ThrowingTransport(new InvalidOperationException("must not connect"));
            var client = ClientOver(transport);

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.AnnounceAsync(Profile, "udp://tracker.test:1337/announce", Values(), TrackerEvent.Started, ProxySettings.None, false, Ct));

            Assert.Contains("udp://", error.Message, StringComparison.Ordinal);
            Assert.Equal(0, transport.Connections);
        }

        [Fact]
        public async Task LetsTheCallersOwnCancellationThrough()
        {
            using var cts = new CancellationTokenSource();
            var client = ClientOver(new HangingTransport());

            var pending = client.AnnounceAsync(Profile, "http://tracker.test/announce", Values(), TrackerEvent.None, ProxySettings.None, false, cts.Token);
            await cts.CancelAsync();

            await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await pending);
        }

        [Fact]
        public void IgnoringCertificateErrorsKeepsTheInjectedTransport()
        {
            var transport = new ThrowingTransport(new InvalidOperationException("x"));
            var http = new TrackerHttpClient(transport);

            var relaxed = http.WithIgnoredCertificateErrors();

            Assert.NotSame(http, relaxed);
            Assert.Same(relaxed, relaxed.WithIgnoredCertificateErrors());
        }

        private static AnnounceValues Values() => new()
        {
            InfoHashEncoded = InfoHashEncoder.Encode(InfoHash, upperCase: false),
            PeerId = "-UT3320-abcdefghijkl",
            Port = "50000",
            Uploaded = 0,
            Downloaded = 0,
            Left = 1000,
            Key = "KEY12345",
            NumWant = "200",
            LocalIp = "1.2.3.4",
        };

        private static TrackerClient ClientOver(ITrackerTransport transport) =>
            new(new TrackerHttpClient(transport, new TrackerHttpClientOptions { ConnectAttempts = 1 }));

        private sealed class ThrowingTransport(Exception error) : ITrackerTransport
        {
            public int Connections { get; private set; }

            public Task<Stream> ConnectAsync(string host, int port, bool useTls, bool ignoreCertificateErrors, ProxySettings proxy, CancellationToken cancellationToken)
            {
                this.Connections++;
                return Task.FromException<Stream>(error);
            }
        }

        private sealed class HangingTransport : ITrackerTransport
        {
            public async Task<Stream> ConnectAsync(string host, int port, bool useTls, bool ignoreCertificateErrors, ProxySettings proxy, CancellationToken cancellationToken)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
                throw new InvalidOperationException("unreachable");
            }
        }
    }
}
