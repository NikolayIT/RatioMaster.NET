namespace RatioMaster.Core.Tests.Sessions
{
    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Bencode;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Logging;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tracker;

    public class TorrentSessionTests
    {
        private const long KiB = 1024;
        private static readonly ClientProfile Profile = ClientProfileCatalog.Load().GetByName("uTorrent 3.6.0");
        private static readonly byte[] InfoHash = Enumerable.Range(0, 20).Select(i => (byte)((i * 3) + 1)).ToArray();

        private readonly FakeClock clock = new();
        private readonly FakeLocalIpProvider localIp = new();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task StartSendsStartedAnnounceAndScrape()
        {
            var (session, tracker) = this.Create();

            await session.StartAsync(Ct);

            var (evt, values) = Assert.Single(tracker.Announces);
            Assert.Equal(TrackerEvent.Started, evt);
            Assert.Equal(0, values.Uploaded);
            Assert.Equal(0, values.Downloaded);
            Assert.Equal(1_000_000, values.Left);
            Assert.Equal("50000", values.Port);
            Assert.Equal("-UT3320-abcdefghijkl", values.PeerId);
            Assert.Equal("KEY12345", values.Key);
            Assert.Equal("200", values.NumWant);
            Assert.Equal("1.2.3.4", values.LocalIp);
            Assert.Equal(InfoHashEncoder.Encode(InfoHash, Profile.HashUpperCase, Profile.Unreserved), values.InfoHashEncoded);
            Assert.Equal(1, tracker.ScrapeCount);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
            Assert.Equal(10, session.Snapshot.Seeders);
            Assert.Equal(5, session.Snapshot.Leechers);
        }

        /// <summary>A program that starts with the computer can be there before the network.</summary>
        [Fact]
        public async Task EveryAnnounceHasTheLocalIpOfItsTime()
        {
            var (session, tracker) = this.Create();
            this.localIp.Ip = "127.0.0.1";
            await session.StartAsync(Ct);

            this.localIp.Ip = "192.168.1.5";
            session.RequestUpdate();
            await this.TickAsync(session, 1);

            Assert.Equal(["127.0.0.1", "192.168.1.5"], tracker.Announces.Select(a => a.Values.LocalIp));
        }

        [Fact]
        public async Task CountersGrowEachTickByTheConfiguredRates()
        {
            var (session, _) = this.Create();
            await session.StartAsync(Ct);

            await this.TickAsync(session, 3);

            var stats = session.Snapshot;
            Assert.Equal(3 * 60 * KiB, stats.Uploaded);
            Assert.Equal(3 * 30 * KiB, stats.Downloaded);
            Assert.Equal(1_000_000 - (3 * 30 * KiB), stats.Left);
            Assert.Equal(TimeSpan.FromSeconds(3), stats.TotalRunningTime);
            Assert.Equal(3 * 30 * KiB / 1_000_000.0 * 100, stats.FinishedPercent, 6);
            Assert.Null(stats.Ratio); // below 100 KB downloaded
        }

        [Fact]
        public async Task DisabledRandomnessStillAddsUpToNineBytesOfNoise()
        {
            var random = new ScriptedRandomSource(ints: [7, 3]);
            var (session, _) = this.Create(random: random);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal((60 * KiB) + 7, session.Snapshot.Uploaded);
            Assert.Equal((30 * KiB) + 3, session.Snapshot.Downloaded);
        }

        [Fact]
        public async Task ASpeedOfZeroWithNoRandomPartUploadsNothing()
        {
            var (session, _) = this.Create(QuietSettings() with { UploadRateBytes = 0, DownloadRateBytes = 0 }, random: new ScriptedRandomSource(ints: [7, 3, 7, 3]));
            await session.StartAsync(Ct);

            await this.TickAsync(session, 2);

            Assert.Equal(0, session.Snapshot.Uploaded);
            Assert.Equal(0, session.Snapshot.Downloaded);
        }

        /// <summary>To the byte and with both limits included: in whole kB, 0-1 was always 0 and 1-10 never came to 10.</summary>
        [Theory]
        [InlineData(1, 10, 0.0, 1024)]
        [InlineData(1, 10, 0.5, 5632)]
        [InlineData(1, 10, 0.9999999, 10240)]
        [InlineData(10, 1, 0.9999999, 10240)] // the other way round means the same range
        [InlineData(0, 1, 0.5, 512)]
        [InlineData(5, 5, 0.7, 5120)]
        [InlineData(-10, 10, 0.0, -10240)] // a speed that goes both ways
        public async Task TheRandomPartIsAnyNumberOfBytesInItsRange(int minKb, int maxKb, double drawn, long expected)
        {
            var settings = QuietSettings() with { UploadRandomEnabled = true, UploadRandomMinKb = minKb, UploadRandomMaxKb = maxKb };
            var (session, _) = this.Create(settings, random: new ScriptedRandomSource(doubles: [drawn]));
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal((60 * KiB) + expected, session.Snapshot.Uploaded);
        }

        /// <summary>The list showed the same speed for days with the random part on (issue #72): the one it is added to.</summary>
        [Fact]
        public async Task TheSpeedsShownAreTheOnesOfTheLastSecond()
        {
            var settings = QuietSettings() with { UploadRandomEnabled = true, UploadRandomMinKb = 1, UploadRandomMaxKb = 10, DownloadRandomEnabled = true, DownloadRandomMinKb = -5, DownloadRandomMaxKb = 5 };
            var (session, _) = this.Create(settings, random: new ScriptedRandomSource(doubles: [0.1, 0.9, 0.6, 0.2]));
            await session.StartAsync(Ct);

            var previous = session.Snapshot;
            var uploadSpeeds = new List<long>();
            for (var second = 0; second < 2; second++)
            {
                await this.TickAsync(session, 1);

                var now = session.Snapshot;
                Assert.Equal(now.Uploaded - previous.Uploaded, now.UploadRateBytes);
                Assert.Equal(now.Downloaded - previous.Downloaded, now.DownloadRateBytes);
                uploadSpeeds.Add(now.UploadRateBytes);
                previous = now;
            }

            Assert.Equal(2, uploadSpeeds.Distinct().Count());
        }

        [Fact]
        public async Task ARandomPartBelowZeroNeverTakesTheCountersBack()
        {
            var settings = QuietSettings() with { UploadRateBytes = 2 * KiB, UploadRandomEnabled = true, UploadRandomMinKb = -10, UploadRandomMaxKb = 0 };
            var (session, _) = this.Create(settings, random: new ScriptedRandomSource(doubles: [0.99, 0.0]));
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);
            var uploaded = session.Snapshot.Uploaded;
            Assert.True(uploaded > 0);

            await this.TickAsync(session, 1);
            Assert.Equal(uploaded, session.Snapshot.Uploaded);
            Assert.Equal(0, session.Snapshot.UploadRateBytes);
        }

        [Fact]
        public async Task CompletesOnceWhenLeftReachesZero()
        {
            var settings = QuietSettings() with { DownloadRateBytes = 200_000 };
            var (session, tracker) = this.Create(settings, totalLength: 100_000);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 2);

            var stats = session.Snapshot;
            Assert.Equal(100_000, stats.Downloaded);
            Assert.Equal(0, stats.Left);
            Assert.Equal(0, stats.DownloadRateBytes);
            Assert.Equal(100, stats.FinishedPercent);
            Assert.Equal(TorrentSessionState.Seeding, session.State);
            Assert.Equal(1, tracker.Announces.Count(a => a.Event == TrackerEvent.Completed));
            Assert.Equal(2, tracker.ScrapeCount); // start + completed
        }

        /// <summary>
        /// A real client counts the next interval from the completed announce, and so did 0.43. Otherwise the
        /// update that was due follows the completed announce within seconds, which a tracker can refuse as too early.
        /// </summary>
        [Fact]
        public async Task TheCompletedAnnounceStartsTheNextInterval()
        {
            var settings = QuietSettings() with { IntervalSeconds = 60, DownloadRateBytes = 10_000 };
            var (session, tracker) = this.Create(settings, totalLength: 500_000, configureTracker: t => t.Interval = 60);
            await session.StartAsync(Ct);

            // 500 000 bytes at 10 000 a second: the download completes ten seconds before the update is due.
            await this.TickAsync(session, 50);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.Completed], tracker.Announces.Select(a => a.Event));
            Assert.Equal(TimeSpan.FromSeconds(60), session.Snapshot.NextUpdateIn);

            await this.TickAsync(session, 60);
            Assert.Equal(2, tracker.Announces.Count);

            await this.TickAsync(session, 1);
            Assert.Equal(TrackerEvent.None, tracker.Announces.Last().Event);
        }

        [Fact]
        public async Task StartsInSeedModeAtHundredPercent()
        {
            var settings = QuietSettings() with { FinishedPercent = 100 };
            var (session, tracker) = this.Create(settings);
            await session.StartAsync(Ct);

            Assert.Equal(TorrentSessionState.Seeding, session.State);
            Assert.Equal(0, tracker.Announces[0].Values.Left);

            await this.TickAsync(session, 2);

            Assert.Equal(2 * 60 * KiB, session.Snapshot.Uploaded);
            Assert.Equal(0, session.Snapshot.Downloaded);
            Assert.DoesNotContain(tracker.Announces, a => a.Event == TrackerEvent.Completed);
            Assert.Equal(100, session.Snapshot.FinishedPercent);
        }

        [Fact]
        public async Task PartialFinishedPercentSetsTheRemainingSize()
        {
            var settings = QuietSettings() with { FinishedPercent = 25 };
            var (session, tracker) = this.Create(settings, totalLength: 1000);
            await session.StartAsync(Ct);

            Assert.Equal(750, tracker.Announces[0].Values.Left);
            Assert.Equal(25, session.Snapshot.FinishedPercent, 6);
        }

        [Fact]
        public async Task ATorrentBelowAHundredPercentHasSomethingLeft()
        {
            var settings = QuietSettings() with { FinishedPercent = 99.99, DownloadRateBytes = 0 };
            var (session, tracker) = this.Create(settings, totalLength: 1024);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 3);

            Assert.Equal(1, Assert.Single(tracker.Announces).Values.Left);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
        }

        [Fact]
        public async Task TheResumePointFollowsTheDownload()
        {
            var (session, _) = this.Create(totalLength: 1_000_000);
            await session.StartAsync(Ct);
            Assert.Null(session.Snapshot.ResumeFinishedPercent); // nothing downloaded yet

            await this.TickAsync(session, 3);

            Assert.Equal(9.216, session.Snapshot.ResumeFinishedPercent); // 92 160 bytes
        }

        /// <summary>
        /// Stopping and starting again, or quitting and coming back, carries on where the download got to, as a real
        /// client does and 0.43 did, instead of announcing the whole torrent as left again.
        /// </summary>
        [Fact]
        public async Task ATorrentStartedFromItsResumePointCarriesOnWhereItGotTo()
        {
            var (first, _) = this.Create(totalLength: 1_000_000);
            await first.StartAsync(Ct);
            await this.TickAsync(first, 3);
            var resume = first.Snapshot.ResumeFinishedPercent!.Value;

            var (second, tracker) = this.Create(QuietSettings() with { FinishedPercent = resume }, totalLength: 1_000_000);
            await second.StartAsync(Ct);

            // A ten-thousandth of a percent of this torrent is one byte.
            Assert.InRange(tracker.Announces[0].Values.Left, first.Snapshot.Left, first.Snapshot.Left + 1);
        }

        [Fact]
        public async Task ACompletedTorrentResumesAsASeed()
        {
            var settings = QuietSettings() with { DownloadRateBytes = 200_000 };
            var (session, _) = this.Create(settings, totalLength: 100_000);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(100, session.Snapshot.ResumeFinishedPercent);
        }

        [Theory]
        [InlineData(99_999_999, 100_000_000, 99.9999)] // one byte short must not come back as complete, which would mean seed only
        [InlineData(2_900, 1_000_000, 0.29)] // 0.29 is 0.28999... in binary, so rounding the percentage itself down gives 0.2899
        [InlineData(5 * 60 * 30 * KiB, 1L << 40, 0.0008)] // five minutes of a slow download, of 1 TB
        public async Task TheResumePointIsRoundedDownToFourDecimals(long downloaded, long totalLength, double expected)
        {
            var settings = QuietSettings() with { DownloadRateBytes = downloaded };
            var (session, _) = this.Create(settings, totalLength: totalLength);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(expected, session.Snapshot.ResumeFinishedPercent);
        }

        [Fact]
        public async Task AnnounceValuesAreFlooredToTheProtocolDenominators()
        {
            var settings = QuietSettings() with { UploadRateBytes = 20_000, DownloadRateBytes = 100 };
            var (session, tracker) = this.Create(settings);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 1);
            Assert.Equal(20_000, session.Snapshot.Uploaded);

            session.RequestUpdate();
            await this.TickAsync(session, 1);

            var update = tracker.Announces.Last(a => a.Event == TrackerEvent.None).Values;
            Assert.Equal(32_768, update.Uploaded);     // 40 000 floored to a 16 KiB multiple
            Assert.Equal(192, update.Downloaded);      // 200 floored to a 16-byte multiple
            Assert.Equal(1_000_000 - 192, update.Left);
        }

        /// <summary>
        /// What an announce rounded off was taken off the counter, so a torrent that uploads less than 16 KiB between two
        /// announces never got anywhere.
        /// </summary>
        [Fact]
        public async Task WhatAnAnnounceRoundsOffCountsForTheNextOne()
        {
            var settings = QuietSettings() with { UploadRateBytes = 200, DownloadRateBytes = 1 };
            var (session, tracker) = this.Create(settings, configureTracker: t => t.Interval = 60);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 183);

            Assert.Equal([0, 16_384, 32_768], tracker.Announces.Skip(1).Select(a => a.Values.Uploaded));
            Assert.Equal([48, 112, 176], tracker.Announces.Skip(1).Select(a => a.Values.Downloaded));
            Assert.Equal(183 * 200, session.Snapshot.Uploaded);
            Assert.Equal(1_000_000 - 183, session.Snapshot.Left);
        }

        /// <summary>Left is 0, so the bytes over a multiple of 16 have been downloaded as well.</summary>
        [Fact]
        public async Task ACompleteDownloadIsAnnouncedToTheLastByte()
        {
            var (session, tracker) = this.Create(QuietSettings() with { DownloadRateBytes = 200_000 }, totalLength: 100_003);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            var completed = tracker.Announces.Last();
            Assert.Equal(TrackerEvent.Completed, completed.Event);
            Assert.Equal(100_003, completed.Values.Downloaded);
            Assert.Equal(0, completed.Values.Left);
        }

        [Theory]
        [InlineData(120, 120)]
        [InlineData(10, 60)]
        [InlineData(999_999, 86_400)]
        public async Task TrackerIntervalOverridesTheConfiguredOneWithinClamps(int trackerInterval, int expected)
        {
            var adjustments = new List<EngineAdjustment>();
            var (session, _) = this.Create(configureTracker: t => t.Interval = trackerInterval);
            session.Adjusted += (_, a) => adjustments.Add(a);

            await session.StartAsync(Ct);

            Assert.Equal(TimeSpan.FromSeconds(expected), session.Snapshot.NextUpdateIn);
            Assert.Contains(adjustments, a => a.IntervalSeconds == expected);
        }

        [Fact]
        public async Task ZeroLeechersPauseTheUploadByDefault()
        {
            // Issue #16 / #42: a tracker can notice upload with no leechers, one of the things that may get
            // an account banned, so the default is to pause and nothing is reported as uploaded meanwhile.
            var logs = new List<LogEntry>();
            var (session, tracker) = this.Create(configureTracker: t => t.Incomplete = 0);
            session.LogEmitted += (_, e) => logs.Add(e);
            Assert.True(session.Settings.StopUploadWhenNoLeechers);

            await session.StartAsync(Ct);
            await this.TickAsync(session, 3);
            session.RequestUpdate();
            await this.TickAsync(session, 1);

            Assert.Equal(0, session.Snapshot.UploadRateBytes);
            Assert.Equal(0, session.Snapshot.Uploaded);
            Assert.Equal(2, tracker.Announces.Count);
            Assert.All(tracker.Announces, a => Assert.Equal(0, a.Values.Uploaded));
            Assert.Equal(4 * 30 * KiB, session.Snapshot.Downloaded); // the download is not affected
            Assert.Contains(logs, l => l.Text.Contains("upload paused", StringComparison.Ordinal));
            Assert.Equal(60 * KiB, session.Settings.UploadRateBytes); // the user's speed is not overwritten
        }

        /// <summary>
        /// A tracker counts a torrent that downloads among the leechers. Alone with the seeders it was told "1 leecher",
        /// itself, and uploaded to nobody, which is what the option is there to prevent.
        /// </summary>
        [Fact]
        public async Task TheTorrentItselfIsNoLeecherToUploadTo()
        {
            var logs = new List<LogEntry>();
            var (session, tracker) = this.Create(totalLength: 1_000_000_000, configureTracker: t => t.Incomplete = 1);
            session.LogEmitted += (_, e) => logs.Add(e);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 3);

            Assert.Equal(1, session.Snapshot.Leechers); // shown as the tracker reports it
            Assert.Equal(0, session.Snapshot.Uploaded);
            Assert.Contains(logs, l => l.Text.StartsWith("The only leecher the tracker reports is this torrent", StringComparison.Ordinal));

            tracker.Incomplete = 2;
            session.RequestUpdate();
            await this.TickAsync(session, 3);
            Assert.Equal(2 * 60 * KiB, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task TheOneLeecherASeedIsToldAboutIsSomebodyElse()
        {
            var (session, _) = this.Create(QuietSettings() with { FinishedPercent = 100 }, configureTracker: t => t.Incomplete = 1);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(60 * KiB, session.Snapshot.Uploaded);
        }

        /// <summary>
        /// Some trackers (NexusPHP) read the counts before they add a torrent that has just started. The peers they list
        /// are all others, as many as they count, so the one leecher among them is not this torrent.
        /// </summary>
        [Fact]
        public async Task ATrackerThatHasNotCountedTheTorrentYetDoesNotPauseIt()
        {
            var (session, _) = this.Create(totalLength: 1_000_000_000, configureTracker: t =>
            {
                t.Complete = 3;
                t.Incomplete = 1;
                t.PeerCount = 4;
            });
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(60 * KiB, session.Snapshot.Uploaded);
        }

        /// <summary>Somebody else can have the port of the torrent; where the tracker gives the peer IDs, they tell who is who.</summary>
        [Theory]
        [InlineData("-qB5240-somebodyelse", 60 * KiB)]
        [InlineData("-UT3320-abcdefghijkl", 0)]
        public async Task AListedPeerIsTheTorrentItselfOnlyWithItsPeerId(string peerId, long uploaded)
        {
            var peer = new BencodeDictionary().Set("ip", "192.0.2.7").Set("port", 50000).Set("peer id", peerId);
            var answer = new BencodeDictionary().Set("interval", 1800).Set("complete", 0).Set("incomplete", 1).Set("peers", new BencodeList([peer]));
            var (session, _) = this.Create(totalLength: 1_000_000_000, configureTracker: t => t.AnnounceOverride = _ => AnnounceResponse.Parse(answer));
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(uploaded, session.Snapshot.Uploaded);
        }

        /// <summary>The scrape comes after the announce, so its count has the torrent in it.</summary>
        [Fact]
        public async Task TheScrapeCountsTheTorrentItselfToo()
        {
            var (session, _) = this.Create(totalLength: 1_000_000_000, configureTracker: t =>
            {
                t.ScrapeComplete = 10;
                t.ScrapeIncomplete = 1;
            });
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(0, session.Snapshot.Uploaded);
        }

        /// <summary>Not every tracker tells how many seeds there are, and the leechers alone say whether somebody is there to upload to.</summary>
        [Theory]
        [InlineData(null)]
        [InlineData(-1)]
        public async Task TheLeechersCountWithoutTheSeedersToo(int? complete)
        {
            var (session, tracker) = this.Create(QuietSettings() with { FinishedPercent = 100 }, configureTracker: t =>
            {
                t.Complete = complete;
                t.Incomplete = 0;
            });
            await session.StartAsync(Ct);
            await this.TickAsync(session, 2);
            Assert.Equal(0, session.Snapshot.Uploaded);
            Assert.Null(session.Snapshot.Seeders);
            Assert.Equal(0, session.Snapshot.Leechers);

            // The other way round: what the tracker does not tell stays as it was.
            tracker.Complete = 4;
            tracker.Incomplete = null;
            session.RequestUpdate();
            await this.TickAsync(session, 2);
            Assert.Equal(4, session.Snapshot.Seeders);
            Assert.Equal(0, session.Snapshot.Leechers);
            Assert.Equal(0, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task TheScrapedLeechersCountWithoutTheSeedersToo()
        {
            var (session, _) = this.Create(QuietSettings() with { FinishedPercent = 100 }, configureTracker: t =>
            {
                t.Complete = null;
                t.Incomplete = null;
                t.ScrapeIncomplete = 0;
            });
            await session.StartAsync(Ct);

            await this.TickAsync(session, 2);

            Assert.Equal(0, session.Snapshot.Leechers);
            Assert.Equal(0, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task ZeroLeechersDoNotPauseTheUploadWhenTheOptionIsOff()
        {
            var settings = QuietSettings() with { StopUploadWhenNoLeechers = false };
            var (session, _) = this.Create(settings, configureTracker: t => t.Incomplete = 0);

            await session.StartAsync(Ct);
            await this.TickAsync(session, 3);

            Assert.Equal(60 * KiB, session.Snapshot.UploadRateBytes);
            Assert.Equal(3 * 60 * KiB, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task UploadResumesWhenTheTrackerReportsLeechersAgain()
        {
            var logs = new List<LogEntry>();
            var (session, tracker) = this.Create(configureTracker: t => t.Incomplete = 0);
            session.LogEmitted += (_, e) => logs.Add(e);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 2);
            Assert.Equal(0, session.Snapshot.Uploaded);

            tracker.Incomplete = 3;
            session.RequestUpdate();
            await this.TickAsync(session, 1); // this tick grows nothing (still paused) and then announces
            await this.TickAsync(session, 2);

            Assert.Equal(60 * KiB, session.Snapshot.UploadRateBytes);
            Assert.Equal(2 * 60 * KiB, session.Snapshot.Uploaded);
            Assert.Contains(logs, l => l.Text.Contains("Upload resumed: the tracker reports 3 leechers", StringComparison.Ordinal));
        }

        [Fact]
        public async Task ZeroLeechersReportedByTheScrapePauseTheUploadToo()
        {
            var (session, _) = this.Create(configureTracker: t =>
            {
                t.Incomplete = 5;
                t.ScrapeComplete = 10;
                t.ScrapeIncomplete = 0;
            });

            await session.StartAsync(Ct); // the started announce says 5, the scrape right after it says 0
            await this.TickAsync(session, 2);

            Assert.Equal(0, session.Snapshot.Leechers);
            Assert.Equal(0, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task ARandomSpeedOnTheNextUpdateCannotBypassThePause()
        {
            // 0.43 zeroed the configured speed instead of gating the counter, so the "random speed on each
            // update" feature quietly switched the upload back on with no leechers.
            var settings = QuietSettings() with { NextUpdateRandomUpload = true, NextUpdateUploadMinKb = 10, NextUpdateUploadMaxKb = 50 };
            var (session, _) = this.Create(settings, configureTracker: t => t.Incomplete = 0);

            await session.StartAsync(Ct);
            session.RequestUpdate();
            await this.TickAsync(session, 3);

            Assert.Equal(0, session.Snapshot.UploadRateBytes);
            Assert.Equal(0, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task ALiveSpeedEditCannotBypassThePause()
        {
            var (session, _) = this.Create(configureTracker: t => t.Incomplete = 0);
            await session.StartAsync(Ct);

            session.UpdateLiveSettings(QuietSettings() with { UploadRateBytes = 500 * KiB });
            await this.TickAsync(session, 2);

            Assert.Equal(0, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task SwitchingThePauseOffWhileRunningResumesTheUpload()
        {
            var (session, _) = this.Create(configureTracker: t => t.Incomplete = 0);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 2);
            Assert.Equal(0, session.Snapshot.Uploaded);

            session.UpdateLiveSettings(QuietSettings() with { StopUploadWhenNoLeechers = false });
            await this.TickAsync(session, 2);

            Assert.Equal(2 * 60 * KiB, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task RequestUpdateAnnouncesOnTheNextTick()
        {
            var (session, tracker) = this.Create();
            await session.StartAsync(Ct);

            session.RequestUpdate();
            await this.TickAsync(session, 1);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None], tracker.Announces.Select(a => a.Event));
            Assert.Equal(2, tracker.ScrapeCount);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
        }

        /// <summary>Update now while an announce is on its way sent a second one right after it.</summary>
        [Fact]
        public async Task AnUpdateRequestedWhileOneIsOnItsWayIsThatOne()
        {
            TorrentSession? running = null;
            var (session, tracker) = this.Create(configureTracker: t => t.BeforeAnswer = (_, _) =>
            {
                running!.RequestUpdate();
                return Task.CompletedTask;
            });
            running = session;
            await session.StartAsync(Ct);
            await this.TickAsync(session, 2);
            Assert.Equal([TrackerEvent.Started], tracker.Announces.Select(a => a.Event));

            session.RequestUpdate();
            await this.TickAsync(session, 3);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None], tracker.Announces.Select(a => a.Event));
        }

        [Fact]
        public async Task RegularAnnounceHappensAfterTheInterval()
        {
            // Big enough not to complete meanwhile: the completed announce would start the interval again.
            var settings = QuietSettings() with { IntervalSeconds = 60 };
            var (session, tracker) = this.Create(settings, totalLength: 1_000_000_000, configureTracker: t => t.Interval = 60);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 60);
            Assert.DoesNotContain(tracker.Announces, a => a.Event == TrackerEvent.None);
            Assert.Equal(TimeSpan.Zero, session.Snapshot.NextUpdateIn);

            await this.TickAsync(session, 1);
            Assert.Equal(1, tracker.Announces.Count(a => a.Event == TrackerEvent.None));
            Assert.Equal(TimeSpan.FromSeconds(60), session.Snapshot.NextUpdateIn);
        }

        [Fact]
        public async Task ALateTickCountsAllTheSecondsSinceTheLastOne()
        {
            var (session, _) = this.Create();
            await session.StartAsync(Ct);

            await session.TickAsync(Ct, seconds: 10);

            var stats = session.Snapshot;
            Assert.Equal(10 * 60 * KiB, stats.Uploaded);
            Assert.Equal(10 * 30 * KiB, stats.Downloaded);
            Assert.Equal(60 * KiB, stats.UploadRateBytes);
            Assert.Equal(TimeSpan.FromSeconds(10), stats.TotalRunningTime);
            Assert.Equal(TimeSpan.FromSeconds(1790), stats.NextUpdateIn);
        }

        [Fact]
        public async Task ADownloadThatCompletesInALateTickIsAnnouncedOnceAndSeedsOn()
        {
            var (session, tracker) = this.Create(totalLength: 90 * KiB);
            await session.StartAsync(Ct);

            await session.TickAsync(Ct, seconds: 10);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.Completed], tracker.Announces.Select(a => a.Event));
            Assert.Equal(90 * KiB, tracker.Announces.Last().Values.Downloaded);
            Assert.Equal(TorrentSessionState.Seeding, session.State);
            Assert.Equal(10 * 60 * KiB, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task AStopConditionReachedInALateTickStopsAtThatSecond()
        {
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 4 } };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);

            await session.TickAsync(Ct, seconds: 10);

            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Equal(TimeSpan.FromSeconds(4), session.Snapshot.TotalRunningTime);
        }

        /// <summary>
        /// Ticks do not come while the computer sleeps, so after a night's sleep the update waited for the rest of the
        /// interval although the tracker had dropped the torrent long ago. Real clients go by the clock.
        /// </summary>
        [Fact]
        public async Task AnUpdateThatFellDueWhileTheComputerSleptIsAnnouncedAtOnce()
        {
            var (session, tracker) = this.Create(totalLength: 1_000_000_000);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 100);
            Assert.Single(tracker.Announces);

            this.clock.Advance(TimeSpan.FromHours(8));
            await this.TickAsync(session, 1);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.None], tracker.Announces.Select(a => a.Event));
            Assert.Equal(TimeSpan.FromMinutes(30), session.Snapshot.NextUpdateIn);

            await this.TickAsync(session, 100);
            Assert.Equal(2, tracker.Announces.Count);
        }

        [Fact]
        public async Task AnUpdateThatHasJustFallenDueWhenTheComputerWakesUpIsAnnouncedAtOnce()
        {
            var (session, tracker) = this.Create(totalLength: 1_000_000_000);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 100);

            this.clock.Advance(TimeSpan.FromSeconds(1800 - 100 + 10));
            await this.TickAsync(session, 1);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None], tracker.Announces.Select(a => a.Event));
        }

        /// <summary>A failed announce is tried again within a minute, and that time can pass in a short sleep.</summary>
        [Fact]
        public async Task ARetryThatFellDueWhileTheComputerSleptIsSentAtOnce()
        {
            var (session, tracker) = this.Create(totalLength: 1_000_000_000);
            await session.StartAsync(Ct);
            tracker.AnnounceError = new TrackerException("no route");
            session.RequestUpdate();
            await this.TickAsync(session, 1);
            tracker.AnnounceError = null;
            await this.TickAsync(session, 10);
            Assert.Equal(2, tracker.Announces.Count);

            this.clock.Advance(TimeSpan.FromMinutes(5));
            await this.TickAsync(session, 1);

            Assert.Equal(3, tracker.Announces.Count);
        }

        [Theory]
        [InlineData(20, 480)] // a short sleep: the update is not due yet, but sooner than the seconds counted say
        [InlineData(-300, 1680)] // the clock set back
        public async Task AClockChangeWithinTheIntervalDoesNotAnnounce(int minutes, int secondsLeft)
        {
            var (session, tracker) = this.Create(totalLength: 1_000_000_000);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 60);

            this.clock.Advance(TimeSpan.FromMinutes(minutes));
            await this.TickAsync(session, 60);

            Assert.Single(tracker.Announces);
            Assert.Equal(TimeSpan.FromSeconds(secondsLeft), session.Snapshot.NextUpdateIn);
        }

        [Fact]
        public async Task StopsAfterTheConfiguredSeconds()
        {
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 3 } };
            var (session, tracker) = this.Create(settings);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 2);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
            Assert.Equal(TimeSpan.FromSeconds(1), session.Snapshot.StopAfterRemaining);

            await this.TickAsync(session, 1);
            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Equal(TrackerEvent.Stopped, tracker.Announces.Last().Event);
            Assert.Contains("3 seconds", session.Snapshot.StopReason, StringComparison.Ordinal);
            Assert.Null(session.Snapshot.NextUpdateIn);
        }

        /// <summary>A quarter of a megabyte was called "0 MB".</summary>
        [Fact]
        public async Task TheReasonToStopHasTheDecimalsOfTheLimit()
        {
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.UploadedAboveMb, Value = 0.25 } };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 5);

            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Contains($"{0.25} MB", session.Snapshot.StopReason, StringComparison.Ordinal);
        }

        [Fact]
        public async Task StopsWhenSeedersDropBelowTheLimit()
        {
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.SeedersBelow, Value = 5 } };
            var (session, tracker) = this.Create(settings, configureTracker: t => t.Complete = 2);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Equal(TrackerEvent.Stopped, tracker.Announces.Last().Event);
        }

        [Fact]
        public async Task StopsWhenUploadedExceedsTheLimit()
        {
            var settings = QuietSettings() with
            {
                UploadRateBytes = 2 * 1024 * 1024,
                Stop = new StopCondition { Type = StopConditionType.UploadedAboveMb, Value = 1 },
            };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Contains("uploaded", session.Snapshot.StopReason, StringComparison.Ordinal);
        }

        [Fact]
        public async Task StopsWhenLeecherToSeederRatioIsBelowTheLimit()
        {
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.LeecherSeederRatioBelow, Value = 0.5 } };
            var (session, _) = this.Create(settings, configureTracker: t =>
            {
                t.Complete = 10;
                t.Incomplete = 1;
            });
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(TorrentSessionState.Stopped, session.State);
        }

        [Fact]
        public async Task StopsWhenUploadDownloadRatioReachesTheTarget()
        {
            var settings = QuietSettings() with
            {
                Stop = new StopCondition { Type = StopConditionType.UploadDownloadRatioAtLeast, Value = 2 },
            };
            var (session, tracker) = this.Create(settings, totalLength: 10_000_000);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 3);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
            Assert.Null(session.Snapshot.Ratio);

            await this.TickAsync(session, 1);
            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Equal(2.0, session.Snapshot.Ratio);
            Assert.Contains("upload/download ratio", session.Snapshot.StopReason, StringComparison.Ordinal);
            Assert.Equal(TrackerEvent.Stopped, tracker.Announces.Last().Event);
        }

        [Fact]
        public async Task UploadDownloadRatioStopWorksAtFractionalTarget()
        {
            var settings = QuietSettings() with
            {
                UploadRateBytes = 60 * KiB,
                DownloadRateBytes = 40 * KiB,
                Stop = new StopCondition { Type = StopConditionType.UploadDownloadRatioAtLeast, Value = 1.5 },
            };
            var (session, tracker) = this.Create(settings, totalLength: 10_000_000);
            await session.StartAsync(Ct);

            // 180 against 120 KiB is the target already, but an announce would say 176.
            await this.TickAsync(session, 3);
            Assert.Equal(1.5, session.Snapshot.Ratio);
            Assert.Equal(TorrentSessionState.Downloading, session.State);

            await this.TickAsync(session, 1);
            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Contains("upload/download ratio", session.Snapshot.StopReason, StringComparison.Ordinal);
            Assert.Equal(240 * KiB, tracker.Announces.Last().Values.Uploaded);
            Assert.Equal(160 * KiB, tracker.Announces.Last().Values.Downloaded);
        }

        /// <summary>
        /// A seed downloads nothing in this run, so its ratio is what it uploaded against the size of the torrent, as in
        /// qBittorrent. Without that, stopping at a ratio could never stop a seed.
        /// </summary>
        [Fact]
        public async Task TheRatioOfASeedIsMeasuredAgainstTheSizeOfTheTorrent()
        {
            var settings = QuietSettings() with
            {
                FinishedPercent = 100,
                Stop = new StopCondition { Type = StopConditionType.UploadDownloadRatioAtLeast, Value = 1.5 },
            };
            var (session, tracker) = this.Create(settings, totalLength: 200 * KiB);
            await session.StartAsync(Ct);
            Assert.Equal(0, session.Snapshot.Ratio);

            await this.TickAsync(session, 4);
            Assert.Equal(TorrentSessionState.Seeding, session.State);
            Assert.Equal(1.2, session.Snapshot.Ratio);

            await this.TickAsync(session, 2);
            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.StartsWith("upload/download ratio", session.Snapshot.StopReason, StringComparison.Ordinal);
            var (last, values) = tracker.Announces.Last();
            Assert.Equal(TrackerEvent.Stopped, last);
            Assert.True(values.Uploaded >= 1.5 * 200 * KiB, $"announced {values.Uploaded}");
        }

        [Fact]
        public async Task ADownloadThatHasHardlyBegunHasNoRatio()
        {
            var settings = QuietSettings() with
            {
                FinishedPercent = 50,
                DownloadRateBytes = 1,
                Stop = new StopCondition { Type = StopConditionType.UploadDownloadRatioAtLeast, Value = 1 },
            };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 10);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
            Assert.Null(session.Snapshot.Ratio);
        }

        [Fact]
        public async Task ATorrentWithNoSizeHasNoRatio()
        {
            var (session, _) = this.Create(QuietSettings() with { FinishedPercent = 100 }, totalLength: 0);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Null(session.Snapshot.Ratio);
        }

        [Fact]
        public async Task UploadDownloadRatioStopIgnoresNonPositiveTargets()
        {
            var settings = QuietSettings() with
            {
                Stop = new StopCondition { Type = StopConditionType.UploadDownloadRatioAtLeast, Value = 0 },
            };
            var (session, _) = this.Create(settings, totalLength: 10_000_000);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 10);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
        }

        [Fact]
        public async Task TrackerFailureStopsWithErrorUnlessIgnored()
        {
            var (session, tracker) = this.Create(configureTracker: t => t.FailureReason = "torrent not registered");
            await session.StartAsync(Ct);

            Assert.Equal(TorrentSessionState.Error, session.State);
            Assert.Contains("torrent not registered", session.Snapshot.StopReason, StringComparison.Ordinal);
            Assert.Equal([TrackerEvent.Started], tracker.Announces.Select(a => a.Event)); // refused, so there is nothing to take back

            var ignoring = QuietSettings() with { IgnoreFailureReason = true };
            var (session2, _) = this.Create(ignoring, configureTracker: t => t.FailureReason = "torrent not registered");
            await session2.StartAsync(Ct);
            Assert.Equal(TorrentSessionState.Downloading, session2.State);
        }

        [Fact]
        public async Task NoScrapeFollowsAnAnnounceTheTrackerRefused()
        {
            var (session, tracker) = this.Create(QuietSettings() with { IgnoreFailureReason = true }, configureTracker: t => t.FailureReason = "torrent not registered");
            await session.StartAsync(Ct);

            session.RequestUpdate();
            await this.TickAsync(session, 1);

            Assert.Equal(2, tracker.Announces.Count);
            Assert.Equal(0, tracker.ScrapeCount);
        }

        [Fact]
        public async Task ATrackerWarningIsLoggedAndTheTorrentKeepsRunning()
        {
            var logs = new List<LogEntry>();
            var (session, _) = this.Create(configureTracker: t => t.WarningMessage = "There is a minimum announce time of 300 seconds");
            session.LogEmitted += (_, e) => logs.Add(e);

            await session.StartAsync(Ct);
            await this.TickAsync(session, 1);

            var warning = Assert.Single(logs, l => l.Level == LogLevel.Warning);
            Assert.Equal("Tracker warning: There is a minimum announce time of 300 seconds", warning.Text);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
            Assert.Equal(60 * KiB, session.Snapshot.Uploaded);
        }

        [Fact]
        public async Task NoConnectionKeepsTheSessionRunningAndCountersFrozenUntilTheFirstReply()
        {
            var (session, tracker) = this.Create(configureTracker: t => t.AnnounceError = new TrackerException("connection refused"));
            await session.StartAsync(Ct);

            Assert.Equal(TorrentSessionState.Downloading, session.State);
            await this.TickAsync(session, 2);
            Assert.Equal(0, session.Snapshot.Uploaded);

            // Nothing grows, so no speed is shown either.
            Assert.Equal(0, session.Snapshot.UploadRateBytes);
            Assert.Equal(0, session.Snapshot.DownloadRateBytes);

            tracker.AnnounceError = null;
            session.RequestUpdate();
            await this.TickAsync(session, 1);
            await this.TickAsync(session, 1);

            Assert.Equal(60 * KiB, session.Snapshot.Uploaded);
            Assert.Equal(60 * KiB, session.Snapshot.UploadRateBytes);
            Assert.Equal(30 * KiB, session.Snapshot.DownloadRateBytes);
        }

        [Fact]
        public async Task NoConnectionRetriesWithinAMinuteInsteadOfWaitingTheFullInterval()
        {
            var (session, tracker) = this.Create(configureTracker: t => t.AnnounceError = new TrackerException("timed out"));
            await session.StartAsync(Ct);

            Assert.Equal(TimeSpan.FromSeconds(TorrentSession.RetryDelaySeconds), session.Snapshot.NextUpdateIn);

            // Once the tracker answers, the retry announce happens on its own and the counters start moving. The
            // tracker never got the started announce, so the retry is one.
            tracker.AnnounceError = null;
            await this.TickAsync(session, TorrentSession.RetryDelaySeconds + 1);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.Started], tracker.Announces.Select(a => a.Event));
            await this.TickAsync(session, 1);
            Assert.True(session.Snapshot.Uploaded > 0);

            session.RequestUpdate();
            await this.TickAsync(session, 1);
            Assert.Equal(TrackerEvent.None, tracker.Announces.Last().Event);
        }

        [Fact]
        public async Task TheWaitForATrackerBehindAnErrorPageGetsAsLongAsTheLongestInterval()
        {
            var page = new TrackerExchange { Timestamp = DateTimeOffset.UnixEpoch, Kind = "started", RequestUrl = "http://t", ResponseHeaders = "HTTP/1.1 200 OK" };
            var (session, _) = this.Create(QuietSettings() with { IntervalSeconds = 86_400 }, configureTracker: t => t.AnnounceError = new TrackerException("parked") { Exchange = page });
            await session.StartAsync(Ct);

            for (var i = 0; i < 40; i++)
            {
                session.RequestUpdate();
                await this.TickAsync(session, 1);
            }

            Assert.Equal(TimeSpan.FromHours(24), session.Snapshot.NextUpdateIn);
        }

        /// <summary>An error page can stay for good, so the wait for a tracker behind it doubles, up to the interval.</summary>
        [Fact]
        public async Task WaitsLongerEveryTimeSomethingElseAnswersInTheTrackersPlace()
        {
            var page = new TrackerExchange { Timestamp = DateTimeOffset.UnixEpoch, Kind = "started", RequestUrl = "http://t", ResponseHeaders = "HTTP/1.1 502 Bad Gateway" };
            var settings = QuietSettings() with { IntervalSeconds = 300 };
            var (session, tracker) = this.Create(settings, configureTracker: t => t.AnnounceError = new TrackerException("502") { Exchange = page });
            var exchanges = new List<TrackerExchange>();
            session.TrackerExchangeCompleted += (_, exchange) => exchanges.Add(exchange);

            await session.StartAsync(Ct);
            var waits = new List<int>();
            for (var i = 0; i < 4; i++)
            {
                waits.Add((int)session.Snapshot.NextUpdateIn!.Value.TotalSeconds);
                await this.TickAsync(session, waits[i] + 1);
            }

            Assert.Equal([60, 120, 240, 300], waits);
            Assert.Equal(5, exchanges.Count); // all of them are in the Tracker tab
            Assert.All(exchanges, exchange => Assert.Same(page, exchange));

            // A tracker that answers, or cannot be reached at all, starts from a minute again.
            tracker.AnnounceError = new TrackerException("no connection");
            session.RequestUpdate();
            await this.TickAsync(session, 1);
            Assert.Equal(TimeSpan.FromSeconds(60), session.Snapshot.NextUpdateIn);
        }

        [Fact]
        public async Task ACompletedAnnounceThatGotNoAnswerIsSentAgain()
        {
            var settings = QuietSettings() with { IntervalSeconds = 1800, DownloadRateBytes = 10_000 };
            var (session, tracker) = this.Create(settings, totalLength: 500_000);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 49);

            tracker.AnnounceError = new TrackerException("timed out");
            await this.TickAsync(session, 1);
            tracker.AnnounceError = null;
            Assert.Equal(TrackerEvent.Completed, tracker.Announces.Last().Event);
            Assert.True(session.Snapshot.NextUpdateIn <= TimeSpan.FromSeconds(TorrentSession.RetryDelaySeconds));

            // The retry a minute later says completed again; once the tracker has it, updates carry no event.
            await this.TickAsync(session, TorrentSession.RetryDelaySeconds + 1);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.Completed, TrackerEvent.Completed], tracker.Announces.Select(a => a.Event));
            Assert.Equal(0, tracker.Announces.Last().Values.Left);
            Assert.Equal(500_000, tracker.Announces.Last().Values.Downloaded);

            session.RequestUpdate();
            await this.TickAsync(session, 1);
            Assert.Equal(TrackerEvent.None, tracker.Announces.Last().Event);
            Assert.Equal(TorrentSessionState.Seeding, session.State);
        }

        [Fact]
        public async Task ACompletedAnnounceTheTrackerRefusedIsSentAgain()
        {
            var settings = QuietSettings() with { IntervalSeconds = 60, DownloadRateBytes = 10_000 };
            var (session, tracker) = this.Create(settings, totalLength: 500_000, configureTracker: t => t.Interval = 60);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 49);

            tracker.FailureReason = "try again later";
            await this.TickAsync(session, 1);
            tracker.FailureReason = null;
            Assert.Equal(TrackerEvent.Completed, tracker.Announces.Last().Event);
            Assert.Equal(TorrentSessionState.Seeding, session.State);

            await this.TickAsync(session, 61);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.Completed, TrackerEvent.Completed], tracker.Announces.Select(a => a.Event));

            await this.TickAsync(session, 61);
            Assert.Equal(TrackerEvent.None, tracker.Announces.Last().Event);
        }

        [Fact]
        public async Task ATorrentThatStartsCompleteNeverSaysCompleted()
        {
            var settings = QuietSettings() with { FinishedPercent = 100 };
            var (session, tracker) = this.Create(settings);
            await session.StartAsync(Ct);

            session.RequestUpdate();
            await this.TickAsync(session, 1);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None], tracker.Announces.Select(a => a.Event));
        }

        [Fact]
        public async Task StopAsyncSendsTheStoppedAnnounce()
        {
            var (session, tracker) = this.Create();
            var log = new List<string>();
            session.LogEmitted += (_, entry) => log.Add(entry.Text);
            await session.StartAsync(Ct);

            await session.StopAsync();

            Assert.Equal(TrackerEvent.Stopped, tracker.Announces.Last().Event);
            Assert.Contains("Announcing stopped event to tracker", log);
            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Null(session.Snapshot.NextUpdateIn);
        }

        [Fact]
        public async Task AStoppedTorrentShowsNoSpeed()
        {
            var (session, _) = this.Create();
            await session.StartAsync(Ct);
            await this.TickAsync(session, 1);
            Assert.Equal(60 * KiB, session.Snapshot.UploadRateBytes);
            Assert.Equal(30 * KiB, session.Snapshot.DownloadRateBytes);

            await session.StopAsync();

            Assert.Equal(0, session.Snapshot.UploadRateBytes);
            Assert.Equal(0, session.Snapshot.DownloadRateBytes);
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task ATorrentThatStoppedOnItsOwnShowsNoSpeed(bool trackerError)
        {
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 3 } };
            var (session, tracker) = this.Create(settings);
            await session.StartAsync(Ct);
            await this.TickAsync(session, 1);

            if (trackerError)
            {
                tracker.FailureReason = "torrent not registered";
                session.RequestUpdate();
            }

            await this.TickAsync(session, 2);

            Assert.Equal(trackerError ? TorrentSessionState.Error : TorrentSessionState.Stopped, session.State);
            Assert.Equal(0, session.Snapshot.UploadRateBytes);
            Assert.Equal(0, session.Snapshot.DownloadRateBytes);
        }

        [Fact]
        public async Task ListenerIsNotOpenedWhenAProxyIsConfigured()
        {
            var settings = QuietSettings() with
            {
                UseTcpListener = true,
                Proxy = new ProxySettings { Type = ProxyType.Socks5, Host = "127.0.0.1", Port = 1080 },
            };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);

            Assert.False(session.IsListening);
        }

        [Theory]
        [InlineData("70000")] // used to end the torrent with an "unexpected error"
        [InlineData("0")] // would listen on a random port
        [InlineData("-1")]
        [InlineData("abc")]
        public async Task ACustomPortThatIsNoPortIsNotListenedOn(string port)
        {
            var (session, _) = this.Create(QuietSettings() with { UseTcpListener = true }, identity: Identity(port));

            await session.StartAsync(Ct);

            Assert.False(session.IsListening);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
        }

        [Fact]
        public async Task ListenerIsOpenedForDirectConnectionsAndClosedOnStop()
        {
            var port = TestPorts.Next();
            var settings = QuietSettings() with { UseTcpListener = true };
            var (session, _) = this.Create(settings, identity: Identity(port.ToString()));

            await session.StartAsync(Ct);
            Assert.True(session.IsListening);

            await session.StopAsync();
            Assert.False(session.IsListening);
        }

        /// <summary>The option worked only for the next start: peers were answered until the torrent stopped.</summary>
        [Fact]
        public async Task TheListenerFollowsTheSettingsOfARunningTorrent()
        {
            var settings = QuietSettings() with { UseTcpListener = true };
            var (session, _) = this.Create(settings, identity: Identity(TestPorts.Next().ToString()), totalLength: 1_000_000_000);
            await session.StartAsync(Ct);
            Assert.True(session.IsListening);

            session.UpdateLiveSettings(settings with { UseTcpListener = false });
            await this.TickAsync(session, 1);
            Assert.False(session.IsListening);

            session.UpdateLiveSettings(settings);
            await this.TickAsync(session, 1);
            Assert.True(session.IsListening);

            // The tracker gives the peers the address of the proxy from now on.
            session.UpdateLiveSettings(settings with { Proxy = new ProxySettings { Type = ProxyType.Socks5, Host = "127.0.0.1", Port = 1080 } });
            await this.TickAsync(session, 1);
            Assert.False(session.IsListening);

            await session.StopAsync();
        }

        /// <summary>
        /// A real client listens on one port for all of its torrents (issue #56). Each torrent used to open its own
        /// listener, so every torrent after the first on a port could not listen at all and looked unconnectable.
        /// </summary>
        [Fact]
        public async Task TorrentsAnnouncedWithTheSamePortAllListenOnIt()
        {
            var pool = new PeerListenerPool();
            var port = TestPorts.Next().ToString();
            var settings = QuietSettings() with { UseTcpListener = true };
            var (first, _) = this.Create(settings, identity: Identity(port), listeners: pool);
            var (second, _) = this.Create(settings, identity: Identity(port), listeners: pool, infoHash: [.. Enumerable.Range(100, 20).Select(i => (byte)i)]);

            await first.StartAsync(Ct);
            await second.StartAsync(Ct);
            Assert.True(first.IsListening);
            Assert.True(second.IsListening);

            await first.StopAsync();
            Assert.False(first.IsListening);
            Assert.True(second.IsListening);
            await second.StopAsync();
        }

        [Fact]
        public async Task NextUpdateRandomSpeedsApplyBeforeTheAnnounce()
        {
            var settings = QuietSettings() with { NextUpdateRandomUpload = true, NextUpdateUploadMinKb = 10, NextUpdateUploadMaxKb = 50 };

            // A quarter of the way from 10 to 50 kB.
            var (session, _) = this.Create(settings, random: new ScriptedRandomSource(doubles: [0.25]));
            await session.StartAsync(Ct);

            session.RequestUpdate();
            await this.TickAsync(session, 1);
            Assert.Equal(60 * KiB, session.Snapshot.UploadRateBytes); // this second still ran at the old speed
            await this.TickAsync(session, 1);

            Assert.Equal(20 * KiB, session.Snapshot.UploadRateBytes);
            Assert.Equal((60 + 20) * KiB, session.Snapshot.Uploaded);
        }

        /// <summary>Applying any change to a running torrent used to put it back to the speeds typed in.</summary>
        [Fact]
        public async Task ASpeedDrawnAtAnUpdateStaysWhenSomethingElseChanges()
        {
            var settings = QuietSettings() with
            {
                NextUpdateRandomUpload = true,
                NextUpdateUploadMinKb = 200,
                NextUpdateUploadMaxKb = 200,
                NextUpdateRandomDownload = true,
                NextUpdateDownloadMinKb = 300,
                NextUpdateDownloadMaxKb = 300,
            };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);
            session.RequestUpdate();
            await this.TickAsync(session, 2);
            Assert.Equal((200 * KiB, 300 * KiB), (session.Snapshot.UploadRateBytes, session.Snapshot.DownloadRateBytes));

            session.UpdateLiveSettings(settings = settings with { RequestScrape = !settings.RequestScrape });
            await this.TickAsync(session, 1);
            Assert.Equal((200 * KiB, 300 * KiB), (session.Snapshot.UploadRateBytes, session.Snapshot.DownloadRateBytes));

            session.UpdateLiveSettings(settings = settings with { UploadRateBytes = 7 * KiB });
            await this.TickAsync(session, 1);
            Assert.Equal((7 * KiB, 300 * KiB), (session.Snapshot.UploadRateBytes, session.Snapshot.DownloadRateBytes));

            session.UpdateLiveSettings(settings with { NextUpdateRandomDownload = false });
            await this.TickAsync(session, 1);
            Assert.Equal((7 * KiB, settings.DownloadRateBytes), (session.Snapshot.UploadRateBytes, session.Snapshot.DownloadRateBytes));
        }

        /// <summary>"Set upload speed for all" with the speed that is in the settings already.</summary>
        [Fact]
        public async Task ASpeedTheUserSetsReplacesTheDrawnOneAlsoWhenItIsTheOneFromBefore()
        {
            var settings = QuietSettings() with
            {
                NextUpdateRandomUpload = true,
                NextUpdateUploadMinKb = 200,
                NextUpdateUploadMaxKb = 200,
                NextUpdateRandomDownload = true,
                NextUpdateDownloadMinKb = 300,
                NextUpdateDownloadMaxKb = 300,
            };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);
            session.RequestUpdate();
            await this.TickAsync(session, 2);

            session.UpdateLiveSettings(settings, setsUpload: true);
            await this.TickAsync(session, 1);
            Assert.Equal((settings.UploadRateBytes, 300 * KiB), (session.Snapshot.UploadRateBytes, session.Snapshot.DownloadRateBytes));

            session.UpdateLiveSettings(settings, setsDownload: true);
            await this.TickAsync(session, 1);
            Assert.Equal((settings.UploadRateBytes, settings.DownloadRateBytes), (session.Snapshot.UploadRateBytes, session.Snapshot.DownloadRateBytes));
        }

        [Fact]
        public async Task ChangingTheSettingsOfAStoppedTorrentSaysNothingAboutItsUpload()
        {
            var settings = QuietSettings() with { StopUploadWhenNoLeechers = true };
            var (session, _) = this.Create(settings, configureTracker: t => t.Incomplete = 0);
            var logs = new List<LogEntry>();
            session.LogEmitted += (_, e) => logs.Add(e);
            await session.StartAsync(Ct);
            Assert.Contains(logs, l => l.Text.Contains("upload paused", StringComparison.Ordinal));
            await session.StopAsync();
            logs.Clear();

            session.UpdateLiveSettings(settings with { StopUploadWhenNoLeechers = false });
            session.UpdateLiveSettings(settings);

            Assert.Empty(logs);
        }

        [Fact]
        public async Task UpdateLiveSettingsChangesTheRatesImmediately()
        {
            var (session, _) = this.Create();
            await session.StartAsync(Ct);

            session.UpdateLiveSettings(QuietSettings() with { UploadRateBytes = 1024, DownloadRateBytes = 0 });
            await this.TickAsync(session, 1);

            Assert.Equal(1024, session.Snapshot.Uploaded);
            Assert.Equal(0, session.Snapshot.Downloaded);
        }

        [Fact]
        public async Task EmitsLogLinesAndTrackerExchanges()
        {
            var logs = new List<LogEntry>();
            var exchanges = new List<TrackerExchange>();
            var (session, _) = this.Create();
            session.LogEmitted += (_, e) => logs.Add(e);
            session.TrackerExchangeCompleted += (_, e) => exchanges.Add(e);

            await session.StartAsync(Ct);

            Assert.Contains(logs, l => l.Text.Contains("started event", StringComparison.Ordinal));
            Assert.Equal(2, exchanges.Count); // announce + scrape
            Assert.Equal("started", exchanges[0].Kind);
            Assert.Equal("scrape", exchanges[1].Kind);
        }

        [Fact]
        public async Task RatioBecomesAvailableAfter100KbDownloaded()
        {
            var settings = QuietSettings() with { UploadRateBytes = 200 * KiB, DownloadRateBytes = 100 * KiB };
            var (session, _) = this.Create(settings);
            await session.StartAsync(Ct);

            await this.TickAsync(session, 1);

            Assert.Equal(2.0, session.Snapshot.Ratio);
        }

        [Theory]
        [InlineData("udp://tracker.test:1337/announce", "udp://")]
        [InlineData("", "no tracker URL")]
        [InlineData("tracker.test/announce", "not a valid tracker URL")]
        public async Task AnUnsupportedTrackerUrlEndsInErrorWithoutAnyAnnounce(string trackerUrl, string expectedReason)
        {
            var tracker = new FakeTrackerClient();
            var descriptor = new TorrentDescriptor { InfoHash = InfoHash, TotalLength = 1000, TrackerUrl = trackerUrl };
            var session = new TorrentSession(descriptor, Profile, Identity(), QuietSettings(), tracker, new FakeLocalIpProvider(), new ScriptedRandomSource(), new FakeClock());

            await session.StartAsync(Ct);

            Assert.Equal(TorrentSessionState.Error, session.State);
            Assert.Contains(expectedReason, session.Snapshot.StopReason, StringComparison.Ordinal);
            Assert.Empty(tracker.Announces); // neither started nor stopped: there is nothing to talk to
            Assert.Equal(0, tracker.ScrapeCount);
        }

        [Fact]
        public async Task AnUnexpectedTrackerFailureEndsInErrorInsteadOfKillingTheRunLoop()
        {
            // Only TrackerException is expected from a tracker client; anything else used to fault the background
            // task silently, leaving the session "Starting" forever and rethrowing from StopAsync.
            var (session, tracker) = this.Create(configureTracker: t => t.AnnounceError = new InvalidOperationException("boom"));

            session.Start();
            await WaitUntilAsync(() => session.State == TorrentSessionState.Error, TimeSpan.FromMinutes(1));
            await session.StopAsync();

            Assert.Equal(TorrentSessionState.Error, session.State);
            Assert.Contains("boom", session.Snapshot.StopReason, StringComparison.Ordinal);
            Assert.Equal([TrackerEvent.Started], tracker.Announces.Select(a => a.Event));
        }

        /// <summary>
        /// libtorrent says stopped only to a tracker that took its started (start_sent). Announcing it to a tracker that
        /// never answered kept the torrent, and the program when it closes, waiting for one more answer that never comes.
        /// </summary>
        [Fact]
        public async Task ATrackerThatNeverTookTheStartedAnnounceGetsNoStopped()
        {
            var (session, tracker) = this.Create(configureTracker: t => t.AnnounceError = new TrackerException("timed out"));
            await session.StartAsync(Ct);
            await this.TickAsync(session, 2);

            await session.StopAsync();

            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Equal([TrackerEvent.Started], tracker.Announces.Select(a => a.Event));
        }

        [Fact]
        public async Task ATrackerThatTookTheStartedAnnounceAndThenFailsStillGetsTheStopped()
        {
            var (session, tracker) = this.Create();
            await session.StartAsync(Ct);

            tracker.FailureReason = "torrent not registered";
            session.RequestUpdate();
            await this.TickAsync(session, 1);

            Assert.Equal(TorrentSessionState.Error, session.State);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.None, TrackerEvent.Stopped], tracker.Announces.Select(a => a.Event));
        }

        /// <summary>
        /// Stop, or closing the program, while the stopped announce of a stop condition is on its way: it used to be
        /// cancelled with the run loop, so the tracker kept listing the torrent.
        /// </summary>
        [Fact]
        public async Task StoppingByHandDoesNotCancelTheStoppedAnnounceOnItsWay()
        {
            var stoppedAsked = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var trackerAnswers = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancelled = false;
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 1 } };
            var logs = new List<LogEntry>();
            var (session, _) = this.Create(settings, configureTracker: t => t.BeforeAnswer = async (trackerEvent, token) =>
            {
                if (trackerEvent == TrackerEvent.Stopped)
                {
                    stoppedAsked.SetResult();
                    await trackerAnswers.Task.WaitAsync(TimeSpan.FromMinutes(1), CancellationToken.None);
                    cancelled = token.IsCancellationRequested;
                }
            });
            session.LogEmitted += (_, e) => logs.Add(e);
            session.Start();
            await stoppedAsked.Task.WaitAsync(TimeSpan.FromMinutes(1), Ct);

            var stopping = session.StopAsync();
            trackerAnswers.SetResult();
            await stopping;

            Assert.False(cancelled);
            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.DoesNotContain(logs, l => l.Level == LogLevel.Warning);
        }

        /// <summary>Two stops overlap (Stop, then Remove), and the torrent is started again as soon as the first is through.</summary>
        [Fact]
        public async Task AStopThatOverlapsAnotherLeavesTheNextRunAlone()
        {
            var (session, tracker) = this.Create();
            session.Start();
            await WaitUntilAsync(() => session.State == TorrentSessionState.Downloading, TimeSpan.FromMinutes(1));

            await Task.WhenAll(session.StopAsync(), session.StopAsync());
            Assert.Equal(1, tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped));

            session.Start();
            await WaitUntilAsync(() => session.State == TorrentSessionState.Downloading, TimeSpan.FromMinutes(1));
            await session.StopAsync();

            Assert.Equal(TorrentSessionState.Stopped, session.State);
            Assert.Equal(2, tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped));
        }

        [Fact]
        public async Task IsStartingFromTheMomentItIsStarted()
        {
            var release = new TaskCompletionSource();
            var (session, _) = this.Create(QuietSettings(), configureTracker: t => t.BeforeAnswer = (_, _) => release.Task);

            for (var run = 1; run <= 2; run++)
            {
                session.Start();
                var stats = session.Snapshot;
                Assert.Equal(TorrentSessionState.Starting, stats.State);
                Assert.Equal(0, stats.FinishedPercent);
                Assert.Equal(session.Descriptor.TotalLength, stats.Left);

                release.TrySetResult();
                await WaitUntilAsync(() => session.State == TorrentSessionState.Downloading, TimeSpan.FromMinutes(1));
                await this.TickAsync(session, 2);
                await session.StopAsync();
                release = new TaskCompletionSource();
            }
        }

        [Fact]
        public async Task CanBeStartedAgainAfterStoppingOnItsOwn()
        {
            var settings = QuietSettings() with { Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 1 } };
            var (session, tracker) = this.Create(settings);

            session.Start();
            await WaitUntilAsync(() => session.State == TorrentSessionState.Stopped, TimeSpan.FromMinutes(1));

            session.Start();
            await WaitUntilAsync(() => tracker.Announces.Count(a => a.Event == TrackerEvent.Started) == 2, TimeSpan.FromMinutes(1));
            await WaitUntilAsync(() => session.State == TorrentSessionState.Stopped, TimeSpan.FromMinutes(1));
            await session.StopAsync();

            Assert.Equal(2, tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped));
        }

        /// <summary>
        /// uTorrent makes up a new tracker key every ten minutes, so a long run has to do the same; announcing
        /// one key for hours is exactly the kind of thing a tracker can notice.
        /// </summary>
        [Fact]
        public async Task TheKeyRollsWhileRunningForClientsThatDoThat()
        {
            var settings = QuietSettings() with { IntervalSeconds = 60 };
            var (session, tracker) = this.Create(
                settings,
                configureTracker: t => t.Interval = 60,
                identity: Identity() with { Source = ClientIdentitySource.Generated });

            await session.StartAsync(Ct);

            // Eleven minutes of announces, one a minute.
            await this.TickAsync(session, 11 * 60);

            var keys = tracker.Announces.Select(a => a.Values.Key).ToList();
            Assert.Equal("KEY12345", keys[0]);
            Assert.True(keys.Distinct(StringComparer.Ordinal).Count() > 1, "the key never changed");

            // Whatever it rolls to still has to look like the profile's key: eight upper-case hex digits.
            // The first one is the fixture's, so only the generated ones are checked.
            var rolled = keys.Where(k => k != "KEY12345").ToList();
            Assert.NotEmpty(rolled);
            Assert.All(rolled, k => Assert.Equal(8, k.Length));
            Assert.All(rolled, k => Assert.All(k, c => Assert.Contains(c, "0123456789ABCDEF")));

            // The peer id and port belong to the session and must not move with it.
            Assert.All(tracker.Announces, a => Assert.Equal("-UT3320-abcdefghijkl", a.Values.PeerId));
            Assert.All(tracker.Announces, a => Assert.Equal("50000", a.Values.Port));
        }

        /// <summary>The General tab shows the snapshot's key, so it has to follow the roll.</summary>
        [Fact]
        public async Task TheSnapshotCarriesTheKeyInUse()
        {
            var settings = QuietSettings() with { IntervalSeconds = 60 };
            var (session, tracker) = this.Create(
                settings,
                configureTracker: t => t.Interval = 60,
                identity: Identity() with { Source = ClientIdentitySource.Generated });

            await session.StartAsync(Ct);
            Assert.Equal("KEY12345", session.Snapshot.Key);

            await this.TickAsync(session, 11 * 60);

            var last = tracker.Announces.Last().Values.Key;
            Assert.NotEqual("KEY12345", last);
            Assert.Equal(last, session.Snapshot.Key);
        }

        [Theory]
        [InlineData(ClientIdentitySource.Custom)]
        [InlineData(ClientIdentitySource.CopiedFromProcess)]
        public async Task AKeyTheUserChoseOrWeReadFromTheClientIsNeverRolled(ClientIdentitySource source)
        {
            var settings = QuietSettings() with { IntervalSeconds = 60 };
            var (session, tracker) = this.Create(
                settings,
                configureTracker: t => t.Interval = 60,
                identity: Identity() with { Source = source });

            await session.StartAsync(Ct);
            await this.TickAsync(session, 11 * 60);

            Assert.All(tracker.Announces, a => Assert.Equal("KEY12345", a.Values.Key));
        }

        [Theory]
        [InlineData(0, "75")]
        [InlineData(100, "37")]
        public async Task VuzeAsksForFewerPeersOnceItSeeds(double finishedPercent, string expected)
        {
            var vuze = ClientProfileCatalog.Load().GetByName("Vuze 5.7.6.0");
            var settings = QuietSettings() with { FinishedPercent = finishedPercent };
            var (session, tracker) = this.Create(settings, identity: Identity() with { NumWant = "75" }, profile: vuze);

            await session.StartAsync(Ct);

            Assert.Equal(expected, Assert.Single(tracker.Announces).Values.NumWant);
            Assert.Equal(expected, session.Snapshot.NumWant);
        }

        [Fact]
        public async Task ANumWantTheUserChoseIsKeptWhileSeeding()
        {
            var vuze = ClientProfileCatalog.Load().GetByName("Vuze 5.7.6.0");
            var settings = QuietSettings() with { FinishedPercent = 100 };
            var (session, tracker) = this.Create(settings, identity: Identity() with { NumWant = "50" }, profile: vuze);

            await session.StartAsync(Ct);

            Assert.Equal("50", Assert.Single(tracker.Announces).Values.NumWant);
        }

        private static ClientIdentity Identity(string port = "50000") => new()
        {
            PeerId = "-UT3320-abcdefghijkl",
            Key = "KEY12345",
            Port = port,
            NumWant = "200",
        };

        private static TorrentSettings QuietSettings() => new()
        {
            UploadRateBytes = 60 * KiB,
            DownloadRateBytes = 30 * KiB,
            UploadRandomEnabled = false,
            DownloadRandomEnabled = false,
            UseTcpListener = false,
            RequestScrape = true,
        };

        private static async Task WaitUntilAsync(Func<bool> condition, TimeSpan timeout)
        {
            var deadline = DateTime.UtcNow + timeout;
            while (!condition())
            {
                if (DateTime.UtcNow > deadline)
                {
                    throw new TimeoutException("The condition was not met in time.");
                }

                await Task.Delay(50, Ct);
            }
        }

        private (TorrentSession Session, FakeTrackerClient Tracker) Create(
            TorrentSettings? settings = null,
            long totalLength = 1_000_000,
            IRandomSource? random = null,
            Action<FakeTrackerClient>? configureTracker = null,
            ClientIdentity? identity = null,
            ClientProfile? profile = null,
            PeerListenerPool? listeners = null,
            byte[]? infoHash = null)
        {
            var tracker = new FakeTrackerClient();
            configureTracker?.Invoke(tracker);
            var descriptor = new TorrentDescriptor
            {
                InfoHash = infoHash ?? InfoHash,
                TotalLength = totalLength,
                TrackerUrl = "http://tracker.test/announce",
                Name = "test.iso",
            };
            var session = new TorrentSession(
                descriptor,
                profile ?? Profile,
                identity ?? Identity(),
                settings ?? QuietSettings(),
                tracker,
                this.localIp,
                random ?? new ScriptedRandomSource(),
                this.clock,
                listeners);
            return (session, tracker);
        }

        /// <summary>Lets this many seconds pass, one tick each.</summary>
        private async Task TickAsync(TorrentSession session, int times)
        {
            for (var i = 0; i < times; i++)
            {
                this.clock.Advance(TimeSpan.FromSeconds(1));
                await session.TickAsync(Ct);
            }
        }
    }
}
