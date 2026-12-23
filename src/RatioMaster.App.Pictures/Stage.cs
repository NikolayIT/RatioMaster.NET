namespace RatioMaster.App.Pictures
{
    using System.Diagnostics;

    using RatioMaster.App.Services;
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.MemoryScan;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;
    using RatioMaster.Core.Tests.Fakes;
    using RatioMaster.Core.Tests.Torrents;
    using RatioMaster.Core.Updates;

    /// <summary>
    /// What the views show: made torrents, a tracker that answers from memory, and settings in a folder that is deleted at the
    /// end. Nothing of it is the user's, and nothing is sent anywhere.
    /// </summary>
    internal sealed class Stage : IAsyncDisposable
    {
        public const string Announce = "https://tracker.example.org/announce";

        /// <summary>What the tracker says when it does not want a torrent.</summary>
        public const string Refusal = "torrent not registered with this tracker";

        private const int PieceLength = 4 * 1024 * 1024;

        private readonly string folder = Directory.CreateTempSubdirectory("ratiomaster-pictures-").FullName;
        private readonly string torrents;
        private readonly SettingsStore store;
        private readonly TorrentSettings defaults = new() { UseTcpListener = false };
        private readonly FakeLocalIpProvider localIp = new() { Ip = "192.168.1.20" };
        private MainWindowViewModel? running;

        public Stage(string? torrents)
        {
            this.torrents = torrents ?? this.folder;
            this.store = new SettingsStore(Path.Combine(this.folder, "config", "settings.json"));
            this.store.Save(new AppSettings
            {
                CheckForUpdatesOnStartup = false,
                RestoreLastSessionOnStartup = false,
                AddTorrentsWithoutDialog = true,
                StartTorrentsImmediately = false,
                DefaultTorrentSettings = this.defaults,
            });
        }

        public ClientProfileCatalog Catalog { get; } = ClientProfileCatalog.Load();

        public FakeTrackerClient Tracker { get; } = new() { Complete = 1482, Incomplete = 37 };

        public FakeUrlLauncher Launcher { get; } = new();

        /// <summary>Waits for something the torrents do in the background.</summary>
        public static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (var time = Stopwatch.StartNew(); !condition();)
            {
                if (time.Elapsed > TimeSpan.FromMinutes(1))
                {
                    throw new TimeoutException("The torrents did not get to where they should be within a minute.");
                }

                await Task.Delay(10);
            }
        }

        /// <summary>Ends the program that is running, and creates one as it is after a start, without torrents.</summary>
        public async Task<MainWindowViewModel> StartAsync()
        {
            await this.EndAsync();
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner([], canOpen: false));
            var viewModel = new MainWindowViewModel(
                new TorrentSessionFactory(this.Catalog, this.Tracker, scanner, this.localIp, new DeterministicRandomSource(1)),
                this.store,
                new FakeDialogService(),
                new FakeFileDialogService(),
                new FakeClipboardService(),
                this.Launcher,
                new FakeNotificationService(),
                new AvaloniaDispatcher(),
                this.localIp,
                new UpdateChecker(new HttpClient(new FakeUpdateServer())));
            this.running = viewModel;
            await viewModel.InitializeAsync();
            return viewModel;
        }

        public string PathOf(string file) => Path.Combine(this.torrents, file);

        public string WriteTorrent(string name, long length, string announce = Announce)
        {
            var path = this.PathOf(name + ".torrent");
            File.WriteAllBytes(path, TorrentBuilder.Build(TorrentBuilder.SingleFileInfo(name, length, PieceLength), announce));
            return path;
        }

        public TorrentSettingsViewModel CreateTorrentSettings() => new(this.Catalog, settings: this.defaults);

        public SettingsViewModel CreateSettings() => new(this.store.Load(), this.CreateTorrentSettings(), this.Catalog);

        /// <summary>Creates the dialog that adds torrents, with these files in it.</summary>
        public async Task<AddTorrentViewModel> CreateAddDialogAsync(params string[] files)
        {
            var dialog = new AddTorrentViewModel(this.CreateTorrentSettings(), new FakeFileDialogService(), this.defaults, startImmediately: true);
            await dialog.AddFilesAsync(files);
            return dialog;
        }

        public async ValueTask DisposeAsync()
        {
            await this.EndAsync();
            try
            {
                Directory.Delete(this.folder, recursive: true);
            }
            catch (IOException)
            {
                // Something still has a file open; the system clears its temporary files.
            }
        }

        /// <summary>Quits the program. Until then it saves its session every now and then, also into a folder that is gone.</summary>
        private async Task EndAsync()
        {
            if (this.running is { } program)
            {
                this.running = null;
                await program.ShutdownAsync(TimeSpan.FromSeconds(10));
            }
        }
    }
}
