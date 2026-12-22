namespace RatioMaster.Core.Tests.Sessions
{
    using System.Globalization;

    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Logging;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tracker;

    /// <summary>
    /// The background loop, which counts the seconds and talks to the tracker side by side. The tests let the seconds pass;
    /// <see cref="TorrentSessionTests"/> drives the ticks by hand instead.
    /// </summary>
    public class TorrentSessionRunLoopTests
    {
        private const long KiB = 1024;

        /// <summary>Whole announce units a second (16 KiB up), so that no announce rounds the totals.</summary>
        private const long Up = 64 * KiB;
        private const long Down = 32 * KiB;

        private readonly FakeTimeProvider time = new();
        private readonly FakeTrackerClient tracker = new();

        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task TheCountersGoOnWhileTheTrackerIsWaitedFor()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var session = await this.StartAsync(Settings());
            await this.PassAsync(session, 5);

            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 45);

            var waiting = session.Snapshot;
            Assert.Equal(TorrentSessionState.Updating, waiting.State);
            Assert.Equal(TimeSpan.FromSeconds(51), waiting.TotalRunningTime);
            Assert.Equal(51 * Up, waiting.Uploaded);
            Assert.Equal(51 * Down, waiting.Downloaded);

            // The interval counts from the answer, a retry included.
            Assert.Equal(TimeSpan.FromSeconds(1800), waiting.NextUpdateIn);
            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Downloading);
            await this.PassAsync(session, 2);
            Assert.Equal(TimeSpan.FromSeconds(1798), session.Snapshot.NextUpdateIn);
            await session.StopAsync();
        }

        /// <summary>The seconds were counted once the answer was there, all of them at the speed set last.</summary>
        [Fact]
        public async Task ASpeedChangedWhileTheTrackerIsWaitedForCountsFromThenOn()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var session = await this.StartAsync(Settings());
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 29);

            session.UpdateLiveSettings(Settings() with { UploadRateBytes = 1024 * KiB });
            await this.PassAsync(session, 1);
            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Downloading);
            await this.PassAsync(session, 1);

            Assert.Equal((30 * Up) + (2 * 1024 * KiB), session.Snapshot.Uploaded);
            await session.StopAsync();
        }

        [Fact]
        public async Task LeechersATrackerTellsOfLateAreUploadedToFromThenOn()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            this.tracker.Incomplete = 0;
            var session = await this.StartAsync(Settings());
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 30);

            this.tracker.Incomplete = 5;
            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Downloading);
            Assert.Equal(0, session.Snapshot.Uploaded);

            await this.PassAsync(session, 2);
            Assert.Equal(2 * Up, session.Snapshot.Uploaded);
            await session.StopAsync();
        }

        [Fact]
        public async Task StoppingByHandAnnouncesWhatWasCountedWhileTheTrackerWasWaitedFor()
        {
            this.HoldBack(TrackerEvent.None);
            var session = await this.StartAsync(Settings());
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 40);

            await session.StopAsync();

            var (last, values) = this.tracker.Announces[^1];
            Assert.Equal(TrackerEvent.Stopped, last);
            Assert.Equal(41 * Up, values.Uploaded);
            Assert.Equal(41 * Down, values.Downloaded);
            Assert.Equal(TorrentSessionState.Stopped, session.State);
        }

        [Fact]
        public async Task AStopConditionIsMetWhileTheTrackerIsWaitedFor()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var states = new List<TorrentSessionState>();
            var session = await this.StartAsync(Settings() with { Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 10 } }, states);
            await this.PassAsync(session, 5);
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 4);

            // The stopped announce waits for the one on its way: the tracker is to get it last.
            await UntilAsync(() => session.State == TorrentSessionState.Stopping);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.None], this.tracker.Announces.Select(a => a.Event));
            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Stopped);
            await session.StopAsync();

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None, TrackerEvent.Stopped], this.tracker.Announces.Select(a => a.Event));
            Assert.Equal(TimeSpan.FromSeconds(10), session.Snapshot.TotalRunningTime);
            Assert.Equal(10 * Up, this.tracker.Announces[^1].Values.Uploaded);
            Assert.Equal([TorrentSessionState.Starting, TorrentSessionState.Downloading, TorrentSessionState.Updating, TorrentSessionState.Stopping, TorrentSessionState.Stopped], states);
        }

        [Fact]
        public async Task ADownloadThatCompletesWhileTheTrackerIsWaitedForIsAnnouncedAfterTheAnswer()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var session = await this.StartAsync(Settings(), totalLength: 10 * Down);
            await this.PassAsync(session, 5);
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 14);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.None], this.tracker.Announces.Select(a => a.Event));
            Assert.Equal(100, session.Snapshot.FinishedPercent);

            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Seeding);
            await this.PassAsync(session, 3);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None, TrackerEvent.Completed], this.tracker.Announces.Select(a => a.Event));
            var completed = this.tracker.Announces[^1].Values;
            Assert.Equal(0, completed.Left);
            Assert.Equal(10 * Down, completed.Downloaded);
            Assert.Equal(21 * Up, completed.Uploaded);
            await session.StopAsync();
        }

        /// <summary>The settings can be edited as soon as the torrent is stopping, and are for the next start then.</summary>
        [Fact]
        public async Task TheStoppedAnnounceGoesThroughTheProxyTheTorrentRanWith()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var settings = Settings() with
            {
                Proxy = new ProxySettings { Type = ProxyType.Socks5, Host = "proxy.test", Port = 1080 },
                Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 10 },
            };
            var session = await this.StartAsync(settings);
            await this.PassAsync(session, 5);
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 4);
            await UntilAsync(() => session.State == TorrentSessionState.Stopping);

            session.UpdateLiveSettings(Settings());
            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Stopped);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None, TrackerEvent.Stopped], this.tracker.Announces.Select(a => a.Event));
            Assert.All(this.tracker.Proxies, proxy => Assert.Equal("proxy.test", proxy.Host));
        }

        /// <summary>The tracker is told of the download before the stop, as the torrent starts complete the next time.</summary>
        [Fact]
        public async Task AStopConditionIsMetAlsoWhenTheCompletedDownloadCouldNotBeAnnouncedYet()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var settings = Settings() with { Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 20 } };
            var session = await this.StartAsync(settings, totalLength: 10 * Down);
            await this.PassAsync(session, 5);
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 14);

            await UntilAsync(() => session.State == TorrentSessionState.Stopping);
            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Stopped);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None, TrackerEvent.Completed, TrackerEvent.Stopped], this.tracker.Announces.Select(a => a.Event));
            Assert.All(this.tracker.Announces.Skip(2), a => Assert.Equal((20 * Up, 10 * Down, 0), (a.Values.Uploaded, a.Values.Downloaded, a.Values.Left)));
            await session.StopAsync();
        }

        [Fact]
        public async Task StoppingByHandAnnouncesACompletedDownloadFirst()
        {
            this.tracker.BeforeScrapeAnswer = token => Task.Delay(Timeout.Infinite, token);
            var session = await this.StartAsync(Settings() with { RequestScrape = true }, totalLength: 10 * Down);
            await this.PassAsync(session, 12);
            Assert.Equal([TrackerEvent.Started], this.tracker.Announces.Select(a => a.Event));

            await session.StopAsync();

            Assert.Equal([TrackerEvent.Started, TrackerEvent.Completed, TrackerEvent.Stopped], this.tracker.Announces.Select(a => a.Event));
        }

        [Fact]
        public async Task ACompletedAnnounceWithoutAnAnswerLeavesTimeForTheStoppedOne()
        {
            this.HoldBack(TrackerEvent.Completed);
            var session = await this.StartAsync(Settings(), totalLength: 10 * Down);
            var exchanges = new List<TrackerExchange>();
            session.TrackerExchangeCompleted += (_, exchange) => exchanges.Add(exchange);
            await this.PassAsync(session, 10);
            await UntilAsync(() => this.tracker.Announces.Count == 2);

            // The one on its way is given up, and gets another try before the goodbye.
            var stopping = session.StopAsync();
            await UntilAsync(() => this.tracker.Announces.Count == 3);
            this.time.Advance(TimeSpan.FromSeconds(9));
            Assert.Equal(3, this.tracker.Announces.Count);
            this.time.Advance(TimeSpan.FromSeconds(1));
            await stopping.WaitAsync(TimeSpan.FromMinutes(1), Ct);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.Completed, TrackerEvent.Completed, TrackerEvent.Stopped], this.tracker.Announces.Select(a => a.Event));
            Assert.Equal(["completed", "stopped"], exchanges.Select(e => e.Kind));
            Assert.Contains("10", exchanges[0].Error, StringComparison.Ordinal);
        }

        [Fact]
        public async Task ARefusalOfTheLastAnnouncesIsLogged()
        {
            this.tracker.BeforeScrapeAnswer = token => Task.Delay(Timeout.Infinite, token);
            var session = await this.StartAsync(Settings() with { RequestScrape = true }, totalLength: 10 * Down);
            await this.PassAsync(session, 12);
            var warnings = new List<string>();
            session.LogEmitted += (_, entry) => warnings.AddRange(entry.Level == LogLevel.Warning ? [entry.Text] : []);
            this.tracker.FailureReason = "torrent not registered";

            await session.StopAsync();

            Assert.Equal(["Tracker error: torrent not registered", "Stopped announce failed: Tracker error: torrent not registered"], warnings);
        }

        /// <summary>A tracker that has just refused the torrent is told that it stops, and nothing else.</summary>
        [Fact]
        public async Task ARefusedTorrentDoesNotAnnounceACompletedDownload()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var session = await this.StartAsync(Settings(), totalLength: 10 * Down);
            await this.PassAsync(session, 5);
            await this.BeginUpdateAsync(session);
            await this.PassAsync(session, 14);

            this.tracker.FailureReason = "torrent not registered";
            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Error);

            Assert.Equal([TrackerEvent.Started, TrackerEvent.None, TrackerEvent.Stopped], this.tracker.Announces.Select(a => a.Event));
        }

        [Fact]
        public async Task TheListenerIsSwitchedWhileTheTrackerIsWaitedFor()
        {
            var answer = this.HoldBack(TrackerEvent.None);
            var settings = Settings() with { UseTcpListener = true };
            var session = await this.StartAsync(settings, port: TestPorts.Next());
            await this.BeginUpdateAsync(session);
            Assert.True(session.IsListening);

            session.UpdateLiveSettings(settings with { UseTcpListener = false });
            await this.PassAsync(session, 1);
            await UntilAsync(() => !session.IsListening);
            session.UpdateLiveSettings(settings);
            await this.PassAsync(session, 1);
            await UntilAsync(() => session.IsListening);
            Assert.Equal(TorrentSessionState.Updating, session.State);

            answer.SetResult();
            await UntilAsync(() => session.State == TorrentSessionState.Downloading);
            await session.StopAsync();
            Assert.False(session.IsListening);
        }

        /// <summary>A scrape can go unanswered for a minute as well, and nobody waits for it: not the counters, nor a stop.</summary>
        [Fact]
        public async Task AScrapeWithoutAnAnswerHoldsNothingUp()
        {
            var scrapeCancelled = false;
            this.tracker.BeforeScrapeAnswer = async token =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, token);
                }
                finally
                {
                    scrapeCancelled = token.IsCancellationRequested;
                }
            };
            var session = await this.StartAsync(Settings() with { RequestScrape = true, Stop = new StopCondition { Type = StopConditionType.AfterSeconds, Value = 10 } });

            await this.PassAsync(session, 9);
            Assert.Equal(TorrentSessionState.Downloading, session.State);
            Assert.Equal(9 * Up, session.Snapshot.Uploaded);
            await this.PassAsync(session, 1);
            await UntilAsync(() => session.State == TorrentSessionState.Stopped);
            await session.StopAsync();

            Assert.True(scrapeCancelled);
            Assert.Equal(1, this.tracker.ScrapeCount);
            Assert.Equal([TrackerEvent.Started, TrackerEvent.Stopped], this.tracker.Announces.Select(a => a.Event));
        }

        /// <summary>What a torrent has is saved as soon as it is told to stop, and must be what the tracker gets to hear then.</summary>
        [Fact]
        public async Task ASecondThatIsNotCountedYetWhenTheTorrentIsStoppedIsLeftOut()
        {
            using var ticked = new ManualResetEventSlim();
            using var stopped = new ManualResetEventSlim();
            var session = await this.StartAsync(Settings());
            await this.PassAsync(session, 3);
            this.time.OnNextReading(() =>
            {
                ticked.Set();
                stopped.Wait(TimeSpan.FromMinutes(1), Ct);
            });

            var passing = Task.Run(() => this.time.Advance(TimeSpan.FromSeconds(1)), Ct);
            Assert.True(ticked.Wait(TimeSpan.FromMinutes(1), Ct));
            var stopping = session.StopAsync();
            var saved = session.Snapshot;
            stopped.Set();
            await passing;
            await stopping;

            Assert.Equal(3 * Up, saved.Uploaded);
            Assert.Equal((saved.Uploaded, saved.Downloaded, saved.TotalRunningTime), (session.Snapshot.Uploaded, session.Snapshot.Downloaded, session.Snapshot.TotalRunningTime));
            Assert.Equal(saved.Uploaded, this.tracker.Announces.Single(a => a.Event == TrackerEvent.Stopped).Values.Uploaded);
        }

        [Fact]
        public async Task AStoppedAnnounceWithoutAnAnswerIsGivenUp()
        {
            this.HoldBack(TrackerEvent.Stopped);
            var session = await this.StartAsync(Settings());
            var exchanges = new List<TrackerExchange>();
            session.TrackerExchangeCompleted += (_, exchange) => exchanges.Add(exchange);
            await this.PassAsync(session, 3);

            var stopping = session.StopAsync();
            await UntilAsync(() => this.tracker.Announces.Count == 2);
            this.time.Advance(TimeSpan.FromSeconds(19));
            Assert.False(stopping.IsCompleted);
            this.time.Advance(TimeSpan.FromSeconds(1));
            await stopping.WaitAsync(TimeSpan.FromMinutes(1), Ct);

            Assert.Equal(TorrentSessionState.Stopped, session.State);
            var failed = Assert.Single(exchanges);
            Assert.Equal("stopped", failed.Kind);
            Assert.Contains("event=stopped", failed.RequestUrl, StringComparison.Ordinal);
            Assert.Contains("uploaded=196608", failed.RequestUrl, StringComparison.Ordinal);
            Assert.Contains("20", failed.Error, StringComparison.Ordinal);
        }

        /// <summary>A tick that comes late counts all the seconds since the last one, unless there are so many that the computer slept.</summary>
        [Theory]
        [InlineData(20, 21)]
        [InlineData(3600, 2)]
        public async Task SecondsWithoutATickAreMadeUpForUnlessTheComputerSlept(int gap, int counted)
        {
            var session = await this.StartAsync(Settings());
            await this.PassAsync(session, 1);

            this.time.Skip(TimeSpan.FromSeconds(gap));
            this.time.Advance(TimeSpan.Zero);
            await UntilAsync(() => session.Snapshot.TotalRunningTime > TimeSpan.FromSeconds(1));

            Assert.Equal(TimeSpan.FromSeconds(counted), session.Snapshot.TotalRunningTime);
            await session.StopAsync();
        }

        private static TorrentSettings Settings() => new()
        {
            UploadRateBytes = Up,
            DownloadRateBytes = Down,
            UploadRandomEnabled = false,
            DownloadRandomEnabled = false,
            UseTcpListener = false,
            RequestScrape = false,
        };

        private static async Task UntilAsync(Func<bool> condition)
        {
            for (var waited = 0; !condition(); waited++)
            {
                Assert.True(waited < 4000, "It did not come to that in time.");
                await Task.Delay(5, Ct);
            }
        }

        /// <summary>Lets the tracker take its time with one kind of announce, until the source is set.</summary>
        private TaskCompletionSource HoldBack(TrackerEvent held)
        {
            var answer = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            this.tracker.BeforeAnswer = (trackerEvent, token) => trackerEvent == held ? answer.Task.WaitAsync(token) : Task.CompletedTask;
            return answer;
        }

        private async Task<TorrentSession> StartAsync(TorrentSettings settings, List<TorrentSessionState>? states = null, long totalLength = 1_000_000_000, int port = 50000)
        {
            var descriptor = new TorrentDescriptor { InfoHash = new byte[20], TotalLength = totalLength, TrackerUrl = "http://tracker.test/announce" };
            var identity = new ClientIdentity { PeerId = "-UT3320-abcdefghijkl", Key = "KEY12345", Port = port.ToString(CultureInfo.InvariantCulture), NumWant = "200" };
            var session = new TorrentSession(descriptor, ClientProfileCatalog.Load().GetByName("uTorrent 3.6.0"), identity, settings, this.tracker, new FakeLocalIpProvider(), new ScriptedRandomSource())
            {
                Time = this.time,
            };
            session.StateChanged += (_, state) => states?.Add(state);
            session.Start();
            await UntilAsync(() => session.State == TorrentSessionState.Downloading);
            return session;
        }

        /// <summary>Lets seconds pass, each counted before the next.</summary>
        private async Task PassAsync(TorrentSession session, int seconds)
        {
            for (var i = 0; i < seconds; i++)
            {
                var counted = session.Snapshot.TotalRunningTime;
                this.time.Advance(TimeSpan.FromSeconds(1));
                await UntilAsync(() => session.Snapshot.TotalRunningTime > counted);
            }
        }

        /// <summary>Asks for an update, which goes out with the next second.</summary>
        private async Task BeginUpdateAsync(TorrentSession session)
        {
            var before = this.tracker.Announces.Count;
            session.RequestUpdate();
            await this.PassAsync(session, 1);
            await UntilAsync(() => this.tracker.Announces.Count > before);
        }
    }
}
