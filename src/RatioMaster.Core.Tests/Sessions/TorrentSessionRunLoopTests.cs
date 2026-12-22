namespace RatioMaster.Core.Tests.Sessions
{
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tracker;

    /// <summary>The background loop itself, in real time; <see cref="TorrentSessionTests"/> drives the ticks by hand.</summary>
    public class TorrentSessionRunLoopTests
    {
        private static CancellationToken Ct => TestContext.Current.CancellationToken;

        [Fact]
        public async Task TheTimeASlowTrackerTakesToAnswerIsMadeUpFor()
        {
            var answered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var tracker = new FakeTrackerClient
            {
                BeforeAnswer = async (trackerEvent, token) =>
                {
                    if (trackerEvent == TrackerEvent.None)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(2.2), token);
                        answered.SetResult();
                    }
                },
            };
            var descriptor = new TorrentDescriptor { InfoHash = new byte[20], TotalLength = 1_000_000_000, TrackerUrl = "http://tracker.test/announce" };
            var settings = new TorrentSettings { UploadRandomEnabled = false, DownloadRandomEnabled = false, UseTcpListener = false, RequestScrape = false };
            var identity = new ClientIdentity { PeerId = "-UT3320-abcdefghijkl", Key = "KEY12345", Port = "50000", NumWant = "200" };
            var session = new TorrentSession(descriptor, ClientProfileCatalog.Load().GetByName("uTorrent 3.6.0"), identity, settings, tracker, new FakeLocalIpProvider(), new ScriptedRandomSource());

            session.Start();
            while (session.Snapshot.TotalRunningTime < TimeSpan.FromSeconds(1))
            {
                await Task.Delay(20, Ct);
            }

            // The next tick, a second from now, announces the update; the answer comes 2.2 seconds after that.
            var before = session.Snapshot;
            session.RequestUpdate();
            await answered.Task.WaitAsync(TimeSpan.FromSeconds(20), Ct);
            await Task.Delay(TimeSpan.FromSeconds(0.3), Ct);
            var after = session.Snapshot;
            await session.StopAsync();

            Assert.True(after.TotalRunningTime - before.TotalRunningTime >= TimeSpan.FromSeconds(3), $"{before.TotalRunningTime} to {after.TotalRunningTime}");
            Assert.True(after.Downloaded - before.Downloaded >= 3 * settings.DownloadRateBytes);
        }
    }
}
