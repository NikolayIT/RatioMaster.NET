namespace RatioMaster.App.Tests.ViewModels
{
    using System.Collections.Specialized;
    using System.IO.Pipes;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Torrents;
    using RatioMaster.Core.Tracker;

    /// <summary>The commands on the list of torrents, and what the list shows.</summary>
    public sealed class TorrentListTests
    {
        [Fact]
        public Task ACommandIsThereOnlyWhenItCanDoSomething() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var list = app.ViewModel;
            Assert.Equal(string.Empty, Available(list));

            var torrents = await app.AddAsync("one.iso", "two.iso");
            list.SetSelection([]);
            list.SelectedTorrent = null;
            Assert.Equal("StartAll List", Available(list));

            list.SelectedTorrent = torrents[0];
            list.SetSelection([torrents[0]]);
            Assert.Equal("Start StartAll Selection List", Available(list));

            // An update can be asked for once the tracker has answered.
            var answer = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (_, _) => answer.Task;
            torrents[0].Start();
            await TestApp.WaitUntilAsync(() => Available(list) == "Stop StartAll StopAll Selection List");
            answer.SetResult();
            await TestApp.WaitUntilAsync(() => Available(list) == "Stop Update StartAll StopAll UpdateAll Selection List");
            list.SetSelection([torrents[0], torrents[1]]);
            Assert.Equal("Start Stop Update StartAll StopAll UpdateAll Selection List", Available(list));

            await list.StopAllCommand.ExecuteAsync(null);
            await TestApp.WaitUntilAsync(() => Available(list) == "Start StartAll Selection List");

            await list.RemoveSelectedCommand.ExecuteAsync(null);
            Assert.Equal(string.Empty, Available(list));
        });

        /// <summary>What is behind a "#" is not sent, so the two would announce to one tracker.</summary>
        [Fact]
        public Task ATorrentIsInTheListOnceForATrackerWithAndWithoutALabel() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("one.iso");
            app.WriteTorrent("one.iso", announce: TorrentBuilder.DefaultAnnounce + "#second");

            await app.ViewModel.AddTorrentsAsync([Path.Combine(app.Folder, "one.iso.torrent")], forceDialog: false);

            Assert.Single(app.ViewModel.Torrents);
        });

        [Fact]
        public Task ATorrentCanBeStoppedWhileAnotherIsStillStopping() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrents = await StartAsync(app, "one.iso", "two.iso");
            var release = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? release.Task : Task.CompletedTask;

            app.ViewModel.SetSelection([torrents[0]]);
            var first = app.ViewModel.StopSelectedCommand.ExecuteAsync(null);
            await TestApp.WaitUntilAsync(() => torrents[0].State == TorrentSessionState.Stopping);

            app.ViewModel.SetSelection([torrents[1]]);
            Assert.True(app.ViewModel.StopSelectedCommand.CanExecute(null));
            var second = app.ViewModel.StopSelectedCommand.ExecuteAsync(null);
            await TestApp.WaitUntilAsync(() => torrents[1].State == TorrentSessionState.Stopping);

            release.SetResult();
            await Task.WhenAll(first, second);
            Assert.All(torrents, t => Assert.Equal(TorrentSessionState.Stopped, t.State));
        });

        [Fact]
        public Task RemovedTorrentsLeaveAtOnceAndQuittingWaitsForTheirGoodbye() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrents = await StartAsync(app, "one.iso", "two.iso", "three.iso");
            var release = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (kind, _) => kind == TrackerEvent.Stopped ? release.Task : Task.CompletedTask;

            app.ViewModel.SetSelection([torrents[0], torrents[1]]);
            await app.ViewModel.RemoveSelectedCommand.ExecuteAsync(null);

            Assert.Equal([torrents[2]], app.ViewModel.Torrents);
            Assert.Same(torrents[2], app.ViewModel.SelectedTorrent);
            Assert.Equal(1, torrents[2].Index);
            Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);

            var quit = app.ViewModel.ShutdownAsync(TimeSpan.FromMinutes(1));
            await TestApp.WaitUntilAsync(() => app.Tracker.Announces.Count(a => a.Event == TrackerEvent.Stopped) == 3);
            await Task.Delay(100, TestContext.Current.CancellationToken);
            Assert.False(quit.IsCompleted);
            release.SetResult();
            await quit;
        });

        [Fact]
        public Task AFilteredListFollowsTheStatesOfTheTorrents() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrents = await StartAsync(app, "one.iso", "two.iso");
            app.ViewModel.Filter = TorrentFilter.Running;
            Assert.Equal(2, app.ViewModel.TorrentsView.Count);
            Assert.Equal("Torrents: 2 (2 running)", app.ViewModel.ListSummary);

            await torrents[0].StopAsync();
            await TestApp.WaitUntilAsync(() => app.ViewModel.TorrentsView.Count == 1);
            Assert.Equal("Torrents: 1 (1 running)", app.ViewModel.ListSummary);
            app.ViewModel.Filter = TorrentFilter.Stopped;
            Assert.Same(torrents[0], Assert.Single(app.ViewModel.TorrentsView.Cast<object>()));
            Assert.Equal("Torrents: 1 (0 running)", app.ViewModel.ListSummary);
            app.ViewModel.Tick();
            Assert.Equal("Torrents: 2 (1 running)", app.ViewModel.StatusSummary);

            // An announce does not take a torrent off the list of those downloading.
            app.ViewModel.Filter = TorrentFilter.Downloading;
            var release = new TaskCompletionSource();
            app.Tracker.BeforeAnswer = (_, _) => release.Task;
            torrents[1].UpdateNow();
            await TestApp.WaitUntilAsync(() => torrents[1].State == TorrentSessionState.Updating);
            app.ViewModel.Tick();
            Assert.Same(torrents[1], Assert.Single(app.ViewModel.TorrentsView.Cast<object>()));
            release.SetResult();
        });

        [Fact]
        public Task ASearchFollowsANewName() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso", "two.iso"))[0];
            app.ViewModel.SearchText = "one";
            Assert.Same(torrent, Assert.Single(app.ViewModel.TorrentsView.Cast<object>()));

            app.ViewModel.SelectedTorrent = torrent;
            app.Dialogs.Text = "three";
            await app.ViewModel.RenameSelectedCommand.ExecuteAsync(null);
            app.ViewModel.Tick();
            Assert.Empty(app.ViewModel.TorrentsView);
        });

        [Fact]
        public Task ANewNameIsTheNameOfTheSavedLogToo() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            app.ViewModel.SelectedTorrent = torrent;
            app.Dialogs.Text = "two";
            await app.ViewModel.RenameSelectedCommand.ExecuteAsync(null);
            await torrent.Log.SaveCommand.ExecuteAsync(null);
            Assert.Equal("two.log", app.Files.SuggestedName);
        });

        [Fact]
        public Task TheLogHasOneSwitchInBothPlaces() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Log.IsEnabled = false;
            Assert.False(torrent.Settings.EnableLog);
            Assert.False(torrent.CurrentSettings.EnableLog);

            // Without a log, only errors get into it.
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);
            app.ViewModel.Tick();
            Assert.Empty(torrent.Log.Entries);

            torrent.Settings.EnableLog = true;
            Assert.False(torrent.Log.IsEnabled);
            torrent.ApplySettings();
            Assert.True(torrent.Log.IsEnabled);
            torrent.UpdateNow();
            await TestApp.WaitUntilAsync(() =>
            {
                torrent.Refresh();
                return torrent.Log.Entries.Count > 0;
            });
        });

        [Fact]
        public Task TheSettingsAreLockedAsSoonAsTheTorrentStarts() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            Assert.False(torrent.Settings.IsLocked);

            torrent.Start();
            Assert.True(torrent.Settings.IsLocked);

            await torrent.StopAsync();
            Assert.False(torrent.Settings.IsLocked);
        });

        [Fact]
        public Task StartingNamesTheTorrentsThatCannotStart() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrents = await app.AddAsync("one.iso", "two.iso", "three.iso", "four.iso", "five.iso");
            foreach (var torrent in torrents.Skip(1))
            {
                torrent.Settings.UploadKb = null;
            }

            app.ViewModel.StartAllCommand.Execute(null);

            Assert.True(torrents[0].IsRunning);
            Assert.All(torrents.Skip(1), t => Assert.False(t.IsRunning));
            var lines = Assert.Single(app.Notifications.Warnings).Split(Environment.NewLine);
            Assert.Equal(["Could not start torrent: two.iso: Upload (kB/s): enter a value.", "three.iso: Upload (kB/s): enter a value.", "four.iso: Upload (kB/s): enter a value.", "... (+1)"], lines);
        });

        /// <summary>The defaults were changed by hand, or come from an old version.</summary>
        [Fact]
        public Task ANewTorrentThatCannotStartIsNamedToo() => UiThread.Run(async () =>
        {
            using var app = new TestApp(settings => settings with
            {
                AddTorrentsWithoutDialog = true,
                StartTorrentsImmediately = true,
                DefaultTorrentSettings = settings.DefaultTorrentSettings with { Proxy = new ProxySettings { Type = ProxyType.Socks5 } },
            });

            await app.ViewModel.AddTorrentsAsync([app.WriteTorrent("one.iso")], forceDialog: false);

            Assert.False(Assert.Single(app.ViewModel.Torrents).IsRunning);
            Assert.Equal("Could not start torrent: one.iso: Proxy \u2013 Host: enter a value.", Assert.Single(app.Notifications.Warnings));
        });

        [Fact]
        public Task ALateChangeOfAnOldRunDoesNotTouchTheNewOne() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await StartAsync(app, "one.iso"))[0];

            // Its last states are posted to this thread, which only gets to them after the new run has begun.
            await Task.Run(torrent.StopInBackgroundAsync, TestContext.Current.CancellationToken);
            torrent.Refresh();
            torrent.Start();
            Assert.Equal(TorrentSessionState.Starting, torrent.State);
            await TestApp.WaitUntilAsync(() => torrent.State is not TorrentSessionState.Starting);
            Assert.Equal(TorrentSessionState.Downloading, torrent.State);
        });

        [Fact]
        public Task AnythingThatHasTorrentsCanBeDroppedOnTheWindow() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            app.ViewModel.ApplySettings(app.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false });
            var one = app.WriteTorrent("one.iso");
            var folder = Directory.CreateDirectory(Path.Combine(app.Folder, "folder.torrent")).FullName;
            File.Move(app.WriteTorrent("two.iso"), Path.Combine(folder, "two.iso.torrent"));
            File.Move(app.WriteTorrent("three.iso"), Path.Combine(folder, "three.iso.torrent"));
            var empty = Directory.CreateDirectory(Path.Combine(app.Folder, "empty")).FullName;

            await app.ViewModel.OpenFilesAsync([one, folder, empty, Path.Combine(app.Folder, "readme.txt")]);
            Assert.Equal(["one.iso", "three.iso", "two.iso"], app.ViewModel.Torrents.Select(t => t.DisplayName));
            Assert.Equal($"Could not add torrent: There are no .torrent files in {empty}.", Assert.Single(app.Notifications.Warnings));

            app.Notifications.Warnings.Clear();
            await app.ViewModel.OpenFilesAsync([Path.Combine(app.Folder, "readme.txt")]);
            Assert.Equal("Could not add torrent: Drop a .torrent or .session file here, or press Ctrl+O", Assert.Single(app.Notifications.Warnings));
        });

        /// <summary>A pipe is as slow as a drive that has to wake up first, and as patient.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task TheWindowDoesNotWaitForASlowDrive(bool withDialog) => UiThread.Run(async () =>
        {
            if (!OperatingSystem.IsWindows())
            {
                // A pipe is no file there.
                return;
            }

            using var app = new TestApp(settings => settings with { AddTorrentsWithoutDialog = !withDialog, StartTorrentsImmediately = false });
            app.Dialogs.OnShow = dialog => ((AddTorrentViewModel)dialog).AddCommand.Execute(null);
            var name = $"rm-{Guid.NewGuid():N}.torrent";
            using var drive = new NamedPipeServerStream(name, PipeDirection.Out, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
            using var patience = new CancellationTokenSource(TimeSpan.FromMinutes(1));
            using var giveUp = patience.Token.Register(drive.Dispose);

            var adding = app.ViewModel.AddTorrentsAsync([@"\\.\pipe\" + name], forceDialog: false);
            await drive.WaitForConnectionAsync(patience.Token);
            Assert.False(adding.IsCompleted);

            await drive.WriteAsync(File.ReadAllBytes(app.WriteTorrent("slow.iso")), patience.Token);
            drive.Dispose();
            await adding;
            Assert.Equal("slow.iso", Assert.Single(app.ViewModel.Torrents).DisplayName);
        });

        [Theory]
        [InlineData("a file")]
        [InlineData("a folder")]
        [InlineData("a dropped folder")]
        public Task TorrentsGetTheDefaultsOfWhenTheyWereAdded(string what) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var before = app.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false };
            app.ViewModel.ApplySettings(before);
            var path = app.WriteTorrent("one.iso");
            app.Files.Folder = Path.GetDirectoryName(path)!;
            var adding = what switch
            {
                "a file" => app.ViewModel.AddTorrentsAsync([path], forceDialog: false),
                "a folder" => app.ViewModel.AddFolderCommand.ExecuteAsync(null),
                _ => app.ViewModel.OpenFilesAsync([app.Files.Folder]),
            };

            // The files are found and read in the background, and what comes after that waits for this thread.
            app.ViewModel.ApplySettings(before with { AddTorrentsWithoutDialog = false, StartTorrentsImmediately = true, DefaultTorrentSettings = before.DefaultTorrentSettings with { UploadRateBytes = 1 } });
            await adding;

            var torrent = Assert.Single(app.ViewModel.Torrents);
            Assert.False(torrent.IsRunning);
            Assert.Equal(before.DefaultTorrentSettings.UploadRateBytes, torrent.CurrentSettings.UploadRateBytes);
        });

        [Fact]
        public Task ManyFilesThatAreNoTorrentsGiveOneMessage() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            app.ViewModel.ApplySettings(app.ViewModel.Settings with { AddTorrentsWithoutDialog = true });
            var paths = Enumerable.Range(1, 6).Select(i => Path.Combine(app.Folder, $"{i}.torrent")).ToList();
            paths.ForEach(path => File.WriteAllText(path, "no torrent"));

            await app.ViewModel.AddTorrentsAsync(paths, forceDialog: false);

            var lines = Assert.Single(app.Notifications.Warnings).Split(Environment.NewLine);
            Assert.Equal(4, lines.Length);
            Assert.Equal("... (+3)", lines[3]);
        });

        [Fact]
        public Task ATorrentWithAUdpTrackerFirstGetsItsHttpTracker() => UiThread.Run(async () =>
        {
            const string http = "https://tracker.example.org/announce";
            using var app = new TestApp();
            var path = app.WriteTorrent("one.iso", 1000, "udp://tracker.example.org:80/announce", "udp://other.example.org:80", http);

            var dialog = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: false);
            await dialog.AddFilesAsync([path]);
            Assert.Equal(http, dialog.TrackerUrl);
            Assert.Null(dialog.TrackerWarning);
            await dialog.AddFilesAsync([app.WriteTorrent("two.iso")]);
            Assert.Null(dialog.TrackerWarning);
            dialog.AddCommand.Execute(null);
            Assert.Equal(http, (await dialog.Result)![0].Descriptor.TrackerUrl);

            app.ViewModel.ApplySettings(app.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false });
            await app.ViewModel.AddTorrentsAsync([path], forceDialog: false);
            Assert.Equal(http, Assert.Single(app.ViewModel.Torrents).TrackerUrl);
        });

        [Fact]
        public Task AnEmptiedBoxStandsForWhatTheTorrentHas() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var dialog = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: false);
            await dialog.AddFilesAsync([app.WriteTorrent("one.iso", announce: "http://own.test/announce")]);
            dialog.TrackerUrl = "udp://other.test:80";
            Assert.NotNull(dialog.TrackerWarning);

            dialog.TrackerUrl = " ";
            dialog.DisplayName = string.Empty;
            Assert.Null(dialog.TrackerWarning);

            dialog.AddCommand.Execute(null);
            var request = Assert.Single((await dialog.Result)!);
            Assert.Equal(("one.iso", "http://own.test/announce"), (request.DisplayName, request.Descriptor.TrackerUrl));
        });

        [Fact]
        public Task TheAddDialogTakesATorrentOnceForEachTracker() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var here = app.WriteTorrent("one.iso", announce: "http://here.test/announce");
            var copy = Path.Combine(app.Folder, "copy.torrent");
            File.Move(here, copy);
            here = app.WriteTorrent("one.iso", announce: "http://here.test/announce");
            var there = Path.Combine(app.Folder, "there.torrent");
            File.Move(here, there);
            File.Move(app.WriteTorrent("one.iso", announce: "http://there.test/announce"), here);

            var dialog = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: false);
            await dialog.AddFilesAsync([copy, there, here]);
            dialog.AddCommand.Execute(null);

            Assert.Equal(["http://here.test/announce", "http://there.test/announce"], (await dialog.Result)!.Select(r => r.Descriptor.TrackerUrl));

            // The list would take only one of them.
            dialog = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: false);
            await dialog.AddFilesAsync([copy]);
            dialog.TrackerUrl = "http://there.test/announce";
            await dialog.AddFilesAsync([here, copy]);
            dialog.AddCommand.Execute(null);
            Assert.Equal("http://there.test/announce", Assert.Single((await dialog.Result)!).Descriptor.TrackerUrl);
        });

        [Fact]
        public Task WhatIsTypedInForATorrentStaysWhenMoreAreAdded() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var one = app.WriteTorrent("one.iso");
            var dialog = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: false);
            await dialog.AddFilesAsync([one]);
            dialog.DisplayName = "mine";
            dialog.TrackerUrl = " http://mine.test/announce ";

            // Nothing new in these.
            await dialog.AddFilesAsync([one, Path.Combine(app.Folder, "missing.torrent")]);
            Assert.Equal(("mine", " http://mine.test/announce "), (dialog.DisplayName, dialog.TrackerUrl));

            await dialog.AddFilesAsync([app.WriteTorrent("two.iso", announce: "http://two.test/announce")]);
            Assert.Equal(["mine", "two.iso"], dialog.Torrents.Select(t => t.Name));
            dialog.AddCommand.Execute(null);
            Assert.Equal(["mine http://mine.test/announce", "two.iso http://two.test/announce"], (await dialog.Result)!.Select(r => $"{r.DisplayName} {r.Descriptor.TrackerUrl}"));
        });

        [Fact]
        public Task TheAddDialogLooksForMoreTorrentsWhereTheLastOnesWere() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var dialog = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: false);
            await dialog.AddFilesAsync([app.WriteTorrent("one.iso")]);
            app.Files.TorrentFiles = [app.WriteTorrent("two.iso"), .. Enumerable.Range(1, 9).Select(i => Path.Combine(app.Folder, $"missing{i}.torrent"))];

            await dialog.BrowseCommand.ExecuteAsync(null);

            Assert.Equal(app.Folder, app.Files.StartDirectory);
            Assert.Equal(["one.iso", "two.iso"], dialog.Torrents.Select(t => t.Name));
            Assert.Equal(4, dialog.Error!.Split(Environment.NewLine).Length);
            Assert.EndsWith("... (+6)", dialog.Error, StringComparison.Ordinal);
        });

        [Fact]
        public Task TheLocalIpFollowsTheNetwork() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            app.LocalIp.Ip = "127.0.0.1";
            await app.ViewModel.InitializeAsync();
            Assert.Equal("127.0.0.1", app.ViewModel.LocalIpText);

            app.LocalIp.Ip = "192.168.1.5";
            await TestApp.WaitUntilAsync(() =>
            {
                app.ViewModel.Tick();
                return app.ViewModel.LocalIpText == "192.168.1.5";
            });
        });

        [Fact]
        public Task HiddenDetailsStayHiddenAtTheNextStart() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.ViewModel.InitializeAsync();
            Assert.True(app.ViewModel.IsDetailsPaneVisible);
            app.ViewModel.ToggleDetailsPaneCommand.Execute(null);

            var restarted = app.Restart();
            await restarted.InitializeAsync();
            Assert.False(restarted.IsDetailsPaneVisible);
        });

        [Fact]
        public Task TheSettingsDialogLeavesAloneWhatChangedMeanwhile() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            app.Dialogs.OnShow = dialog =>
            {
                app.ViewModel.ApplySettings(app.ViewModel.Settings with { SkippedVersion = "9999", DetailsPaneHeight = 222 });
                var settings = Assert.IsType<SettingsViewModel>(dialog);
                settings.Use24HourTime = true;
                settings.SaveCommand.Execute(null);
            };

            await app.ViewModel.OpenSettingsCommand.ExecuteAsync(null);

            Assert.True(app.ViewModel.Settings.Use24HourTime);
            Assert.Equal("9999", app.ViewModel.Settings.SkippedVersion);
            Assert.Equal(222, app.ViewModel.Settings.DetailsPaneHeight);
        });

        [Fact]
        public Task ANewTimeFormatShowsAtOnceInTheOpenDetails() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.ViewModel.InitializeAsync();
            var torrent = (await StartAsync(app, "one.iso"))[0];
            app.ViewModel.SelectedTorrent = torrent;
            app.ViewModel.Tick();
            var lines = torrent.Log.Entries.ToList();
            var exchanges = torrent.Tracker.Exchanges.ToList();
            Assert.NotEmpty(lines);
            Assert.NotEmpty(exchanges);

            var shownAgain = 0;
            torrent.Log.Entries.CollectionChanged += (_, e) => shownAgain += e.Action == NotifyCollectionChangedAction.Reset ? 1 : 0;
            torrent.Tracker.Exchanges.CollectionChanged += (_, e) => shownAgain += e.Action == NotifyCollectionChangedAction.Reset ? 1 : 0;
            foreach (var use24HourTime in new[] { true, true, false })
            {
                app.Dialogs.OnShow = dialog =>
                {
                    ((SettingsViewModel)dialog).Use24HourTime = use24HourTime;
                    ((SettingsViewModel)dialog).SaveCommand.Execute(null);
                };
                await app.ViewModel.OpenSettingsCommand.ExecuteAsync(null);
                Assert.Equal(use24HourTime ? 2 : 4, shownAgain);
            }

            Assert.Equal(lines, torrent.Log.Entries);
            Assert.Equal(exchanges, torrent.Tracker.Exchanges);
        });

        [Fact]
        public Task AnUpdateFoundAtTheStartDoesNotInterrupt() => UiThread.Run(async () =>
        {
            using var app = new TestApp(settings => settings with { CheckForUpdatesOnStartup = true });
            app.UpdateServer.Version = "9999";
            app.Dialogs.CanInterrupt = false;
            await app.ViewModel.InitializeAsync();
            await TestApp.WaitUntilAsync(() => app.ViewModel.UpdateMessage is not null);
            Assert.Empty(app.Dialogs.Shown);

            // The link in the status bar opens it, and a version that is skipped is not offered there any more.
            app.Dialogs.OnShow = dialog => ((NewVersionViewModel)dialog).SkipCommand.Execute(null);
            await app.ViewModel.CheckForUpdatesCommand.ExecuteAsync(null);
            Assert.Single(app.Dialogs.Shown);
            Assert.Null(app.ViewModel.UpdateMessage);
            Assert.Equal("9999", app.ViewModel.Settings.SkippedVersion);
        });

        [Fact]
        public Task TheProgressShowsWhereTheNextStartGoesOnFrom() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Settings.FinishedPercent = 40;
            torrent.ApplySettings();
            Assert.Equal(40, torrent.Progress);

            torrent.Settings.UploadKb = 1000;
            torrent.Start();
            await TestApp.WaitUntilAsync(() =>
            {
                torrent.Refresh();
                return torrent.Uploaded > 0;
            });
            await torrent.StopAsync();
            Assert.InRange(torrent.Progress, 40, 41);

            // What the last run ended with must not come back over it.
            torrent.Settings.FinishedPercent = 100;
            torrent.ApplySettings();
            app.ViewModel.Tick();
            Assert.Equal(100, torrent.Progress);
            app.ViewModel.Filter = TorrentFilter.Downloading;
            torrent.Start();
            Assert.Equal((100, 0), (torrent.Progress, torrent.Uploaded));
            app.ViewModel.Tick();
            Assert.Empty(app.ViewModel.TorrentsView);
        });

        /// <summary>The next look at the torrent, up to a second later, put how far the last run had got in its place.</summary>
        [Fact]
        public Task WhatIsTypedInAfterATorrentStoppedByItselfStays() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Settings.DownloadKb = 10_000;
            torrent.Settings.StopType = StopConditionType.AfterSeconds;
            torrent.Settings.StopValue = 2;
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Stopped);
            Assert.InRange(torrent.Settings.FinishedPercent ?? 0, 0.5m, 99);

            torrent.Settings.FinishedPercent = 50;
            torrent.ApplySettings();
            torrent.Refresh();

            Assert.Equal(50, torrent.Settings.FinishedPercent);
            Assert.Equal(50, torrent.CurrentSettings.FinishedPercent);
        });

        [Fact]
        public Task ASpeedForAllReplacesTheOnesDrawnAtRandom() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            torrent.Settings.UploadKb = 60;
            torrent.Settings.UploadRandomEnabled = false;
            torrent.Settings.NextUpdateRandomUpload = true;
            torrent.Settings.NextUpdateUploadMinKb = torrent.Settings.NextUpdateUploadMaxKb = 200;
            torrent.Start();
            await TestApp.WaitUntilAsync(() => torrent.State == TorrentSessionState.Downloading);
            torrent.UpdateNow();
            await WaitForSpeedAsync(200);

            app.Dialogs.Number = 60;
            await app.ViewModel.SetUploadSpeedForAllCommand.ExecuteAsync(null);
            await WaitForSpeedAsync(60);

            Task WaitForSpeedAsync(int kb) => TestApp.WaitUntilAsync(() =>
            {
                torrent.Refresh();
                return torrent.UploadRate == kb * 1024;
            });
        });

        private static async Task<IReadOnlyList<TorrentItemViewModel>> StartAsync(TestApp app, params string[] names)
        {
            var torrents = await app.AddAsync(names);
            foreach (var torrent in torrents)
            {
                torrent.Start();
            }

            await TestApp.WaitUntilAsync(() => torrents.All(t => t.State == TorrentSessionState.Downloading));
            return torrents;
        }

        /// <summary>The commands that can be used now, those that always go together under one name.</summary>
        private static string Available(MainWindowViewModel list)
        {
            var groups = new (string Name, System.Windows.Input.ICommand[] Commands)[]
            {
                ("Start", [list.StartSelectedCommand]),
                ("Stop", [list.StopSelectedCommand]),
                ("Update", [list.UpdateSelectedCommand]),
                ("StartAll", [list.StartAllCommand]),
                ("StopAll", [list.StopAllCommand]),
                ("UpdateAll", [list.UpdateAllCommand]),
                ("Selection", [list.RemoveSelectedCommand, list.RenameSelectedCommand, list.CopyInfoHashCommand, list.UseSelectedAsDefaultsCommand]),
                ("List", [list.SaveSessionCommand, list.StopAllAndSaveSessionCommand, list.SetUploadSpeedForAllCommand, list.SetDownloadSpeedForAllCommand, list.ClearAllLogsCommand]),
            };
            var available = new List<string>();
            foreach (var (name, commands) in groups)
            {
                Assert.Single(commands.Select(c => c.CanExecute(null)).Distinct());
                if (commands[0].CanExecute(null))
                {
                    available.Add(name);
                }
            }

            return string.Join(' ', available);
        }
    }
}
