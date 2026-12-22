namespace RatioMaster.Core.Tests.Networking
{
    using System.Net;
    using System.Net.Sockets;
    using System.Text;

    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Tests.Fakes;

    public class PeerListenerTests
    {
        private const string PeerId = "-RM1000-abcdefghijkl";
        private const string OtherPeerId = "-UT360S-zyxwvutsrqpo";

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task RepliesToAMatchingHandshake()
        {
            var infoHash = MakeInfoHash(1);
            var port = TestPorts.Next();
            await using var registration = new PeerListenerPool().Join(port, infoHash, PeerId);
            Assert.NotNull(registration);

            var response = await HandshakeAsync(port, infoHash);

            Assert.Equal(19, response[0]);
            Assert.Equal("BitTorrent protocol", Encoding.ASCII.GetString(response, 1, 19));
            Assert.Equal(new byte[8], response[20..28]);
            Assert.Equal(infoHash, response[28..48]);
            Assert.Equal(PeerId, Encoding.ASCII.GetString(response, 48, 20));
        }

        /// <summary>
        /// A real client answers for all of its torrents on its one port (issue #56). Each torrent used to open a
        /// listener of its own, so a torrent on a port another one already had could not answer at all.
        /// </summary>
        [Fact]
        public async Task EveryTorrentOnAPortIsAnsweredWithItsOwnPeerId()
        {
            var pool = new PeerListenerPool();
            var port = TestPorts.Next();
            var first = MakeInfoHash(10);
            var second = MakeInfoHash(50);
            await using var a = pool.Join(port, first, PeerId);
            await using var b = pool.Join(port, second, OtherPeerId);
            Assert.NotNull(a);
            Assert.NotNull(b);

            var toFirst = await HandshakeAsync(port, first);
            var toSecond = await HandshakeAsync(port, second);

            Assert.Equal(first, toFirst[28..48]);
            Assert.Equal(PeerId, Encoding.ASCII.GetString(toFirst, 48, 20));
            Assert.Equal(second, toSecond[28..48]);
            Assert.Equal(OtherPeerId, Encoding.ASCII.GetString(toSecond, 48, 20));
        }

        /// <summary>
        /// A uTorrent peer id holds bytes that are escaped in the announce, as "-UT360S-%96%b8..."; the handshake has to
        /// carry the 20 bytes the tracker decoded, not the first 20 characters of the escaped text.
        /// </summary>
        [Fact]
        public async Task AnswersWithThePeerIdBytesRatherThanTheirEscapedForm()
        {
            var infoHash = MakeInfoHash(70);
            var port = TestPorts.Next();
            await using var registration = new PeerListenerPool().Join(port, infoHash, "-UT360S-%96%b8R%7fn%f6%94q!%c9m%3f");
            Assert.NotNull(registration);

            var response = await HandshakeAsync(port, infoHash);

            byte[] expected = [.. "-UT360S-"u8, 0x96, 0xb8, (byte)'R', 0x7f, (byte)'n', 0xf6, 0x94, (byte)'q', (byte)'!', 0xc9, (byte)'m', (byte)'?'];
            Assert.Equal(expected, response[48..68]);
        }

        [Fact]
        public async Task IgnoresAHandshakeForAnotherTorrent()
        {
            var port = TestPorts.Next();
            await using var registration = new PeerListenerPool().Join(port, MakeInfoHash(2), PeerId);
            Assert.NotNull(registration);

            await AssertNoReplyAsync(port, MakeInfoHash(200));
        }

        /// <summary>
        /// A tracker that checks whether the port is open sends the handshake only up to the info hash and expects the
        /// answer then, as the protocol asks. The listener waited 5 seconds for the peer id, longer than such a check does.
        /// </summary>
        [Fact]
        public async Task AnswersAsSoonAsItKnowsTheTorrent()
        {
            var infoHash = MakeInfoHash(90);
            var port = TestPorts.Next();
            await using var registration = new PeerListenerPool().Join(port, infoHash, PeerId);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, Ct);
            await using var stream = client.GetStream();
            using var soon = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            soon.CancelAfter(TimeSpan.FromSeconds(3));

            await stream.WriteAsync(BuildHandshake(infoHash, string.Empty), Ct);
            var response = new byte[68];
            await stream.ReadExactlyAsync(response, soon.Token);

            Assert.Equal(PeerId, Encoding.ASCII.GetString(response, 48, 20));
        }

        [Fact]
        public async Task HangsUpAtOnceOnPeersBeyondTheMostItListensTo()
        {
            var infoHash = MakeInfoHash(92);
            var port = TestPorts.Next();
            await using var listener = new PeerListener(port) { MaxPeers = 2, PeerTimeout = TimeSpan.FromMinutes(1) };
            Assert.Null(listener.Start());
            listener.Add(new PeerListenerRegistration(new PeerListenerPool(), listener, infoHash, PeerId, log: null));
            using var first = new TcpClient();
            using var second = new TcpClient();
            await first.ConnectAsync(IPAddress.Loopback, port, Ct);
            await second.ConnectAsync(IPAddress.Loopback, port, Ct);

            await AssertNoReplyAsync(port, infoHash);

            // The next one is listened to as soon as one of them has gone.
            first.Close();
            byte[]? answer = null;
            for (var attempt = 0; answer is null; attempt++)
            {
                Assert.True(attempt < 1000, "The listener did not take another peer.");
                await Task.Delay(10, Ct);
                try
                {
                    answer = await HandshakeAsync(port, infoHash);
                }
                catch (IOException)
                {
                    // Not yet.
                }
            }

            Assert.Equal(infoHash, answer[28..48]);
        }

        /// <summary>
        /// What a peer sends after its info hash is left unread. Closing the connection with it there resets it, and the
        /// reset can reach the peer before it has read the answer.
        /// </summary>
        [Fact]
        public async Task HangsUpWithoutAResetWhenThePeerSendsMore()
        {
            var infoHash = MakeInfoHash(91);
            var port = TestPorts.Next();
            await using var registration = new PeerListenerPool().Join(port, infoHash, PeerId);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, Ct);
            await using var stream = client.GetStream();

            await stream.WriteAsync(BuildHandshake(infoHash, "-OTHERPEER-123456789"), Ct);
            await stream.WriteAsync(new byte[100_000], Ct); // a bitfield, for example
            await Task.Delay(200, Ct); // a peer that takes its time to read
            var response = new byte[200];
            var read = 0;
            while (await stream.ReadAsync(response.AsMemory(read), Ct) is > 0 and var more)
            {
                read += more;
            }

            Assert.Equal(68, read);
            Assert.Equal(infoHash, response[28..48]);
        }

        [Fact]
        public async Task DoesNotTakeOtherProtocolsForAHandshake()
        {
            var infoHash = MakeInfoHash(92);
            var port = TestPorts.Next();
            await using var registration = new PeerListenerPool().Join(port, infoHash, PeerId);
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, Ct);
            await using var stream = client.GetStream();

            // All of it is in there, but not where a handshake has it.
            await stream.WriteAsync((byte[])[.. "GET /?BitTorrent protocol"u8, .. infoHash, .. new byte[40]], Ct);

            var read = 0;
            try
            {
                read = await stream.ReadAsync(new byte[68], Ct);
            }
            catch (IOException)
            {
                // Reset instead of closed: not answered either.
            }

            Assert.Equal(0, read);
        }

        [Fact]
        public async Task ListensOnIPv6AsWell()
        {
            Assert.SkipUnless(Socket.OSSupportsIPv6, "No IPv6 here.");
            var infoHash = MakeInfoHash(93);
            var port = TestPorts.Next();
            await using var registration = new PeerListenerPool().Join(port, infoHash, PeerId);

            using var client = new TcpClient(AddressFamily.InterNetworkV6);
            await client.ConnectAsync(IPAddress.IPv6Loopback, port, Ct);
            await using var stream = client.GetStream();
            await stream.WriteAsync(BuildHandshake(infoHash, "-OTHERPEER-1234567890"), Ct);
            var response = new byte[68];
            await stream.ReadExactlyAsync(response, Ct);

            Assert.Equal(infoHash, response[28..48]);
        }

        [Fact]
        public async Task ThePortStaysOpenUntilTheLastTorrentOnItLeaves()
        {
            var pool = new PeerListenerPool();
            var port = TestPorts.Next();
            var first = MakeInfoHash(20);
            var second = MakeInfoHash(60);
            var a = pool.Join(port, first, PeerId)!;
            var b = pool.Join(port, second, OtherPeerId)!;

            await a.DisposeAsync();
            Assert.Equal(second, (await HandshakeAsync(port, second))[28..48]);
            await AssertNoReplyAsync(port, first); // the torrent that left is not answered any more

            await b.DisposeAsync();
            using var client = new TcpClient();
            await Assert.ThrowsAsync<SocketException>(async () => await client.ConnectAsync(IPAddress.Loopback, port, Ct));
        }

        [Fact]
        public async Task APortIsOpenedAgainAfterTheLastTorrentLeftIt()
        {
            var pool = new PeerListenerPool();
            var port = TestPorts.Next();
            var infoHash = MakeInfoHash(30);
            await pool.Join(port, infoHash, PeerId)!.DisposeAsync();

            await using var again = pool.Join(port, infoHash, OtherPeerId);

            Assert.NotNull(again);
            Assert.Equal(OtherPeerId, Encoding.ASCII.GetString(await HandshakeAsync(port, infoHash), 48, 20));
        }

        /// <summary>
        /// Windows takes a few milliseconds to free a port about once in 30,000 times: the torrent that started just then ran
        /// without a listener.
        /// </summary>
        [Fact]
        public async Task APortThatIsFreedALittleLaterIsWaitedFor()
        {
            var pool = new PeerListenerPool();
            var port = TestPorts.Next();
            await pool.Join(port, MakeInfoHash(30), PeerId)!.DisposeAsync();
            using var blocker = new TcpListener(IPAddress.Any, port);
            blocker.Start();
            var freed = Task.Run(FreeItSoonAsync, Ct);

            await using var again = pool.Join(port, MakeInfoHash(30), PeerId);

            Assert.NotNull(again);
            await freed;

            async Task FreeItSoonAsync()
            {
                await Task.Delay(30, Ct);
                blocker.Stop();
            }
        }

        [Fact]
        public void JoinReturnsNullAndSaysWhyWhenThePortIsInUse()
        {
            var port = TestPorts.Next();
            using var blocker = new TcpListener(IPAddress.Any, port);
            blocker.Start();
            try
            {
                var messages = new List<string>();
                Assert.Null(new PeerListenerPool().Join(port, MakeInfoHash(3), PeerId, messages.Add));
                Assert.Contains(messages, m => m.Contains("could not start", StringComparison.Ordinal));
            }
            finally
            {
                blocker.Stop();
            }
        }

        [Fact]
        public async Task LogsWhenATorrentStartsAndStopsListening()
        {
            var messages = new List<string>();
            var registration = new PeerListenerPool().Join(TestPorts.Next(), MakeInfoHash(4), PeerId, messages.Add)!;

            await registration.DisposeAsync();
            await registration.DisposeAsync(); // leaving twice is harmless

            Assert.Single(messages, m => m.Contains("Started TCP listener", StringComparison.Ordinal));
            Assert.Single(messages, m => m.Contains("TCP listener closed", StringComparison.Ordinal));
        }

        private static async Task<byte[]> HandshakeAsync(int port, byte[] infoHash)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, Ct);
            await using var stream = client.GetStream();
            await stream.WriteAsync(BuildHandshake(infoHash, "-OTHERPEER-1234567890"), Ct);

            var response = new byte[68];
            await stream.ReadExactlyAsync(response, Ct);
            return response;
        }

        private static async Task AssertNoReplyAsync(int port, byte[] infoHash)
        {
            using var client = new TcpClient();
            await client.ConnectAsync(IPAddress.Loopback, port, Ct);
            await using var stream = client.GetStream();
            await stream.WriteAsync(BuildHandshake(infoHash, "-OTHERPEER-1234567890"), Ct);

            // The listener must not reply. The connection is closed instead, which surfaces either as a
            // zero-byte read or, on Windows, as a connection reset. Both mean no handshake was returned.
            var response = new byte[68];
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(Ct);
            cts.CancelAfter(TimeSpan.FromMinutes(1));
            try
            {
                var read = await stream.ReadAsync(response, cts.Token);
                Assert.Equal(0, read);
            }
            catch (IOException)
            {
                // Connection reset by the listener closing without replying: acceptable.
            }
        }

        private static byte[] MakeInfoHash(byte seed)
        {
            var hash = new byte[20];
            for (var i = 0; i < hash.Length; i++)
            {
                hash[i] = (byte)(seed + i);
            }

            return hash;
        }

        private static byte[] BuildHandshake(byte[] infoHash, string peerId)
        {
            const string protocol = "BitTorrent protocol";
            var handshake = new List<byte> { (byte)protocol.Length };
            handshake.AddRange(Encoding.ASCII.GetBytes(protocol));
            handshake.AddRange(new byte[8]);
            handshake.AddRange(infoHash);
            handshake.AddRange(Encoding.ASCII.GetBytes(peerId));
            return handshake.ToArray();
        }
    }
}
