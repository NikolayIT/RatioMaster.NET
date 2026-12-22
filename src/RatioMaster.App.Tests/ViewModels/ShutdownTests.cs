namespace RatioMaster.App.Tests.ViewModels
{
    using System.Diagnostics;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tracker;

    /// <summary>What happens to the torrents when the program ends, by itself or by the system (issue #58).</summary>
    public sealed class ShutdownTests
    {
        [Fact]
        public Task WhenTheSystemEndsTheProgramTheTorrentsSayGoodbyeFirst() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            foreach (var torrent in await app.AddAsync("one.iso", "two.iso", "three.iso"))
            {
                torrent.Start();
            }

            await TestApp.WaitUntilAsync(() => app.ViewModel.Torrents.All(t => t.State == TorrentSessionState.Downloading));

            // Holds up the UI thread, so nothing in it may need that thread.
            app.ViewModel.ShutdownNow(TimeSpan.FromSeconds(10));

            Assert.Equal(3, app.Tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped));
            Assert.All(app.ViewModel.Torrents, t => Assert.Equal(TorrentSessionState.Stopped, t.State));
            Assert.Equal(3, SessionFile.Load(app.LastSessionFile).Torrents.Count);
        });

        [Fact]
        public Task ATrackerThatDoesNotAnswerDoesNotHoldUpTheSystem() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var release = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? release.Task : Task.CompletedTask;
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);

            var time = Stopwatch.StartNew();
            app.ViewModel.ShutdownNow(TimeSpan.FromMilliseconds(300));

            Assert.InRange(time.ElapsedMilliseconds, 250, 5000);
            Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
            release.SetResult();
        });

        [Fact]
        public Task ExitStopsTheTorrentsAndSavesWhereTheyGotTo() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Settings.DownloadKb = 100_000;
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);
            await Task.Delay(1300, TestContext.Current.CancellationToken);

            await app.ViewModel.ShutdownAsync(TimeSpan.FromSeconds(10));

            Assert.Equal(1, app.Tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped));
            var saved = Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
            Assert.InRange(saved.Settings.FinishedPercent, 5, 99);
            Assert.Equal(torrent.CurrentSettings.FinishedPercent, saved.Settings.FinishedPercent);
        });
    }
}
