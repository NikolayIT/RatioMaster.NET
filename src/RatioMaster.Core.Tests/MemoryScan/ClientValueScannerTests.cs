namespace RatioMaster.Core.Tests.MemoryScan
{
    using System.Text;

    using RatioMaster.Core.Clients;
    using RatioMaster.Core.MemoryScan;
    using RatioMaster.Core.Tests.Fakes;

    public class ClientValueScannerTests
    {
        private static readonly ClientProfileCatalog Catalog = ClientProfileCatalog.Load();

        private static ClientIdentity Fallback => new()
        {
            PeerId = "-FALLBACK-",
            Key = "FALLBACK",
            Port = "1",
            NumWant = "200",
        };

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public void CopiesTheValuesOutOfTheRunningClient()
        {
            var memory = MemoryWith(
                "GET /announce?info_hash=%aa&peer_id=-UT360S-abc123&port=54321&uploaded=0&downloaded=0&key=DEADBEEF&numwant=175&compact=1 HTTP/1.1");
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(memory));

            var identity = scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.NotNull(identity);
            Assert.Equal("-UT360S-abc123", identity!.PeerId);
            Assert.Equal("DEADBEEF", identity.Key);
            Assert.Equal("54321", identity.Port);
            Assert.Equal("175", identity.NumWant);
            Assert.Equal(ClientIdentitySource.CopiedFromProcess, identity.Source);
        }

        [Fact]
        public void FallsBackForFieldsThatAreNotPresent()
        {
            var memory = MemoryWith("&peer_id=-UT360S-onlypeer&compact=1 x", padding: 0);
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(memory));

            var identity = scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.NotNull(identity);
            Assert.Equal("-UT360S-onlypeer", identity!.PeerId);
            Assert.Equal("FALLBACK", identity.Key);
            Assert.Equal("1", identity.Port);
            Assert.Equal("200", identity.NumWant);
            Assert.Equal(ClientIdentitySource.Generated, identity.Source); // so that its key is renewed like a made-up one
        }

        /// <summary>
        /// The memory is read in blocks of 64 KB. An announce across two of them gave the peer id and the port of the
        /// client together with a key and a peer count of our own making.
        /// </summary>
        [Theory]
        [InlineData(20)]
        [InlineData(60)]
        [InlineData(100)]
        [InlineData(150)]
        public void ReadsAnAnnounceThatLiesAcrossTwoBlocks(int bytesInTheFirstBlock)
        {
            const string announce = "GET /announce?info_hash=%aa&peer_id=-UT360S-abc123&port=54321&uploaded=0&downloaded=0&left=0&corrupt=0&key=DEADBEEF&event=started&numwant=175&compact=1&no_peer_id=1 HTTP/1.1";
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(MemoryWith(announce, padding: (64 * 1024) - bytesInTheFirstBlock)));

            var identity = scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.NotNull(identity);
            Assert.Equal("-UT360S-abc123", identity.PeerId);
            Assert.Equal("54321", identity.Port);
            Assert.Equal("DEADBEEF", identity.Key);
            Assert.Equal("175", identity.NumWant);
        }

        [Fact]
        public void TakesEveryValueFromTheSameAnnounce()
        {
            var memory = MemoryWith(
                "GET /announce?passkey=1&key=11111111&port=1111&numwant=11&peer_id=-XX0000-other HTTP/1.1\0GET /announce?info_hash=%aa&peer_id=-UT360S-abc123&port=54321&key=DEADBEEF&compact=1 HTTP/1.1\0&numwant=22&");
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(memory));

            var identity = scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.NotNull(identity);
            Assert.Equal("-UT360S-abc123", identity.PeerId);
            Assert.Equal("54321", identity.Port);
            Assert.Equal("DEADBEEF", identity.Key);
            Assert.Equal("200", identity.NumWant); // its announce has none, and the one next to it belongs to another
        }

        /// <summary>The key of the tracker's address was taken for the client's, and then sent to other trackers.</summary>
        [Fact]
        public void DoesNotTakeAnythingFromTheAddressOfTheTracker()
        {
            var memory = MemoryWith("GET /announce?uid=7&key=PRIVATE1&port=1&numwant=3&info_hash=%aa&peer_id=-UT360S-abc123&port=54321&key=DEADBEEF&compact=1 HTTP/1.1");

            var identity = new ClientValueScanner(new FakeProcessMemoryScanner(memory)).TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.NotNull(identity);
            Assert.Equal("DEADBEEF", identity.Key);
            Assert.Equal("54321", identity.Port);
            Assert.Equal("200", identity.NumWant);
        }

        /// <summary>What a client is recognized by is up to the user in an own clients.json.</summary>
        [Theory]
        [InlineData("-UT360S-", 10)]
        [InlineData("&key=", 10)]
        [InlineData("&compact=1", 10)]
        [InlineData("info_hash=", 10)]
        [InlineData("-UT360S-", (64 * 1024) - 100)]
        [InlineData("&compact=1", (64 * 1024) - 100)]
        public void FindsAnAnnounceByAnyPartOfIt(string marker, int padding)
        {
            var client = Catalog.GetByName("uTorrent 3.6.0");
            client = client with { MemoryScan = client.MemoryScan! with { SearchString = marker } };
            var memory = MemoryWith(" -UT360S-\0GET /announce?uid=7&key=PRIVATE1&port=1&numwant=3&info_hash=%aa&peer_id=-UT360S-abc123&port=54321&key=DEADBEEF&numwant=175&compact=1 HTTP/1.1", padding);

            var identity = new ClientValueScanner(new FakeProcessMemoryScanner(memory)).TryScan(client, Fallback);

            Assert.NotNull(identity);
            Assert.Equal(("-UT360S-abc123", "DEADBEEF", "54321", "175"), (identity.PeerId, identity.Key, identity.Port, identity.NumWant));
        }

        /// <summary>Not every client has the peer ID in the second place: KTorrent begins with it.</summary>
        [Theory]
        [InlineData("info_hash=%aa&port=54321&key=DEADBEEF&numwant=175&peer_id=-XX1000-abc123")]
        [InlineData("info_hash=%aa&key=DEADBEEF&peer_id=-XX1000-abc123&port=54321&numwant=175&compact=1")]
        [InlineData("peer_id=-XX1000-abc123&port=54321&key=DEADBEEF&numwant=175&info_hash=%aa")]
        public void ReadsAnAnnounceInAnyOrder(string parameters)
        {
            var client = Catalog.GetByName("uTorrent 3.6.0");
            foreach (var marker in new[] { "peer_id=-XX1000-", "info_hash=", "&key=", "/announce?", "GET /announce?", "/announce", "GET /ann" })
            {
                foreach (var address in new[] { "GET /announce?", "GET /announce?uid=7&key=PRIVATE1&port=1&numwant=3&" })
                {
                    client = client with { MemoryScan = client.MemoryScan! with { SearchString = marker } };
                    var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(MemoryWith(address + parameters + " HTTP/1.1")));

                    var identity = scanner.TryScan(client, Fallback);

                    Assert.True(identity is not null, $"{marker} in {address}{parameters}");
                    Assert.Equal(("-XX1000-abc123", "DEADBEEF", "54321", "175"), (identity.PeerId, identity.Key, identity.Port, identity.NumWant));
                }
            }
        }

        /// <summary>Two addresses can lie side by side with nothing in between.</summary>
        [Theory]
        [InlineData("&peer_id=-UT360S-", "&port=54321&key=DEADBEEF&numwant=175&compact=1", "-UT360S-abc123")]
        [InlineData("-UT360S-", "&port=54321&key=DEADBEEF&numwant=175&compact=1", "-UT360S-abc123")]
        [InlineData("/announce", "&port=54321&key=DEADBEEF&numwant=175&compact=1", "-UT360S-abc123")]
        [InlineData("/announce", "&port=1&key=AAAAAAAA", "-UT360S-second")]
        public void ReadsTheFirstWholeAnnounceOfTwoSideBySide(string marker, string rest, string peerId)
        {
            var client = Catalog.GetByName("uTorrent 3.6.0");
            client = client with { MemoryScan = client.MemoryScan! with { SearchString = marker } };
            var memory = MemoryWith("GET /announce?info_hash=%aa&peer_id=-UT360S-abc123" + rest
                + "http://two.example/announce?info_hash=%bb&peer_id=-UT360S-second&port=54321&key=DEADBEEF&numwant=175 HTTP/1.1");

            var identity = new ClientValueScanner(new FakeProcessMemoryScanner(memory)).TryScan(client, Fallback);

            Assert.NotNull(identity);
            Assert.Equal((peerId, "DEADBEEF", "54321", "175"), (identity.PeerId, identity.Key, identity.Port, identity.NumWant));
        }

        /// <summary>A key in the address of a tracker is the user's private one, and must not go to other trackers.</summary>
        [Theory]
        [InlineData("GET /announce?uid=7&key=PRIVATE1&port=1 HTTP/1.1")]
        [InlineData("http://tracker.example/announce?uid=7&key=PRIVATE1&port=1&numwant=3")]
        [InlineData("GET /announce?uid=7&key=PRIVATE1&port=1&info_hash=%aa&port=54321 HTTP/1.1")]
        [InlineData("http://one.example/?uid=7&key=PRIVATE1http://two.example/announce?info_hash=%aa&port=54321&key=DEADBEEF")]
        public void TakesNothingFromAnAddressWithoutAPeerId(string address)
        {
            var client = Catalog.GetByName("uTorrent 3.6.0");
            client = client with { MemoryScan = client.MemoryScan! with { SearchString = "&key=" } };

            Assert.Null(new ClientValueScanner(new FakeProcessMemoryScanner(MemoryWith(address + "\0"))).TryScan(client, Fallback));
        }

        /// <summary>A block that is only partly mapped cannot be read in one go, which used to skip what is there.</summary>
        [Fact]
        public void ReadsABlockThatIsOnlyPartlyMapped()
        {
            var process = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc123&port=54321&key=DEADBEEF ", padding: 40_960)) { Unmapped = 32_768 };

            var identity = new ClientValueScanner(process).TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.Equal("-UT360S-abc123", identity?.PeerId);
        }

        /// <summary>Remains of older announces lie about in a client's memory, often long before the one it sent last.</summary>
        [Theory]
        [InlineData(1000, "&compact=1 ", "FALLBACK")]
        [InlineData((64 * 1024) - 20, "&compact=1 ", "FALLBACK")]
        [InlineData(3 * 64 * 1024, "&compact=1 ", "FALLBACK")]
        [InlineData(1000, "&port=11111&key=DE\0", "DE")]
        [InlineData(3 * 64 * 1024, "&port=11111&key=DE\0", "DE")]
        public void GoesOnLookingForAWholeAnnounceBehindAPartOfOne(int between, string rest, string key)
        {
            var part = MemoryWith("&peer_id=-UT360S-older" + rest, padding: 10);
            var whole = MemoryWith("&peer_id=-UT360S-abc123&port=54321&key=DEADBEEF ", padding: between);
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            var identity = new ClientValueScanner(new FakeProcessMemoryScanner([.. part, .. whole])).TryScan(profile, Fallback);
            Assert.Equal("-UT360S-abc123", identity?.PeerId);
            Assert.Equal("DEADBEEF", identity?.Key);

            // The part is still better than nothing.
            identity = new ClientValueScanner(new FakeProcessMemoryScanner([.. part, .. new byte[between]])).TryScan(profile, Fallback);
            Assert.Equal("-UT360S-older", identity?.PeerId);
            Assert.Equal(key, identity?.Key);
        }

        [Fact]
        public void DoesNotJoinWhatLiesOnBothSidesOfAGap()
        {
            const int block = 64 * 1024;
            const int page = 4 * 1024;
            var memory = new byte[2 * block];
            const string before = "&peer_id=-UT360S-abc123&port=54321";
            Encoding.ASCII.GetBytes(before).CopyTo(memory, block - page - before.Length);
            Encoding.ASCII.GetBytes("&key=STRANGER&numwant=5 ").CopyTo(memory, block);
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(memory) { Gap = (block - page, block) });

            var identity = scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.NotNull(identity);
            Assert.Equal("54321", identity.Port);
            Assert.Equal("FALLBACK", identity.Key);
            Assert.Equal("200", identity.NumWant);
        }

        /// <summary>The peer id alone can be left in memory before a whole announce; the values are the whole announce's.</summary>
        [Fact]
        public void PrefersAnAnnounceThatHasAPortAndAKey()
        {
            var memory = MemoryWith("&peer_id=-UT360S-leftover\0 GET /announce?info_hash=%aa&peer_id=-UT360S-abc123&port=54321&key=DEADBEEF&numwant=175 HTTP/1.1");
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(memory));

            var identity = scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.NotNull(identity);
            Assert.Equal("-UT360S-abc123", identity.PeerId);
            Assert.Equal("54321", identity.Port);
            Assert.Equal("DEADBEEF", identity.Key);
        }

        [Fact]
        public void UsesTheProfileDefaultWhenNumWantIsNotANumber()
        {
            var memory = MemoryWith("&peer_id=-UT360S-abc&numwant=lots&compact=1 x", padding: 0);
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(memory));

            var identity = scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback);

            Assert.Equal("200", identity!.NumWant);
        }

        [Fact]
        public void ReturnsNullWhenTheMarkerIsNotFound()
        {
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(Encoding.ASCII.GetBytes("nothing here")));
            Assert.Null(scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback));
        }

        [Fact]
        public void ReturnsNullWhenTheProcessIsNotRunning()
        {
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner([], canOpen: false));
            var messages = new List<string>();

            Assert.Null(scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback, messages.Add));
            Assert.Contains(messages, m => m.Contains("No uTorrent process found", StringComparison.Ordinal));
        }

        /// <summary>It runs as administrator, for one; "no process found" would send the user looking for the wrong thing.</summary>
        [Fact]
        public void SaysWhenTheClientMayNotBeRead()
        {
            var process = new FakeProcessMemoryScanner([]) { Opening = () => throw new UnauthorizedAccessException("Access is denied.") };
            var log = new List<string>();

            Assert.Null(new ClientValueScanner(process).TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback, log.Add));

            Assert.Equal("uTorrent: Access is denied.", log[^1]);
        }

        [Fact]
        public void ReturnsNullForProfilesThatCannotBeScanned()
        {
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner(Encoding.ASCII.GetBytes("&peer_id=-DE1200-x&")));
            Assert.Null(scanner.TryScan(Catalog.GetByName("Deluge 2.1.1"), Fallback));
        }

        [Fact]
        public void ReturnsNullWhenThePlatformDoesNotSupportScanning()
        {
            var scanner = new ClientValueScanner(NullProcessMemoryScanner.Instance);
            Assert.False(scanner.IsSupported);
            Assert.Null(scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback));
        }

        /// <summary>Every torrent that starts looks for its client, so a thousand of them must not search a thousand times.</summary>
        [Fact]
        public void AClientThatIsNotRunningIsLookedForAgainOnlyAfterAMinute()
        {
            var clock = new FakeClock();
            var process = new FakeProcessMemoryScanner([], canOpen: false);
            var scanner = new ClientValueScanner(process, clock);
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            var messages = new List<string>();

            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Null(scanner.TryScan(profile, Fallback, messages.Add));
            clock.Advance(TimeSpan.FromSeconds(ClientValueScanner.MissWaitSeconds - 1));
            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Equal(1, process.Opens);
            Assert.Equal(["Not looking for the uTorrent process again yet: a search less than a minute ago found nothing."], messages);

            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Equal(2, process.Opens);
        }

        [Fact]
        public void AClientWhoseValuesAreNotFoundIsSearchedAgainOnlyAfterAMinute()
        {
            var clock = new FakeClock();
            var process = new FakeProcessMemoryScanner(Encoding.ASCII.GetBytes("nothing here"));
            var scanner = new ClientValueScanner(process, clock);
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Equal(1, process.Opens);

            clock.Advance(TimeSpan.FromSeconds(ClientValueScanner.MissWaitSeconds));
            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Equal(2, process.Opens);
        }

        [Fact]
        public void AClientThatWasFoundIsReusedBriefly()
        {
            var clock = new FakeClock();
            var process = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc&key=DEADBEEF&compact=1 x", padding: 0));
            var scanner = new ClientValueScanner(process, clock);
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            Assert.NotNull(scanner.TryScan(profile, Fallback));
            Assert.NotNull(scanner.TryScan(profile, Fallback));
            clock.Advance(TimeSpan.FromSeconds(ClientValueScanner.HitWaitSeconds - 1));
            Assert.NotNull(scanner.TryScan(profile, Fallback));
            Assert.Equal(1, process.Opens);

            clock.Advance(TimeSpan.FromSeconds(1));
            Assert.NotNull(scanner.TryScan(profile, Fallback));
            Assert.Equal(2, process.Opens);
        }

        [Fact]
        public void CachedScansPreserveEachTorrentsGeneratedFallbackFields()
        {
            var process = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc&compact=1 x", padding: 0));
            var scanner = new ClientValueScanner(process, new FakeClock());
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            var alternate = Fallback with { Key = "SECONDKEY", Port = "4567", NumWant = "88" };

            var first = scanner.TryScan(profile, Fallback);
            var second = scanner.TryScan(profile, alternate);

            Assert.NotNull(first);
            Assert.NotNull(second);
            Assert.Equal("-UT360S-abc", second.PeerId);
            Assert.Equal("FALLBACK", first.Key);
            Assert.Equal("SECONDKEY", second.Key);
            Assert.Equal("4567", second.Port);
            Assert.Equal("88", second.NumWant);
            Assert.Equal(1, process.Opens);
        }

        [Fact]
        public void RegenerateBypassesASuccessfulCachedScan()
        {
            var process = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc&key=DEADBEEF&compact=1 x", padding: 0));
            var scanner = new ClientValueScanner(process, new FakeClock());
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            Assert.NotNull(scanner.TryScan(profile, Fallback));
            process.CanOpen = false;

            Assert.Null(scanner.TryScan(profile, Fallback, ignoreRecentMiss: true));
            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Equal(2, process.Opens);
        }

        [Fact]
        public void AThousandTorrentsOnlyScanARunningClientOnce()
        {
            var process = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc&port=54321&key=DEADBEEF&numwant=175&compact=1 x", padding: 0));
            var scanner = new ClientValueScanner(process, new FakeClock());
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            for (var i = 0; i < 1000; i++)
            {
                var copied = scanner.TryScan(profile, Fallback);
                Assert.NotNull(copied);
                Assert.Equal("-UT360S-abc", copied.PeerId);
            }

            Assert.Equal(1, process.Opens);
        }

        /// <summary>The user starts the client and asks for its values right away: that search cannot wait for the minute.</summary>
        [Fact]
        public void ASearchThatIgnoresTheRecentMissLooksAtOnceAndEndsTheWait()
        {
            var process = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc&key=DEADBEEF&compact=1 x", padding: 0), canOpen: false);
            var scanner = new ClientValueScanner(process, new FakeClock());
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            Assert.Null(scanner.TryScan(profile, Fallback));

            process.CanOpen = true;
            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Equal("-UT360S-abc", scanner.TryScan(profile, Fallback, ignoreRecentMiss: true)?.PeerId);
            Assert.Equal("-UT360S-abc", scanner.TryScan(profile, Fallback)?.PeerId);
            Assert.Equal(2, process.Opens);
        }

        [Fact]
        public void AClockSetBackDoesNotStretchTheWait()
        {
            var clock = new FakeClock();
            var process = new FakeProcessMemoryScanner([], canOpen: false);
            var scanner = new ClientValueScanner(process, clock);
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            Assert.Null(scanner.TryScan(profile, Fallback));

            clock.Advance(TimeSpan.FromHours(-1));
            Assert.Null(scanner.TryScan(profile, Fallback));

            Assert.Equal(2, process.Opens);
        }

        [Fact]
        public void EachClientWaitsForItsOwnMiss()
        {
            var process = new FakeProcessMemoryScanner([], canOpen: false);
            var scanner = new ClientValueScanner(process, new FakeClock());

            Assert.Null(scanner.TryScan(Catalog.GetByName("uTorrent 3.6.0"), Fallback));
            Assert.Null(scanner.TryScan(Catalog.GetByName("BitComet 1.20"), Fallback));

            Assert.Equal(2, process.Opens);
        }

        /// <summary>
        /// A start on the UI thread and Regenerate on the thread pool can search at the same time. A slow search that began
        /// first and found nothing must not bring the wait back after a newer one found the client.
        /// </summary>
        [Fact]
        public async Task AnOlderMissThatEndsLastDoesNotUndoANewerFind()
        {
            var client = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc&key=DEADBEEF&compact=1 x", padding: 0), canOpen: false);
            using var process = new FirstSearchWaits(client);
            var scanner = new ClientValueScanner(process, new FakeClock());
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            var older = Task.Run(() => scanner.TryScan(profile, Fallback), Ct);
            Assert.True(process.Entered.Wait(TimeSpan.FromMinutes(1), Ct));
            client.CanOpen = true;
            Assert.NotNull(scanner.TryScan(profile, Fallback, ignoreRecentMiss: true));
            process.Release.Set();
            Assert.Null(await older);

            Assert.NotNull(scanner.TryScan(profile, Fallback));
            Assert.Equal(2, client.Opens);
        }

        /// <summary>The other way round: the client quit between two searches, and the older find that ends last does not end the wait.</summary>
        [Fact]
        public async Task AnOlderFindThatEndsLastDoesNotUndoANewerMiss()
        {
            var client = new FakeProcessMemoryScanner(MemoryWith("&peer_id=-UT360S-abc&key=DEADBEEF&compact=1 x", padding: 0));
            using var process = new FirstSearchWaits(client);
            var scanner = new ClientValueScanner(process, new FakeClock());
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            var older = Task.Run(() => scanner.TryScan(profile, Fallback), Ct);
            Assert.True(process.Entered.Wait(TimeSpan.FromMinutes(1), Ct));
            client.CanOpen = false;
            Assert.Null(scanner.TryScan(profile, Fallback, ignoreRecentMiss: true));
            process.Release.Set();
            Assert.NotNull(await older);

            Assert.Null(scanner.TryScan(profile, Fallback));
            Assert.Equal(2, client.Opens);
        }

        private static byte[] MemoryWith(string announce, int padding = 70_000)
        {
            var text = new string('.', padding) + announce;
            return Encoding.ASCII.GetBytes(text);
        }

        /// <summary>Opens the client like <paramref name="client"/>, but the first search then waits until the test lets it go on.</summary>
        private sealed class FirstSearchWaits(IProcessMemoryScanner client) : IProcessMemoryScanner, IDisposable
        {
            private int opens;

            public bool IsSupported => true;

            public ManualResetEventSlim Entered { get; } = new();

            public ManualResetEventSlim Release { get; } = new();

            public ProcessMemorySession? Open(string processName)
            {
                var session = client.Open(processName);
                if (Interlocked.Increment(ref this.opens) == 1)
                {
                    this.Entered.Set();
                    this.Release.Wait();
                }

                return session;
            }

            public void Dispose()
            {
                this.Entered.Dispose();
                this.Release.Dispose();
            }
        }
    }
}
