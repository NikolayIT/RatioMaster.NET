namespace RatioMaster.Core.Tests.Tracker
{
    using System.Net.Sockets;
    using System.Text;

    using RatioMaster.Core.Bencode;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tracker;

    public class TrackerHttpClientTests
    {
        private static readonly ClientProfile Profile = ClientProfileCatalog.Load().GetByName("uTorrent 3.6.0");

        private static CancellationToken Timeout => new CancellationTokenSource(TimeSpan.FromMinutes(1)).Token;

        [Fact]
        public async Task SendsRequestAndParsesResponse()
        {
            await using var tracker = FakeTracker.Start(FakeTracker.BencodeResponse(AnnounceBody()));
            var client = new TrackerHttpClient();

            var response = await client.GetAsync($"{tracker.BaseUrl}/announce?info_hash=%aa", Profile, ProxySettings.None, Timeout);
            var announce = AnnounceResponse.Parse(response.Dictionary!);

            Assert.Equal(1800, announce.Interval);
            Assert.Equal(5, announce.Complete);
            Assert.Single(tracker.Requests);
            Assert.StartsWith("GET /announce?info_hash=%aa HTTP/1.1", tracker.Requests.First(), StringComparison.Ordinal);
            Assert.Contains("User-Agent: uTorrent/360", tracker.Requests.First(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task SendsTheQueryWithTheEscapesItWasBuiltWith()
        {
            // The announce URL is percent-encoded by the client profile; the request line has to carry it unchanged.
            await using var tracker = FakeTracker.Start(
                FakeTracker.Redirect("/final?info_hash=%7E%2d"),
                FakeTracker.BencodeResponse(AnnounceBody()));
            var client = new TrackerHttpClient();

            await client.GetAsync($"{tracker.BaseUrl}/announce?info_hash=%2D%2E%5F%7E%2A", Profile, ProxySettings.None, Timeout);

            Assert.StartsWith("GET /announce?info_hash=%2D%2E%5F%7E%2A HTTP/1.1\r\n", tracker.Requests.First(), StringComparison.Ordinal);
            Assert.StartsWith("GET /final?info_hash=%7E%2d HTTP/1.1\r\n", tracker.Requests.Last(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task SendsTheTrackersPortInTheHostHeader()
        {
            // The fake tracker listens on a random port, never 80, so a real client writes it into Host.
            await using var tracker = FakeTracker.Start(FakeTracker.BencodeResponse(AnnounceBody()));
            var client = new TrackerHttpClient();
            var authority = new Uri(tracker.BaseUrl).Authority;

            await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout);

            Assert.Contains($"\r\nHost: {authority}\r\n", tracker.Requests.First(), StringComparison.Ordinal);
            Assert.Contains(":", authority, StringComparison.Ordinal);
        }

        [Fact]
        public async Task LeavesThePortOutOfHostForBitComet()
        {
            await using var tracker = FakeTracker.Start(FakeTracker.BencodeResponse(AnnounceBody()));
            var bitComet = ClientProfileCatalog.Load().GetByName("BitComet 2.22");

            await new TrackerHttpClient().GetAsync($"{tracker.BaseUrl}/announce", bitComet, ProxySettings.None, Timeout);

            Assert.Contains("\r\nHost: 127.0.0.1\r\n", tracker.Requests.First(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task FollowsRedirects()
        {
            // A relative Location resolves against the request URI, so both hits land on this tracker.
            await using var tracker = FakeTracker.Start(
                FakeTracker.Redirect("/final"),
                FakeTracker.BencodeResponse(AnnounceBody()));
            var client = new TrackerHttpClient();

            var response = await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout);

            Assert.NotNull(response.Dictionary);
            Assert.Equal(1800, AnnounceResponse.Parse(response.Dictionary!).Interval);
            Assert.Equal(2, tracker.Requests.Count);
            Assert.StartsWith("GET /final HTTP/1.1", tracker.Requests.Last(), StringComparison.Ordinal);
        }

        [Fact]
        public async Task ReturnsAsSoonAsTheMessageIsCompleteOnAKeepAliveConnection()
        {
            // Cloudflare-style front ends never close the connection after an HTTP/1.1 request; the uTorrent
            // profile does not send Connection: close, so the reader must stop at the declared length.
            await using var tracker = FakeTracker.StartKeepAlive(FakeTracker.KeepAliveResponse(AnnounceBody()));
            var client = new TrackerHttpClient(options: new TrackerHttpClientOptions { Timeout = TimeSpan.FromHours(1) });

            var response = await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout);

            Assert.Equal(1800, AnnounceResponse.Parse(response.Dictionary!).Interval);
        }

        [Fact]
        public async Task ReadsAChunkedBodyOnAKeepAliveConnection()
        {
            await using var tracker = FakeTracker.StartKeepAlive(FakeTracker.ChunkedKeepAliveResponse(AnnounceBody()));
            var client = new TrackerHttpClient(options: new TrackerHttpClientOptions { Timeout = TimeSpan.FromHours(1) });

            var response = await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout);

            Assert.Equal(5, AnnounceResponse.Parse(response.Dictionary!).Complete);
        }

        [Fact]
        public async Task ReportsATimeoutAsATrackerError()
        {
            // The headers promise more body than ever arrives and the server keeps the socket open.
            var truncated = FakeTracker.KeepAliveResponse(AnnounceBody(), "Content-Length: 4096\r\n");
            await using var tracker = FakeTracker.StartKeepAlive(truncated);
            var client = new TrackerHttpClient(options: new TrackerHttpClientOptions { Timeout = TimeSpan.FromSeconds(1) });

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout));

            Assert.Contains("did not respond", error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ThrowsOnEmptyResponse()
        {
            await using var tracker = FakeTracker.Start(Array.Empty<byte>());
            var client = new TrackerHttpClient();

            await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout));
        }

        [Fact]
        public async Task ThrowsAfterExhaustingConnectAttempts()
        {
            // Nothing is listening on this port.
            var deadPort = TestPorts.Next();
            var client = new TrackerHttpClient(options: new TrackerHttpClientOptions { ConnectAttempts = 2 });

            await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.GetAsync($"http://127.0.0.1:{deadPort}/announce", Profile, ProxySettings.None, Timeout));
        }

        [Fact]
        public async Task SaysWhyItCouldNotConnect()
        {
            var transport = new ScriptedTransport { ConnectError = new SocketException((int)SocketError.HostNotFound) };
            var client = new TrackerHttpClient(transport);

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout));

            Assert.Equal(5, transport.Connections.Count);
            Assert.StartsWith("Could not connect to tracker.test:80 after 5 attempts: ", error.Message, StringComparison.Ordinal);
            Assert.EndsWith(transport.ConnectError.Message, error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task NamesTheProxyWhenThatIsWhatItCouldNotConnectTo()
        {
            var transport = new ScriptedTransport { ConnectError = new SocketException((int)SocketError.ConnectionRefused) };
            var proxy = new ProxySettings { Type = ProxyType.Socks5, Host = "proxy.test", Port = 1080 };

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await new TrackerHttpClient(transport).GetAsync("http://tracker.test/announce", Profile, proxy, Timeout));

            Assert.Contains("proxy.test:1080", error.Message, StringComparison.Ordinal);
        }

        /// <summary>
        /// Windows gives up on a computer that is not there after 21 seconds, so the 60 seconds of a request end in the third
        /// attempt. "The tracker did not respond" was all that was said then, also when it was the proxy.
        /// </summary>
        [Fact]
        public async Task SaysWhyItCouldNotConnectAlsoWhenTheTimeIsUp()
        {
            var transport = new ScriptedTransport { ConnectError = new SocketException((int)SocketError.TimedOut), ConnectAttemptsThatFail = 2 };
            var proxy = new ProxySettings { Type = ProxyType.Socks5, Host = "proxy.test", Port = 1080 };
            var client = new TrackerHttpClient(transport, new TrackerHttpClientOptions { Timeout = TimeSpan.FromMilliseconds(300) });

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.GetAsync("http://tracker.test/announce", Profile, proxy, Timeout));

            Assert.Equal(3, transport.Connections.Count);
            Assert.StartsWith("Could not connect to proxy.test:1080 after 2 attempts: ", error.Message, StringComparison.Ordinal);

            // The caller's own cancellation is still that.
            using var cts = new CancellationTokenSource();
            var pending = new TrackerHttpClient(transport).GetAsync("http://tracker.test/announce", Profile, proxy, cts.Token);
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        }

        /// <summary>The proxy answered, so the same question a moment later gets the same answer.</summary>
        [Fact]
        public async Task DoesNotAskAProxyThatRefusedAgain()
        {
            var transport = new ScriptedTransport { ConnectError = new ProxyException("no") };
            var proxy = new ProxySettings { Type = ProxyType.Socks5, Host = "proxy.test", Port = 1080 };

            await Assert.ThrowsAsync<ProxyException>(async () =>
                await new TrackerHttpClient(transport).GetAsync("http://tracker.test/announce", Profile, proxy, Timeout));

            Assert.Single(transport.Connections);
        }

        [Fact]
        public async Task SendsInternationalNamesInTheirAsciiForm()
        {
            var transport = new ScriptedTransport(FakeTracker.BencodeResponse(AnnounceBody()));

            await new TrackerHttpClient(transport).GetAsync("http://b\u00FCcher.example:6969/announce", Profile, ProxySettings.None, Timeout);

            Assert.Equal(("xn--bcher-kva.example", 6969, false), Assert.Single(transport.Connections));
            Assert.Contains("\r\nHost: xn--bcher-kva.example:6969\r\n", Assert.Single(transport.Requests), StringComparison.Ordinal);
        }

        [Fact]
        public async Task SendsIPv6AddressesInBracketsInTheHostHeaderOnly()
        {
            var transport = new ScriptedTransport(FakeTracker.BencodeResponse(AnnounceBody()));

            await new TrackerHttpClient(transport).GetAsync("http://[2001:db8::1]:6969/announce", Profile, ProxySettings.None, Timeout);

            Assert.Equal(("2001:db8::1", 6969, false), Assert.Single(transport.Connections));
            Assert.Contains("\r\nHost: [2001:db8::1]:6969\r\n", Assert.Single(transport.Requests), StringComparison.Ordinal);
        }

        /// <summary>A server that ends its answer with the connection may do so with a reset, which is no reason to drop the answer.</summary>
        [Fact]
        public async Task KeepsAnAnswerThatEndsWithAReset()
        {
            byte[] answer = [.. "HTTP/1.0 200 OK\r\n\r\n"u8, .. AnnounceBody()];
            var page = "HTTP/1.0 502 Bad Gateway\r\n\r\n<html>"u8.ToArray();
            var signIn = "HTTP/1.0 200 OK\r\n\r\n\r\n<html>"u8.ToArray();
            var transport = new ScriptedTransport(answer, page, signIn, answer[..^3], "HTTP/1.0 200 OK\r\n\r\n"u8.ToArray()) { ErrorAfterAnswer = new IOException("reset") };
            var client = new TrackerHttpClient(transport);

            var response = await client.GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout);
            Assert.NotNull(response.Dictionary);

            response = await client.GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout);
            Assert.Equal(502, response.StatusCode);

            response = await client.GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout);
            Assert.Equal(200, response.StatusCode);

            // Of these two something is missing.
            for (var i = 0; i < 2; i++)
            {
                var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                    await client.GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout));
                Assert.Equal("reset", error.Message);
            }
        }

        [Fact]
        public async Task StopsReadingWhatIsTooLongForAnAnswer()
        {
            var page = Encoding.ASCII.GetBytes("HTTP/1.0 200 OK\r\n\r\n" + new string('x', 20_000_000));
            var transport = new ScriptedTransport(page);

            var response = await new TrackerHttpClient(transport).GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout);

            Assert.InRange(response.Body.Length, 1, TrackerResponse.MaxLength + 100_000);
        }

        /// <summary>All of it passed for headers, which are kept for the Tracker tab.</summary>
        [Theory]
        [InlineData("")]
        [InlineData("HTTP/1.1 103 Early Hints\r\n\r\n")]
        public async Task StopsReadingWhatHasNoEndOfItsHeaders(string interim)
        {
            var transport = new ScriptedTransport(Encoding.ASCII.GetBytes(interim + "HTTP/1.0 200 OK\r\nX: " + new string('x', 20_000_000)));

            var response = await new TrackerHttpClient(transport).GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout);

            Assert.InRange(response.RawHeaders.Length, 64 * 1024, 100_000);
            Assert.Empty(response.Body);
        }

        /// <summary>Every redirect used to start the 60 seconds anew.</summary>
        [Fact]
        public async Task TheTimeoutCoversAllTheRedirects()
        {
            var redirect = FakeTracker.Redirect("/next");
            var transport = new ScriptedTransport(redirect, redirect, redirect, redirect, FakeTracker.BencodeResponse(AnnounceBody()))
            {
                Delay = TimeSpan.FromMilliseconds(400),
            };
            var client = new TrackerHttpClient(transport, new TrackerHttpClientOptions { Timeout = TimeSpan.FromSeconds(1) });

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.GetAsync("http://tracker.test/announce", Profile, ProxySettings.None, Timeout));

            Assert.Contains("did not respond", error.Message, StringComparison.Ordinal);
            Assert.InRange(transport.Connections.Count, 1, 4);
        }

        [Theory]
        [InlineData("udp://tracker.test:1337/announce", "udp://")]
        [InlineData("tracker.test/announce", "not a valid tracker URL")]
        [InlineData("http://exa mple/announce", "not a valid tracker URL")]
        public async Task RejectsUrlsItCannotAnnounceToAsATrackerError(string url, string expectedText)
        {
            // These used to escape as UriFormatException, or as a pointless TCP connect to a UDP tracker.
            var client = new TrackerHttpClient(options: new TrackerHttpClientOptions { ConnectAttempts = 1 });

            var error = await Assert.ThrowsAsync<TrackerException>(async () =>
                await client.GetAsync(url, Profile, ProxySettings.None, Timeout));

            Assert.Contains(expectedText, error.Message, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ReturnsARedirectItCannotFollowInsteadOfThrowing()
        {
            await using var tracker = FakeTracker.Start(
                FakeTracker.Redirect("http://[not-a-host/announce"),
                FakeTracker.BencodeResponse(AnnounceBody()));
            var client = new TrackerHttpClient();

            var response = await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout);

            Assert.Equal(302, response.StatusCode);
            Assert.Single(tracker.Requests);
        }

        [Fact]
        public async Task DoesNotFollowARedirectToANonHttpScheme()
        {
            await using var tracker = FakeTracker.Start(
                FakeTracker.Redirect("udp://tracker.test:1337/announce"),
                FakeTracker.BencodeResponse(AnnounceBody()));
            var client = new TrackerHttpClient();

            var response = await client.GetAsync($"{tracker.BaseUrl}/announce", Profile, ProxySettings.None, Timeout);

            Assert.Equal(302, response.StatusCode);
            Assert.Single(tracker.Requests);
        }

        private static byte[] AnnounceBody() =>
            new BencodeDictionary().Set("interval", 1800).Set("complete", 5).Set("incomplete", 2).ToBytes();
    }
}
