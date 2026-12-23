namespace RatioMaster.App.Tests.ViewModels
{
    using System.Diagnostics;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tracker;

    /// <summary>What happens to the torrents when the program ends, by itself or by the system (issue #58).</summary>
    public sealed class ShutdownTests
    {
        /// <summary>Far more than is needed, for when the computer that runs the tests is busy.</summary>
        private static readonly TimeSpan Patience = TimeSpan.FromMinutes(1);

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
            app.ViewModel.ShutdownNow(Patience);

            Assert.Equal(3, app.Tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped));
            Assert.All(app.ViewModel.Torrents, t => Assert.Equal(TorrentSessionState.Stopped, t.State));
            Assert.Equal(3, SessionFile.Load(app.LastSessionFile).Torrents.Count);
        });

        /// <summary>The disk is busy when the system ends all programs, and the system does not wait for long.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task TheTorrentsSayGoodbyeBeforeTheFilesAreWritten(bool bySystem) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);

            var saidGoodbye = false;
            app.BeforeSaving = () =>
            {
                saidGoodbye = SpinWait.SpinUntil(() => app.Tracker.Announces.Any(a => a.Event == TrackerEvent.Stopped), Patience);
            };

            if (bySystem)
            {
                app.ViewModel.ShutdownNow(Patience * 2);
            }
            else
            {
                await app.ViewModel.ShutdownAsync(Patience * 2);
            }

            Assert.True(saidGoodbye);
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

            // Without a limit on the time this takes, which the disk has a say in: what counts is that the tracker has not.
            using var patience = new CancellationTokenSource(Patience);
            using var answer = patience.Token.Register(() => release.TrySetResult());
            var time = Stopwatch.StartNew();
            app.ViewModel.ShutdownNow(TimeSpan.FromMilliseconds(300));

            Assert.False(release.Task.IsCompleted);
            Assert.True(time.ElapsedMilliseconds >= 250);
            Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
            release.TrySetResult();
        });

        /// <summary>The tray menu is there until the last torrent has said goodbye; one that is started now never would.</summary>
        [Fact]
        public Task NothingIsStartedFromTheTrayWhileTheProgramEnds() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var goodbye = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? goodbye.Task : Task.CompletedTask;
            var torrents = await app.AddAsync("one.iso", "two.iso");
            torrents[0].Start();
            await TestApp.WaitUntilAsync(() => torrents[0].State == TorrentSessionState.Downloading);
            Assert.True(app.ViewModel.StartAllCommand.CanExecute(null));
            Assert.True(app.ViewModel.ShowAboutCommand.CanExecute(null));
            Assert.True(app.ViewModel.OpenSettingsCommand.CanExecute(null));

            var ended = app.ViewModel.ShutdownAsync(Patience);
            Assert.False(app.ViewModel.StartAllCommand.CanExecute(null));
            Assert.False(app.ViewModel.ShowAboutCommand.CanExecute(null));
            Assert.False(app.ViewModel.OpenSettingsCommand.CanExecute(null));
            app.ViewModel.StartAllCommand.Execute(null);

            goodbye.SetResult();
            await ended;
            Assert.All(torrents, t => Assert.False(t.IsRunning));
        });

        /// <summary>The answer to something that was asked for before Exit would bring the window back with a dialog.</summary>
        [Fact]
        public Task NoDialogOpensWhileTheProgramEnds() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var answer = new TaskCompletionSource();
            app.UpdateServer.Delay = answer.Task;
            var checking = app.ViewModel.CheckForUpdatesCommand.ExecuteAsync(null);
            var adding = app.ViewModel.AddTorrentsAsync([app.WriteTorrent("one.iso")], forceDialog: true);
            var opening = app.ViewModel.OpenFilesAsync([Path.Combine(app.Folder, "a.session")]);

            // The files are read in the background, and what comes after that usually waits for this thread. Where it was
            // there at once, a dialog was open before Exit, as it should be.
            app.Dialogs.Shown.Clear();
            app.Dialogs.Messages.Clear();
            app.ViewModel.ShutdownNow(TimeSpan.Zero);
            answer.SetResult();
            await Task.WhenAll(checking, adding, opening);

            Assert.Empty(app.Dialogs.Shown);
            Assert.Empty(app.Dialogs.Messages);
        });

        /// <summary>The window is hidden, which ends the dialog, and the question about the session came up in its place.</summary>
        [Fact]
        public Task TheDialogThatEndsWithTheProgramIsTheLast() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            app.Dialogs.OnShow = _ => app.ViewModel.BeginEnding();

            await app.ViewModel.OpenFilesAsync([app.WriteTorrent("one.iso"), Path.Combine(app.Folder, "a.session")]);

            Assert.Single(app.Dialogs.Shown);
            Assert.Empty(app.Dialogs.Messages);
        });

        [Fact]
        public Task ExitStopsTheTorrentsAndSavesWhereTheyGotTo() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Settings.DownloadKb = 10_000;
            torrent.Start();
            await TestApp.WaitUntilAsync(() =>
            {
                torrent.Refresh();
                return torrent.Progress > 0;
            });

            await app.ViewModel.ShutdownAsync(Patience);

            Assert.Equal(1, app.Tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped));
            var saved = Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
            Assert.InRange(saved.Settings.FinishedPercent, 0.5, 99);
            Assert.Equal(torrent.CurrentSettings.FinishedPercent, saved.Settings.FinishedPercent);
        });
    }
}
