namespace RatioMaster.App.Tests.ViewModels
{
    using System.IO.Pipes;
    using System.Text;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Torrents;
    using RatioMaster.Core.Tracker;

    /// <summary>What happens to the torrents between two runs of the program, and in session files.</summary>
    public sealed class SessionTests
    {
        [Fact]
        public Task TorrentsComeBackWithoutTheirTorrentFiles() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var before = await app.AddAsync("one.iso", "two.iso");
            foreach (var torrent in before)
            {
                File.Delete(torrent.TorrentPath);
            }

            var after = app.Restart();
            await after.InitializeAsync();

            Assert.Equal(before.Select(t => t.InfoHashHex), after.Torrents.Select(t => t.InfoHashHex));
            Assert.Equal(before.Select(t => t.DisplayName), after.Torrents.Select(t => t.DisplayName));
            Assert.All(after.Torrents, t => Assert.Equal(1_000_000_000, t.TotalSize));
            Assert.Empty(app.Notifications.Warnings);
        });

        [Fact]
        public Task ASessionFromBeforeOnePointFourNeedsTheTorrentFiles() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var session = new SessionDocument
            {
                Torrents =
                [
                    new SessionEntry { Name = "here", TorrentPath = app.WriteTorrent("here.iso") },
                    new SessionEntry { Name = "deleted", TorrentPath = Path.Combine(app.Folder, "deleted.torrent") },
                    new SessionEntry { Name = "on a drive that is not connected", TorrentPath = Path.Combine(app.Folder, "drive", "away.torrent") },
                ],
            };
            SessionFile.Save(app.LastSessionFile, session);

            await app.ViewModel.InitializeAsync();

            Assert.Equal("here", Assert.Single(app.ViewModel.Torrents).DisplayName);
            Assert.Equal("Session loaded: 1 torrents loaded, 2 could not be found.", Assert.Single(app.Notifications.Warnings));

            // The autosave keeps the one that may come back, and what is missing for good is gone.
            Assert.Equal(["here", "on a drive that is not connected"], SessionFile.Load(app.LastSessionFile).Torrents.Select(t => t.Name));

            // On Linux the folder where a drive appears is there without it.
            Directory.CreateDirectory(Path.Combine(app.Folder, "drive"));
            var without = app.Restart();
            await without.InitializeAsync();
            Assert.Single(without.Torrents);
            Assert.Single(app.Notifications.Warnings);

            File.Move(app.WriteTorrent("away.iso"), Path.Combine(app.Folder, "drive", "away.torrent"));
            var next = app.Restart();
            await next.InitializeAsync();
            Assert.Equal(2, next.Torrents.Count);
            Assert.Single(app.Notifications.Warnings);
            Assert.All(SessionFile.Load(app.LastSessionFile).Torrents, t => Assert.Null(t.ReportedMissing));
        });

        /// <summary>
        /// The list showed the old one, while the torrent announced as the default client. What was chosen stays in the file:
        /// it can also be a client of the user's own whose file cannot be read this time.
        /// </summary>
        [Fact]
        public Task ATorrentWhoseClientVersionIsGoneGetsTheNewestOne() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var settings = new TorrentSettings { ClientName = "uTorrent 3.5.5" };
            SessionFile.Save(app.LastSessionFile, new SessionDocument { Torrents = [new SessionEntry { Name = "one", TorrentPath = app.WriteTorrent("one.iso"), Settings = settings }] });

            await app.ViewModel.InitializeAsync();

            var torrent = Assert.Single(app.ViewModel.Torrents);
            Assert.Equal("uTorrent 3.6.0", torrent.ClientName);
            Assert.Equal("uTorrent 3.6.0", torrent.Settings.ClientName);
            Assert.Equal("uTorrent 3.5.5", SavedClient());

            torrent.Start();
            await TestApp.WaitUntilAsync(() => app.Tracker.Announces.Count > 0);
            Assert.StartsWith("-UT360S-", torrent.PeerIdInUse, StringComparison.Ordinal);
            await torrent.StopAsync();
            Assert.Equal("uTorrent 3.5.5", SavedClient());

            torrent.Settings.ClientFamily = "Transmission";
            torrent.ApplySettings();
            Assert.Equal("Transmission 3.00", torrent.ClientName);
            Assert.Equal("Transmission 3.00", SavedClient());

            string SavedClient()
            {
                app.ViewModel.Tick();
                return Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents).Settings.ClientName;
            }
        });

        [Fact]
        public Task ATorrentWhoseFileIsInUseIsNotLost() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var path = app.WriteTorrent("busy.iso");
            SessionFile.Save(app.LastSessionFile, new SessionDocument { Torrents = [new SessionEntry { Name = "busy", TorrentPath = path }, new SessionEntry { Name = "damaged", TorrentPath = app.LastSessionFile }] });

            using (KeepFromBeingRead(path))
            {
                await app.ViewModel.InitializeAsync();
            }

            Assert.Empty(app.ViewModel.Torrents);
            Assert.Equal("Session loaded: 0 torrents loaded, 2 could not be found.", Assert.Single(app.Notifications.Warnings));
            Assert.Equal("busy", Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents).Name);

            var next = app.Restart();
            await next.InitializeAsync();
            Assert.Equal("busy", Assert.Single(next.Torrents).DisplayName);
        });

        [Theory]
        [InlineData(TorrentBuilder.DefaultAnnounce, false)]
        [InlineData(TorrentBuilder.DefaultAnnounce, true)]
        [InlineData(null, false)]
        public Task ATorrentThatIsAddedAgainDoesNotComeBackASecondTime(string? tracker, bool withASession) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var path = Path.Combine(app.Folder, "drive", "away.torrent");
            var session = new SessionDocument { Torrents = [new SessionEntry { Name = "away", TorrentPath = path, TrackerUrl = tracker }] };
            SessionFile.Save(app.LastSessionFile, session);
            await app.ViewModel.InitializeAsync();

            Directory.CreateDirectory(Path.Combine(app.Folder, "drive"));
            File.Move(app.WriteTorrent("away.iso"), path);
            if (withASession)
            {
                app.Files.SessionFile = Path.Combine(app.Folder, "mine.session");
                SessionFile.Save(app.Files.SessionFile, session);
                await app.ViewModel.LoadSessionCommand.ExecuteAsync(null);
            }
            else
            {
                app.ViewModel.ApplySettings(app.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false });
                await app.ViewModel.AddTorrentsAsync([path], forceDialog: false);
            }

            Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
            app.ViewModel.SetSelection([.. app.ViewModel.Torrents]);
            await app.ViewModel.RemoveSelectedCommand.ExecuteAsync(null);
            Assert.Empty(SessionFile.Load(app.LastSessionFile).Torrents);
        });

        /// <summary>A file can be in the list several times, each time with another tracker.</summary>
        [Fact]
        public Task ATorrentThatIsAddedByHandLeavesTheOthersOfItsFile() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var drive = Path.Combine(app.Folder, "drive");
            var path = Path.Combine(drive, "away.torrent");
            string[] trackers = ["http://elsewhere.test/announce", TorrentBuilder.DefaultAnnounce, "http://third.test/announce"];
            SessionFile.Save(app.LastSessionFile, new SessionDocument { Torrents = [.. trackers.Select(url => new SessionEntry { Name = "away", TorrentPath = path, TrackerUrl = url })] });
            await app.ViewModel.InitializeAsync();

            Directory.CreateDirectory(drive);
            File.Move(app.WriteTorrent("away.iso"), path);
            app.ViewModel.ApplySettings(app.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false });
            await app.ViewModel.AddTorrentsAsync([path], forceDialog: false);
            Assert.Equal([trackers[1], trackers[0], trackers[2]], Saved());

            // Also when it is removed and added once more.
            app.ViewModel.SetSelection([.. app.ViewModel.Torrents]);
            await app.ViewModel.RemoveSelectedCommand.ExecuteAsync(null);
            Assert.Equal([trackers[0], trackers[2]], Saved());
            await app.ViewModel.AddTorrentsAsync([path], forceDialog: false);
            Assert.Equal([trackers[1], trackers[0], trackers[2]], Saved());

            // The one that was added is known without its file now, and the others are still waiting for it.
            Directory.Move(drive, drive + "2");
            var next = app.Restart();
            await next.InitializeAsync();
            Assert.Equal([trackers[1]], next.Torrents.Select(t => t.TrackerUrl));
            Assert.Equal([trackers[1], trackers[0], trackers[2]], Saved());

            Directory.Move(drive + "2", drive);
            next = app.Restart();
            await next.InitializeAsync();
            Assert.Equal([trackers[1], trackers[0], trackers[2]], next.Torrents.Select(t => t.TrackerUrl));

            IEnumerable<string?> Saved() => SessionFile.Load(app.LastSessionFile).Torrents.Select(t => t.TrackerUrl);
        });

        /// <summary>They can be two files; which drives tell them apart is not known while they are not there.</summary>
        [Fact]
        public Task ATorrentOutOfReachIsKeptWhenOneWithAnotherSpellingIsAdded() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var path = Path.Combine(app.Folder, "drive", "Film.torrent");
            var other = Path.Combine(app.Folder, "drive", "film.torrent");
            SessionFile.Save(app.LastSessionFile, new SessionDocument { Torrents = [new SessionEntry { Name = "Film", TorrentPath = path }] });
            await app.ViewModel.InitializeAsync();
            Directory.CreateDirectory(Path.Combine(app.Folder, "drive"));
            File.Move(app.WriteTorrent("film.iso"), other);

            app.ViewModel.ApplySettings(app.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false });
            await app.ViewModel.AddTorrentsAsync([other], forceDialog: false);

            Assert.Equal([other, path], SessionFile.Load(app.LastSessionFile).Torrents.Select(t => t.TorrentPath));

            // Where it is the same file after all, it does not come back twice.
            if (!File.Exists(path))
            {
                File.Copy(other, path);
            }

            var next = app.Restart();
            await next.InitializeAsync();
            Assert.Single(next.Torrents);
        });

        [Fact]
        public Task ALastSessionThatCannotBeReadIsKeptAside() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            const string broken = """{ "torrents": [ """;
            File.WriteAllText(app.LastSessionFile, broken);

            await app.ViewModel.InitializeAsync();
            Assert.EndsWith("The file is kept as last-session.json.broken.", Assert.Single(app.Notifications.Warnings), StringComparison.Ordinal);

            await app.AddAsync("one.iso");
            Assert.Equal(broken, File.ReadAllText(app.LastSessionFile + ".broken"));
            Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
        });

        [Fact]
        public Task SettingsThatCannotBeReadAreReported() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            File.WriteAllText(app.Store.FilePath, "{ nonsense");

            await app.Restart().InitializeAsync();

            var warning = Assert.Single(app.Notifications.Warnings);
            Assert.StartsWith("Could not read the settings: ", warning, StringComparison.Ordinal);
            Assert.EndsWith("The file is kept as settings.json.broken.", warning, StringComparison.Ordinal);
        });

        [Fact]
        public Task TheCountOfALoadedSessionLeavesOutWhatWasAlreadyThere() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("one.iso", "two.iso");
            var path = app.Files.SessionTarget = Path.Combine(app.Folder, "sessions", "mine.session");
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await app.ViewModel.SaveSessionCommand.ExecuteAsync(null);
            app.ViewModel.SetSelection([app.ViewModel.Torrents[0]]);
            await app.ViewModel.RemoveSelectedCommand.ExecuteAsync(null);
            app.Notifications.Information.Clear();

            app.Files.SessionFile = path;
            await app.ViewModel.LoadSessionCommand.ExecuteAsync(null);

            Assert.Equal(["Add torrents: Already in the list, not added again: 1", "Session loaded: 1 torrents loaded."], app.Notifications.Information);
            Assert.Equal(2, app.ViewModel.Torrents.Count);
            Assert.Equal(Path.GetDirectoryName(path), app.ViewModel.Settings.LastSessionDirectory);
        });

        /// <summary>A pipe is as slow as a drive that has to wake up first, and as patient.</summary>
        [Fact]
        public Task TheWindowDoesNotWaitForASessionOnASlowDrive() => UiThread.Run(async () =>
        {
            if (!OperatingSystem.IsWindows())
            {
                // A pipe is no file there.
                return;
            }

            using var app = new TestApp();
            var session = SessionFile.Serialize(new SessionDocument { Torrents = [new SessionEntry { TorrentPath = app.WriteTorrent("old.iso") }] });
            var name = $"rm-{Guid.NewGuid():N}.session";
            using var drive = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            using var giveUp = patience.Token.Register(drive.Dispose);
            app.Files.SessionFile = @"\\.\pipe\" + name;

            var loading = app.ViewModel.LoadSessionCommand.ExecuteAsync(null);
            await drive.WaitForConnectionAsync(patience.Token);
            Assert.False(loading.IsCompleted);

            await drive.WriteAsync(Encoding.UTF8.GetBytes(session), patience.Token);
            drive.Dispose();
            await loading;
            Assert.Equal("old.iso", Assert.Single(app.ViewModel.Torrents).DisplayName);
        });

        [Fact]
        public Task ASessionThatCannotBeSavedSaysSo() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("one.iso");
            app.Files.SessionTarget = Path.Combine(app.Folder, "a.session");
            Directory.CreateDirectory(app.Files.SessionTarget + ".tmp");

            await app.ViewModel.SaveSessionCommand.ExecuteAsync(null);

            Assert.StartsWith("Could not save: ", Assert.Single(app.Notifications.Warnings), StringComparison.Ordinal);
            Assert.Empty(app.Notifications.Information);
        });

        /// <summary>When the power fails, a download goes on from there and not from where it was hours ago.</summary>
        [Fact]
        public Task HowFarADownloadHasGotIsSavedEveryFewMinutes() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Settings.DownloadKb = 10_000;
            torrent.Start();
            await TestApp.WaitUntilAsync(() =>
            {
                app.ViewModel.Tick();
                return torrent.Progress > 0;
            });

            // The tick after the start has saved the settings it started with.
            for (var second = 0; second < 300; second++)
            {
                app.ViewModel.Tick();
            }

            var saved = Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents).Settings.FinishedPercent;
            Assert.InRange(saved, 0.5, 99);
            await torrent.StopAsync();
        });

        /// <summary>A virus scanner or a full disk; the torrents would be gone with the next start.</summary>
        [Fact]
        public Task AnAutosaveThatFailsIsReportedOnceAndTriedAgain() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("one.iso");
            var inTheWay = Directory.CreateDirectory(app.LastSessionFile + ".tmp");

            await app.AddAsync("two.iso");
            await app.AddAsync("three.iso");
            app.ViewModel.Tick();
            Assert.StartsWith("Could not save: ", Assert.Single(app.Notifications.Warnings), StringComparison.Ordinal);

            inTheWay.Delete();
            for (var second = 0; second < 58; second++)
            {
                app.ViewModel.Tick();
            }

            Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
            app.ViewModel.Tick();
            Assert.Equal(3, SessionFile.Load(app.LastSessionFile).Torrents.Count);
            Assert.Single(app.Notifications.Warnings);
        });

        [Fact]
        public Task CancellingStopAllAndSaveStopsNothing() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);

            await app.ViewModel.StopAllAndSaveSessionCommand.ExecuteAsync(null);
            Assert.True(torrent.IsRunning);

            app.Files.SessionTarget = Path.Combine(app.Folder, "a.session");
            await app.ViewModel.StopAllAndSaveSessionCommand.ExecuteAsync(null);
            Assert.Equal(TorrentSessionState.Stopped, torrent.State);
            Assert.True(File.Exists(app.Files.SessionTarget));
        });

        /// <summary>A tracker that does not answer the goodbye holds it up for a minute.</summary>
        [Fact]
        public Task StopAllAndSaveKeepsTheTorrentsThatWereThereWhenItWasChosen() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var goodbye = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? goodbye.Task : Task.CompletedTask;
            foreach (var torrent in await app.AddAsync("one.iso", "two.iso"))
            {
                torrent.Start();
            }

            await TestApp.WaitUntilAsync(() => app.ViewModel.Torrents.All(t => t.State == TorrentSessionState.Downloading));
            var path = app.Files.SessionTarget = Path.Combine(app.Folder, "a.session");
            var saving = app.ViewModel.StopAllAndSaveSessionCommand.ExecuteAsync(null);

            // The program can be closed now without losing them.
            Assert.False(saving.IsCompleted);
            Assert.Equal(2, SessionFile.Load(path).Torrents.Count);
            Assert.Empty(app.Notifications.Information);

            app.ViewModel.SetSelection([.. app.ViewModel.Torrents]);
            await app.ViewModel.RemoveSelectedCommand.ExecuteAsync(null);
            Assert.Empty(app.ViewModel.Torrents);
            goodbye.SetResult();
            await saving;
            Assert.Equal(2, SessionFile.Load(path).Torrents.Count);
            Assert.Equal("Session saved: a.session", Assert.Single(app.Notifications.Information));
        });

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task StopAllAndSaveLeavesAloneWhatWasSavedThereSince(bool byAnotherProgram) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var goodbye = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? goodbye.Task : Task.CompletedTask;
            var torrents = await app.AddAsync("one.iso", "two.iso");
            torrents[0].Start();
            await TestApp.WaitUntilAsync(() => torrents[0].State == TorrentSessionState.Downloading);
            var path = app.Files.SessionTarget = Path.Combine(app.Folder, "a.session");
            var stopping = app.ViewModel.StopAllAndSaveSessionCommand.ExecuteAsync(null);

            if (byAnotherProgram)
            {
                SessionFile.Save(path, new SessionDocument { Torrents = [torrents[1].ToSessionEntry()] });
            }
            else
            {
                app.ViewModel.SetSelection([torrents[0]]);
                await app.ViewModel.RemoveSelectedCommand.ExecuteAsync(null);
                await app.ViewModel.SaveSessionCommand.ExecuteAsync(null);
            }

            goodbye.SetResult();
            await stopping;

            Assert.Equal("two.iso", Assert.Single(SessionFile.Load(path).Torrents).Name);
            Assert.Equal(byAnotherProgram ? 0 : 1, app.Notifications.Information.Count);
        });

        /// <summary>A backup reads the other list when the torrents have stopped, for a little longer than this program waits.</summary>
        [Fact]
        public Task StopAllAndSaveDoesNotReplaceWhatItCannotRead() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var goodbye = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? goodbye.Task : Task.CompletedTask;
            var torrents = await app.AddAsync("one.iso", "two.iso");
            torrents[0].Start();
            await TestApp.WaitUntilAsync(() => torrents[0].State == TorrentSessionState.Downloading);
            var path = app.Files.SessionTarget = Path.Combine(app.Folder, "a.session");
            var stopping = app.ViewModel.StopAllAndSaveSessionCommand.ExecuteAsync(null);
            SessionFile.Save(path, new SessionDocument { Torrents = [torrents[1].ToSessionEntry()] });

            var backup = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            var end = Task.Delay(1050, TestContext.Current.CancellationToken).ContinueWith(_ => backup.Dispose(), TaskScheduler.Default);
            goodbye.SetResult();
            await stopping;
            await end;

            Assert.Equal("two.iso", Assert.Single(SessionFile.Load(path).Torrents).Name);
            Assert.Empty(app.Notifications.Information);
        });

        [Fact]
        public Task StopAllAndSaveSavesWhenTheFileWasInUseAtFirst() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var goodbye = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? goodbye.Task : Task.CompletedTask;
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);
            var path = app.Files.SessionTarget = Path.Combine(app.Folder, "a.session");
            SessionFile.Save(path, new SessionDocument());
            Task stopping;
            using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None))
            {
                stopping = app.ViewModel.StopAllAndSaveSessionCommand.ExecuteAsync(null);
            }

            goodbye.SetResult();
            await stopping;

            Assert.Equal("one.iso", Assert.Single(SessionFile.Load(path).Torrents).Name);
            Assert.Equal("Session saved: a.session", Assert.Single(app.Notifications.Information));
            Assert.Empty(app.Notifications.Warnings);
        });

        /// <summary>The drive is gone when the torrents have stopped, or something else is the matter with it.</summary>
        [Fact]
        public Task StopAllAndSaveSaysSoWhenTheFileIsGoneAndCannotBeWritten() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var goodbye = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? goodbye.Task : Task.CompletedTask;
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);
            var path = app.Files.SessionTarget = Path.Combine(app.Folder, "a.session");
            var stopping = app.ViewModel.StopAllAndSaveSessionCommand.ExecuteAsync(null);

            File.Delete(path);
            Directory.CreateDirectory(path + ".tmp");
            goodbye.SetResult();
            await stopping;

            Assert.StartsWith("Could not save: ", Assert.Single(app.Notifications.Warnings), StringComparison.Ordinal);
            Assert.Empty(app.Notifications.Information);
        });

        [Fact]
        public Task SettingsThatCannotBeSavedAreReportedOnce() => UiThread.Run(() =>
        {
            using var app = new TestApp();
            var temporary = Directory.CreateDirectory(app.Store.FilePath + ".tmp");

            app.ViewModel.ApplySettings(app.ViewModel.Settings with { Use24HourTime = true });
            app.ViewModel.ApplySettings(app.ViewModel.Settings with { Use24HourTime = false });
            Assert.StartsWith("Could not save: ", Assert.Single(app.Notifications.Warnings), StringComparison.Ordinal);

            temporary.Delete();
            app.ViewModel.ApplySettings(app.ViewModel.Settings with { Use24HourTime = true });
            Assert.Single(app.Notifications.Warnings);
            Assert.True(app.Store.Load().Use24HourTime);
        });

        /// <summary>.NET locks a file against its own programs everywhere, also where the system does not.</summary>
        private static FileStream KeepFromBeingRead(string path) => new(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
    }
}
