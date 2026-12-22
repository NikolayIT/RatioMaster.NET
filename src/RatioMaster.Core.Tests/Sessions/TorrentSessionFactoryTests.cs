namespace RatioMaster.Core.Tests.Sessions
{
    using System.Globalization;
    using System.Text;

    using RatioMaster.Core.Clients;
    using RatioMaster.Core.MemoryScan;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tracker;

    public class TorrentSessionFactoryTests
    {
        private static readonly ClientProfileCatalog Catalog = ClientProfileCatalog.Load();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        private static TorrentDescriptor Descriptor => new()
        {
            InfoHash = new byte[20],
            TotalLength = 1000,
            TrackerUrl = "http://tracker.test/announce",
            Name = "t",
        };

        [Fact]
        public void GeneratesAnIdentityForAutomaticMode()
        {
            var identity = CreateFactory().CreateIdentity(new TorrentSettings { ClientName = "uTorrent 3.6.0" });

            Assert.Equal(ClientIdentitySource.Generated, identity.Source);
            Assert.StartsWith("-UT360S-", identity.PeerId, StringComparison.Ordinal);
            Assert.Equal("200", identity.NumWant);
        }

        [Fact]
        public void UsesCustomValuesAndFillsBlanksFromTheGenerator()
        {
            var settings = new TorrentSettings
            {
                ClientName = "uTorrent 3.6.0",
                IdentityMode = IdentityMode.Custom,
                CustomPeerId = "-UT3320-mypeerid",
                CustomPort = "45000",
                CustomKey = null,
                CustomNumWant = "  ",
            };

            var identity = CreateFactory().CreateIdentity(settings);

            Assert.Equal(ClientIdentitySource.Custom, identity.Source);
            Assert.Equal("-UT3320-mypeerid", identity.PeerId);
            Assert.Equal("45000", identity.Port);
            Assert.False(string.IsNullOrWhiteSpace(identity.Key));
            Assert.Equal("200", identity.NumWant);
        }

        /// <summary>
        /// A real client listens on one port for all of its torrents and keeps it (issue #56), so every torrent of a
        /// client announces the same port, picked once by that client's own rules.
        /// </summary>
        [Fact]
        public void TheTorrentsOfAClientShareItsPort()
        {
            var factory = CreateFactory();
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0" };

            var first = factory.CreateIdentity(settings);
            var second = factory.CreateIdentity(settings);

            Assert.Equal(first.Port, second.Port);
            Assert.InRange(int.Parse(first.Port, CultureInfo.InvariantCulture), 10000, 64999); // uTorrent's own range
            Assert.NotEqual(first.PeerId, second.PeerId); // the rest stays each torrent's own
        }

        [Fact]
        public void EachClientHasAPortOfItsOwn()
        {
            var factory = CreateFactory();

            var utorrent = factory.CreateIdentity(new TorrentSettings { ClientName = "uTorrent 3.6.0" });
            var qbittorrent = factory.CreateIdentity(new TorrentSettings { ClientName = "qBittorrent 5.2.4" });

            Assert.Equal(["qBittorrent 5.2.4", "uTorrent 3.6.0"], factory.Ports.Snapshot().Keys.Order(StringComparer.Ordinal));
            Assert.NotEqual(utorrent.Port, qbittorrent.Port);
        }

        [Fact]
        public void AClientKeepsItsPortAfterARestart()
        {
            var factory = CreateFactory();
            factory.Ports.Load(new Dictionary<string, string> { ["uTorrent 3.6.0"] = "35443" });

            Assert.Equal("35443", factory.CreateIdentity(new TorrentSettings { ClientName = "uTorrent 3.6.0" }).Port);
        }

        [Fact]
        public void APortTypedInWinsAndALeftBlankOneIsTheClients()
        {
            var factory = CreateFactory();
            factory.Ports.Load(new Dictionary<string, string> { ["uTorrent 3.6.0"] = "35443" });
            var custom = new TorrentSettings { ClientName = "uTorrent 3.6.0", IdentityMode = IdentityMode.Custom, CustomPort = "45000" };

            Assert.Equal("45000", factory.CreateIdentity(custom).Port);
            Assert.Equal("35443", factory.CreateIdentity(custom with { CustomPort = " " }).Port);
        }

        [Fact]
        public void TheBookSaysWhenAClientGetsItsPortAndDropsSavedValuesThatAreNoPort()
        {
            var factory = CreateFactory();
            factory.Ports.Load(new Dictionary<string, string> { ["uTorrent 3.6.0"] = "nope", ["Deluge 2.2.0"] = "70000" });
            var changes = 0;
            factory.Ports.Changed += (_, _) => changes++;

            factory.CreateIdentity(new TorrentSettings { ClientName = "uTorrent 3.6.0" });
            factory.CreateIdentity(new TorrentSettings { ClientName = "uTorrent 3.6.0" });

            Assert.Equal(1, changes);
            var ports = factory.Ports.Snapshot();
            Assert.NotEqual("nope", ports["uTorrent 3.6.0"]);
            Assert.False(ports.ContainsKey("Deluge 2.2.0"));
        }

        /// <summary>The port of the running client is the one all of its torrents announce, also after it has quit.</summary>
        [Fact]
        public void APortCopiedFromTheRunningClientBecomesTheClientsPort()
        {
            var memory = Encoding.ASCII.GetBytes(new string('.', 70_000)
                + "GET /announce?info_hash=%aa&peer_id=-UT360S-abc123&port=54321&uploaded=0&downloaded=0&key=DEADBEEF&numwant=175&compact=1 HTTP/1.1");
            var running = CreateFactory(new FakeProcessMemoryScanner(memory));
            running.Ports.Load(new Dictionary<string, string> { ["uTorrent 3.6.0"] = "35443" }); // picked before it ran
            var changes = 0;
            running.Ports.Changed += (_, _) => changes++;

            var copied = running.CreateIdentity(new TorrentSettings { ClientName = "uTorrent 3.6.0" });

            Assert.Equal(ClientIdentitySource.CopiedFromProcess, copied.Source);
            Assert.Equal("54321", copied.Port);
            Assert.Equal("54321", running.Ports.Snapshot()["uTorrent 3.6.0"]);
            Assert.Equal(1, changes);

            var afterItQuit = CreateFactory();
            afterItQuit.Ports.Load(running.Ports.Snapshot());
            Assert.Equal("54321", afterItQuit.CreateIdentity(new TorrentSettings { ClientName = "uTorrent 3.6.0" }).Port);
        }

        /// <summary>Start all with a thousand uTorrent torrents took minutes when each one looked for uTorrent itself.</summary>
        [Fact]
        public void TorrentsStartedTogetherLookForTheClientOnceAndTheRegenerateButtonAlwaysLooks()
        {
            var process = new FakeProcessMemoryScanner([], canOpen: false);
            var factory = CreateFactory(process);
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0" };
            var logs = new List<string>();

            factory.Create(Descriptor with { InfoHash = Hash(1) }, settings);
            factory.Create(Descriptor with { InfoHash = Hash(2) }, settings, logs.Add);
            factory.Create(Descriptor with { InfoHash = Hash(3) }, settings);
            Assert.Equal(1, process.Opens);
            Assert.Contains(logs, l => l.StartsWith("Not looking for the uTorrent process again yet", StringComparison.Ordinal));

            factory.CreateIdentity(settings);
            Assert.Equal(2, process.Opens);
        }

        [Fact]
        public void StartingAThousandTorrentsUsesOneSuccessfulMemoryScan()
        {
            var memory = Encoding.ASCII.GetBytes(new string('.', 70_000)
                + "GET /announce?info_hash=%aa&peer_id=-UT360S-abc123&port=54321&uploaded=0&downloaded=0&key=DEADBEEF&numwant=175&compact=1 HTTP/1.1");
            var process = new FakeProcessMemoryScanner(memory);
            var factory = CreateFactory(process);
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0" };

            for (var i = 0; i < 1000; i++)
            {
                var session = factory.Create(Descriptor with { InfoHash = Hash(i) }, settings);

                Assert.Equal(ClientIdentitySource.CopiedFromProcess, session.Identity.Source);
                Assert.Equal("-UT360S-abc123", session.Identity.PeerId);
                Assert.Equal("54321", session.Identity.Port);
            }

            Assert.Equal(1, process.Opens);
        }

        [Fact]
        public void CreatesASessionForTheResolvedProfile()
        {
            var session = CreateFactory().Create(Descriptor, new TorrentSettings { ClientName = "Deluge 2.1.1" });

            Assert.Equal("Deluge 2.1.1", session.Profile.Name);
            Assert.Equal(TorrentSessionState.Idle, session.State);
            Assert.StartsWith("-DE211s-", session.Identity.PeerId, StringComparison.Ordinal);
        }

        [Fact]
        public void UnknownClientNameFallsBackToTheCatalogDefault()
        {
            var session = CreateFactory().Create(Descriptor, new TorrentSettings { ClientName = "Nope 1.0" });
            Assert.Equal(Catalog.DefaultName, session.Profile.Name);
        }

        /// <summary>
        /// A real client has one torrent with two trackers there, and one peer id (issue #59). With a peer id each, the
        /// listener they share answered a peer with the id of one row when its tracker had given it the other's.
        /// </summary>
        [Fact]
        public void TheRowsOfOneTorrentShareTheirIdentity()
        {
            var factory = CreateFactory();
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0" };

            var first = factory.Create(Descriptor, settings);
            var second = factory.Create(Descriptor with { TrackerUrl = "http://other.test/announce" }, settings);

            Assert.Equal(first.Identity, second.Identity);
        }

        [Fact]
        public void OtherTorrentsAndOtherClientsHaveIdentitiesOfTheirOwn()
        {
            var factory = CreateFactory();
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0" };
            var first = factory.Create(Descriptor, settings);

            var otherTorrent = factory.Create(Descriptor with { InfoHash = Hash(1) }, settings);
            var otherClient = factory.Create(Descriptor, settings with { ClientName = "qBittorrent 5.2.4" });

            Assert.NotEqual(first.Identity.PeerId, otherTorrent.Identity.PeerId);
            Assert.StartsWith("-qB", otherClient.Identity.PeerId, StringComparison.Ordinal);
        }

        /// <summary>uTorrent makes a new key every ten minutes, for the torrent and not for each of its trackers.</summary>
        [Fact]
        public async Task ANewKeyIsTheKeyOfAllTheRowsOfATorrent()
        {
            var clock = new FakeClock();
            var tracker = new FakeTrackerClient();
            var factory = CreateFactory(tracker: tracker, clock: clock);
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0", UseTcpListener = false };
            var first = factory.Create(Descriptor, settings);
            var second = factory.Create(Descriptor with { TrackerUrl = "http://other.test/announce" }, settings);
            await first.StartAsync(Ct);
            await second.StartAsync(Ct);

            clock.Advance(TimeSpan.FromMinutes(11));
            first.RequestUpdate();
            await first.TickAsync(Ct);
            clock.Advance(TimeSpan.FromMinutes(1));
            second.RequestUpdate();
            await second.TickAsync(Ct);

            var keys = tracker.Announces.Select(a => a.Values.Key).ToList();
            Assert.Equal(4, keys.Count);
            Assert.Equal(keys[0], keys[1]);
            Assert.NotEqual(keys[0], keys[2]);
            Assert.Equal(keys[2], keys[3]);
            Assert.Equal(keys[3], second.Snapshot.Key);
            Assert.Single(tracker.Announces.Select(a => a.Values.PeerId).Distinct());
        }

        /// <summary>A key left blank is the client's own, which goes on making new ones; only a typed one stays.</summary>
        [Fact]
        public async Task AKeyLeftBlankInACustomIdentityFollowsTheOneOfTheTorrent()
        {
            var clock = new FakeClock();
            var tracker = new FakeTrackerClient();
            var factory = CreateFactory(tracker: tracker, clock: clock);
            var automatic = new TorrentSettings { ClientName = "uTorrent 3.6.0", UseTcpListener = false };
            var blank = automatic with { IdentityMode = IdentityMode.Custom, CustomNumWant = "50" };
            var alone = Descriptor with { InfoHash = Hash(7) };
            TorrentSession[] rows =
            [
                factory.Create(Descriptor, automatic),
                factory.Create(Descriptor with { TrackerUrl = "http://other.test/announce" }, blank),
                factory.Create(Descriptor with { TrackerUrl = "http://third.test/announce" }, blank with { CustomKey = "MINE" }),
                factory.Create(alone, blank),
            ];
            foreach (var row in rows)
            {
                await row.StartAsync(Ct);
            }

            clock.Advance(TimeSpan.FromMinutes(11));
            foreach (var row in rows)
            {
                row.RequestUpdate();
                await row.TickAsync(Ct);
            }

            var keys = tracker.Announces.Select(a => a.Values.Key).ToList();
            Assert.Equal([keys[0], keys[0], "MINE", keys[3]], keys.Take(4));
            Assert.Equal([keys[4], keys[4], "MINE", keys[7]], keys.Skip(4));
            Assert.NotEqual(keys[0], keys[4]);
            Assert.NotEqual(keys[3], keys[7]);
            Assert.Equal(["200", "50", "50", "50"], tracker.Announces.Take(4).Select(a => a.Values.NumWant));
        }

        [Fact]
        public async Task ATorrentGetsANewIdentityOnceAllOfItsRowsHaveStopped()
        {
            var factory = CreateFactory();
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0", UseTcpListener = false };
            var first = factory.Create(Descriptor, settings);
            var second = factory.Create(Descriptor with { TrackerUrl = "http://other.test/announce" }, settings);
            await first.StartAsync(Ct);
            await second.StartAsync(Ct);

            await first.StopAsync();
            var again = factory.Create(Descriptor, settings);
            await again.StartAsync(Ct);
            Assert.Equal(second.Identity.PeerId, again.Identity.PeerId); // the other row still runs

            await second.StopAsync();
            await again.StopAsync();
            Assert.NotEqual(second.Identity.PeerId, factory.Create(Descriptor, settings).Identity.PeerId);
        }

        /// <summary>
        /// A row that is removed says goodbye in the background, and the same torrent can be added again meanwhile. It has the
        /// same peer ID then: a stopped announce that came after its started one would take it off the tracker's list again.
        /// </summary>
        [Theory]
        [InlineData("")]
        [InlineData("#again")] // is not sent, so it is the same tracker
        public async Task ATorrentThatIsAddedAgainIsAnnouncedAfterTheGoodbyeOfItsLastRun(string label)
        {
            var goodbye = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tracker = new FakeTrackerClient { BeforeAnswer = (trackerEvent, _) => trackerEvent == TrackerEvent.Stopped ? goodbye.Task : Task.CompletedTask };
            var factory = CreateFactory(tracker: tracker);
            var settings = new TorrentSettings { UseTcpListener = false };
            var removed = factory.Create(Descriptor, settings);
            removed.Start();
            await UntilAsync(() => removed.State == TorrentSessionState.Downloading);
            var leaving = removed.DisposeAsync().AsTask();

            var again = factory.Create(Descriptor with { TrackerUrl = Descriptor.TrackerUrl + label }, settings);
            var elsewhere = factory.Create(Descriptor with { TrackerUrl = "http://other.test/announce" }, settings);
            again.Start();
            elsewhere.Start();

            // Which of them the tracker hears first, the goodbye or the row elsewhere, is up to the thread pool.
            await UntilAsync(() => elsewhere.State == TorrentSessionState.Downloading && tracker.Announces.Count >= 3);
            Assert.Equal(TorrentSessionState.Starting, again.State);
            Assert.Equal(3, tracker.Announces.Count);

            goodbye.SetResult();
            await leaving;
            await UntilAsync(() => again.State == TorrentSessionState.Downloading);
            Assert.Equal(4, tracker.Announces.Count);
            await again.StopAsync();
            await elsewhere.StopAsync();
        }

        [Fact]
        public void ACustomIdentityIsItsRowsOwnAndTakesOnlyWhatItLeavesBlank()
        {
            var factory = CreateFactory();
            var automatic = new TorrentSettings { ClientName = "uTorrent 3.6.0" };
            var first = factory.Create(Descriptor, automatic with { IdentityMode = IdentityMode.Custom, CustomPeerId = "-UT360S-mine" });
            var second = factory.Create(Descriptor, automatic);
            Assert.NotEqual("-UT360S-mine", second.Identity.PeerId);

            var third = factory.Create(Descriptor, automatic with { IdentityMode = IdentityMode.Custom, CustomKey = "MINE" });

            Assert.Equal("-UT360S-mine", first.Identity.PeerId);
            Assert.Equal(second.Identity.PeerId, third.Identity.PeerId);
            Assert.Equal("MINE", third.Identity.Key);
            Assert.Equal(ClientIdentitySource.Custom, third.Identity.Source);
        }

        [Fact]
        public void WhatIsTypedIntoACustomIdentityCannotBreakTheRequest()
        {
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0", IdentityMode = IdentityMode.Custom, CustomPeerId = "-UT360S-a&b#c+\u00e9%7e", CustomKey = "A B" };

            var identity = CreateFactory().Create(Descriptor, settings).Identity;

            Assert.Equal("-UT360S-a%26b%23c%2B%E9%7e", identity.PeerId);
            Assert.Equal("A%20B", identity.Key);
        }

        private static async Task UntilAsync(Func<bool> condition)
        {
            for (var waited = 0; !condition(); waited++)
            {
                Assert.True(waited < 2000, "It did not come to that in time.");
                await Task.Delay(10, Ct);
            }
        }

        private static byte[] Hash(int number)
        {
            var hash = new byte[20];
            System.Buffers.Binary.BinaryPrimitives.WriteInt32LittleEndian(hash, number);
            return hash;
        }

        private static TorrentSessionFactory CreateFactory(IProcessMemoryScanner? memory = null, FakeTrackerClient? tracker = null, FakeClock? clock = null) => new(
            Catalog,
            tracker ?? new FakeTrackerClient(),
            new ClientValueScanner(memory ?? NullProcessMemoryScanner.Instance),
            new FakeLocalIpProvider(),
            new DeterministicRandomSource(99),
            clock);
    }
}
