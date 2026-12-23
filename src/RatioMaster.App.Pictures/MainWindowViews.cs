namespace RatioMaster.App.Pictures
{
    using System.ComponentModel;
    using System.Globalization;

    using Avalonia.Controls;
    using Avalonia.Threading;
    using Avalonia.VisualTree;
    using RatioMaster.App.Converters;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views;
    using RatioMaster.Core.Tracker;

    using CoreStrings = RatioMaster.Core.Resources.Strings;

    /// <summary>The main window: without torrents, with torrents in every state, each of its tabs, and its notices.</summary>
    internal static class MainWindowViews
    {
        private const int General = 0;
        private const int Settings = 1;
        private const int Log = 2;
        private const int Tracker = 3;

        private static readonly string[] TorrentNames =
        [
            "debian-13.2.0-amd64-DVD-1.iso",
            "ubuntu-26.04.1-desktop-amd64.iso",
            "Fedora-Workstation-Live-44.iso",
            "archlinux-2026.12.01-x86_64.iso",
            "LibreOffice_26.8.3_Win_x86-64.msi",
            "Big Buck Bunny (2008) 1080p open movie with a very long name that does not fit into the column.mkv",
        ];

        public static IReadOnlyList<string> Names { get; } =
        [
            "main-empty", "main-general", "main-settings", "main-settings-invalid", "main-log", "main-log-selected", "main-log-filtered",
            "main-tracker", "main-sorted", "main-new-version", "main-error", "main-notices", "main-long-notices",
        ];

        public static async Task TakeAsync(Stage stage, Camera camera)
        {
            if (camera.Wants("main-empty"))
            {
                var window = Open(await stage.StartAsync(), camera);
                await camera.TakeAsync(window, "main-empty");
                window.Close();
            }

            if (Names.Skip(1).Any(camera.Wants))
            {
                var viewModel = await stage.StartAsync();
                var window = Open(viewModel, camera);
                await AddTorrentsAsync(stage, viewModel);
                await TakeTabsAsync(viewModel, window, camera);
                await TakeSortedAsync(viewModel, window, camera);
                await TakeStatesAsync(viewModel, window, camera);
                window.Close();
                await TakeNoticesAsync(viewModel, camera, "main-notices", ShowNotices);
                await TakeNoticesAsync(viewModel, camera, "main-long-notices", ShowLongNotices);
            }
        }

        public static MainWindow Open(MainWindowViewModel viewModel, Camera camera)
        {
            var window = new MainWindow { DataContext = viewModel };
            camera.Resize(window);
            window.Show();
            return window;
        }

        /// <summary>One torrent is uploading, one downloading, one stopped, one refused by its tracker, and two were never started.</summary>
        private static async Task AddTorrentsAsync(Stage stage, MainWindowViewModel viewModel)
        {
            var files = TorrentNames.Select((name, index) => stage.WriteTorrent(name, 700_000_000L * (index + 1))).ToArray();
            await viewModel.AddTorrentsAsync(files, forceDialog: false);
            var (seed, download, stopped, refused) = (viewModel.Torrents[0], viewModel.Torrents[1], viewModel.Torrents[2], viewModel.Torrents[3]);
            seed.Settings.FinishedPercent = 100;
            download.Settings.FinishedPercent = 42.5m;
            stopped.Settings.FinishedPercent = 99.99m;

            foreach (var torrent in new[] { seed, download, stopped })
            {
                torrent.Start();
            }

            await Stage.WaitUntilAsync(() => Starts() == 3);
            stage.Tracker.FailureReason = Stage.Refusal;
            refused.Start();
            await Stage.WaitUntilAsync(() => Starts() == 4 && !refused.IsRunning);
            stage.Tracker.FailureReason = null;
            await stopped.StopAsync();

            await Stage.WaitUntilAsync(() =>
            {
                viewModel.Tick();
                return seed.UploadRate > 0 && download.DownloadRate > 0;
            });
            viewModel.SelectedTorrent = download;

            // On a busy computer the third one is complete before it is stopped, and says that to the tracker too.
            int Starts() => stage.Tracker.Announces.Count(announce => announce.Event == TrackerEvent.Started);
        }

        private static async Task TakeTabsAsync(MainWindowViewModel viewModel, Window window, Camera camera)
        {
            var download = viewModel.Torrents[1];
            ShowTab(window, General);
            await camera.TakeAsync(window, "main-general");
            ShowTab(window, Settings);
            await camera.TakeAsync(window, "main-settings");
            var speed = download.Settings.UploadKb;
            download.Settings.UploadKb = null;
            await camera.TakeAsync(window, "main-settings-invalid");
            download.Settings.UploadKb = speed;

            foreach (var exchange in SampleExchanges.All)
            {
                download.Tracker.Enqueue(exchange);
            }

            download.Tracker.Drain();
            download.Tracker.Selected = download.Tracker.Exchanges[0];
            ShowTab(window, Tracker);
            await camera.TakeAsync(window, "main-tracker");

            ShowTab(window, Log);
            await camera.TakeAsync(window, "main-log");
            var lines = window.GetVisualDescendants().OfType<ListBox>().First(list => list.Name == "Lines");
            lines.Focus();
            lines.Selection.SelectRange(1, 3);
            await camera.TakeAsync(window, "main-log-selected");
            lines.Selection.Clear();
            download.Log.FilterText = "complete";
            await camera.TakeAsync(window, "main-log-filtered");
            download.Log.FilterText = string.Empty;
        }

        /// <summary>A header has less room for its text while the list is sorted by it.</summary>
        private static async Task TakeSortedAsync(MainWindowViewModel viewModel, Window window, Camera camera)
        {
            if (!camera.Wants("main-sorted"))
            {
                return;
            }

            ShowTab(window, General);
            foreach (var column in window.GetVisualDescendants().OfType<DataGrid>().First().Columns.Where(column => column.IsVisible))
            {
                column.Sort(ListSortDirection.Descending);
                await camera.LookAsync(window, "main-sorted");
            }

            await camera.TakeAsync(window, "main-sorted");
            viewModel.TorrentsView.SortDescriptions.Clear();
        }

        private static async Task TakeStatesAsync(MainWindowViewModel viewModel, Window window, Camera camera)
        {
            ShowTab(window, General);
            viewModel.UpdateMessage = Strings.StatusUpdateAvailable;
            await camera.TakeAsync(window, "main-new-version");
            viewModel.UpdateMessage = null;
            viewModel.SelectedTorrent = viewModel.Torrents[3];
            await camera.TakeAsync(window, "main-error");
        }

        private static async Task TakeNoticesAsync(MainWindowViewModel viewModel, Camera camera, string view, Action<NotificationService> show)
        {
            if (!camera.Wants(view))
            {
                return;
            }

            var window = Open(viewModel, camera);
            var notices = new NotificationService();
            notices.Attach(window);
            show(notices);
            await Camera.WaitForAnimationsAsync();
            await camera.TakeAsync(window, view);
            window.Close();
        }

        private static void ShowNotices(NotificationService notices)
        {
            notices.ShowInformation(Strings.SessionSaved, "ratiomaster.session");
            notices.ShowWarning(Strings.CouldNotAddTorrent, "broken.torrent: " + TrackerUrl.Validate("udp://tracker.example.org"));
        }

        private static void ShowLongNotices(NotificationService notices)
        {
            var files = Enumerable.Range(1, 6).Select(number => $"holiday pictures from the summer {number}.torrent: {CoreStrings.TorrentNoPieces}");
            notices.ShowWarning(Strings.SessionLoaded, string.Format(CultureInfo.CurrentCulture, Strings.SessionLoadedWithMissingMessage, 996, 4));
            notices.ShowWarning(Strings.CouldNotAddTorrent, Formatting.FirstLines([.. files]));
            notices.ShowWarning(Strings.CouldNotSave, @"Access to the path 'C:\Users\somebody.with.a.long.name\AppData\Roaming\RatioMaster.NET\last-session.json' is denied.");
        }

        private static void ShowTab(Window window, int index)
        {
            window.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = index;
            Dispatcher.UIThread.RunJobs();
        }
    }
}
