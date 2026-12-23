namespace RatioMaster.App.Tests.Fakes
{
    using System.Diagnostics;

    using RatioMaster.App.Services;
    using RatioMaster.App.ViewModels;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.MemoryScan;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tests.Torrents;
    using RatioMaster.Core.Updates;

    /// <summary>
    /// The main window's view model with a folder of its own for the settings and the session, a tracker that answers
    /// from memory and dialogs answered by the test. Use it inside <see cref="UiThread"/>.
    /// </summary>
    internal sealed class TestApp : IDisposable
    {
        private bool isDisposed;

        public TestApp(Func<AppSettings, AppSettings>? configure = null)
        {
            this.Folder = Directory.CreateTempSubdirectory("ratiomaster-app-").FullName;
            this.Store = new SettingsStore(Path.Combine(this.Folder, "config", "settings.json"));
            var settings = new AppSettings
            {
                CheckForUpdatesOnStartup = false,
                DefaultTorrentSettings = new TorrentSettings { UseTcpListener = false, RequestScrape = false },
            };
            this.Store.Save(configure?.Invoke(settings) ?? settings);
            this.ViewModel = this.CreateViewModel();
        }

        public string Folder { get; }

        public SettingsStore Store { get; private set; }

        /// <summary>Gets or sets what happens before the settings are saved (a slow disk).</summary>
        public Action? BeforeSaving { get; set; }

        public string LastSessionFile => Path.Combine(this.Folder, "config", AppPaths.LastSessionFileName);

        public FakeTrackerClient Tracker { get; } = new();

        public FakeDialogService Dialogs { get; } = new();

        public FakeFileDialogService Files { get; } = new();

        public FakeClipboardService Clipboard { get; } = new();

        public FakeUrlLauncher Launcher { get; } = new();

        public FakeNotificationService Notifications { get; } = new();

        public FakeUpdateServer UpdateServer { get; } = new();

        public FakeLocalIpProvider LocalIp { get; } = new();

        public MainWindowViewModel ViewModel { get; private set; }

        /// <summary>Waits for something another thread does; fails the test when it does not happen.</summary>
        public static async Task WaitUntilAsync(Func<bool> condition)
        {
            // Far more than is needed, for when the computer that runs the tests is busy.
            for (var time = Stopwatch.StartNew(); time.Elapsed < TimeSpan.FromMinutes(1) && !condition();)
            {
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }

            Assert.True(condition(), "It did not happen within a minute.");
        }

        /// <summary>Starts the program again with the same settings and session files.</summary>
        public MainWindowViewModel Restart()
        {
            this.Store = new SettingsStore(this.Store.FilePath);
            return this.ViewModel = this.CreateViewModel();
        }

        /// <summary>Writes a .torrent file; different names give different torrents.</summary>
        public string WriteTorrent(string name = "ubuntu.iso", long length = 1_000_000_000, string? announce = TorrentBuilder.DefaultAnnounce, params string[] trackers)
        {
            var root = TorrentBuilder.Root(TorrentBuilder.SingleFileInfo(name, length, 4 * 1024 * 1024), announce);
            if (trackers.Length > 0)
            {
                var tiers = new Core.Bencode.BencodeList();
                foreach (var tracker in trackers)
                {
                    tiers.Add(new Core.Bencode.BencodeList([new Core.Bencode.BencodeString(tracker)]));
                }

                root.Set("announce-list", tiers);
            }

            var path = Path.Combine(this.Folder, name + ".torrent");
            File.WriteAllBytes(path, root.ToBytes());
            return path;
        }

        /// <summary>Adds torrents without the Add dialog and without starting them.</summary>
        public async Task<IReadOnlyList<TorrentItemViewModel>> AddAsync(params string[] names)
        {
            var before = this.ViewModel.Torrents.Count;
            this.ViewModel.ApplySettings(this.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false });
            await this.ViewModel.AddTorrentsAsync([.. names.Select(name => this.WriteTorrent(name))], forceDialog: false);
            return [.. this.ViewModel.Torrents.Skip(before)];
        }

        public void Dispose()
        {
            this.isDisposed = true;
            foreach (var torrent in this.ViewModel.Torrents)
            {
                _ = torrent.StopAsync();
            }

            try
            {
                Directory.Delete(this.Folder, recursive: true);
            }
            catch (IOException)
            {
                // Something still has a file open; the system clears its temporary files.
            }
        }

        private MainWindowViewModel CreateViewModel()
        {
            var factory = new TorrentSessionFactory(
                ClientProfileCatalog.Load(),
                this.Tracker,
                new ClientValueScanner(new FakeProcessMemoryScanner([], canOpen: false)),
                this.LocalIp,
                new DeterministicRandomSource(1));
            return new MainWindowViewModel(
                factory,
                new StoreOnDisk(this),
                this.Dialogs,
                this.Files,
                this.Clipboard,
                this.Launcher,
                this.Notifications,
                new AvaloniaDispatcher(),
                this.LocalIp,
                new UpdateChecker(new HttpClient(this.UpdateServer)));
        }

        /// <summary>
        /// Writes nothing after the test: what the program still does then, such as saving the port of a torrent that has just
        /// started, would make the deleted folder again.
        /// </summary>
        private sealed class StoreOnDisk(TestApp app) : ISettingsStore
        {
            public string FilePath => app.Store.FilePath;

            public FileProblem? LoadError => app.Store.LoadError;

            public AppSettings Load() => app.Store.Load();

            public void Save(AppSettings settings)
            {
                if (!app.isDisposed)
                {
                    app.BeforeSaving?.Invoke();
                    app.Store.Save(settings);
                }
            }

            public SessionDocument? LoadLastSession(out FileProblem? problem) => app.Store.LoadLastSession(out problem);

            public void SaveLastSession(SessionDocument session)
            {
                if (!app.isDisposed)
                {
                    app.Store.SaveLastSession(session);
                }
            }
        }
    }
}
