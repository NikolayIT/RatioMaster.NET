namespace RatioMaster.App.Pictures
{
    using Avalonia.Threading;
    using RatioMaster.App.ViewModels;

    /// <summary>The two views the website shows (see web/README.md). They are only drawn when they are asked for.</summary>
    internal static class WebsiteViews
    {
        private static readonly Sample[] Samples =
        [
            new("debian-13.2.0-amd64-DVD-1.iso", 3_992_977_408, "qBittorrent", 100, 2410, 0, new Answer(1482, 37, 1800)),
            new("ubuntu-26.04.1-desktop-amd64.iso", 6_485_721_088, "qBittorrent", 64.3m, 1870, 940, new Answer(5210, 184, 1800)),
            new("Fedora-Workstation-Live-44.iso", 2_588_409_856, "Deluge", 100, 765, 0, new Answer(634, 21, 2700)),
            new("archlinux-2026.12.01-x86_64.iso", 1_390_411_776, "uTorrent", 37.5m, 420, 1310, new Answer(917, 58, 3600)),
            new("linuxmint-22.3-cinnamon-64bit.iso", 3_044_016_128, "Transmission", 100, 1240, 0, new Answer(1105, 46, 1800)),
            new("LibreOffice_26.8.3_Win_x86-64.msi", 371_195_904, "qBittorrent", 0, 60, 30, null),
        ];

        public static IReadOnlyList<string> Names { get; } = ["site-main", "site-add"];

        public static async Task TakeAsync(Stage stage, Camera camera, TimeSpan runFor)
        {
            if (camera.Wants("site-main"))
            {
                await TakeMainAsync(stage, camera, runFor);
            }

            var shown = Samples[1];
            await DialogViews.TakeAsync(camera, "site-add", async () => await stage.CreateAddDialogAsync(stage.WriteTorrent(shown.Name, shown.Length)));
        }

        private static async Task TakeMainAsync(Stage stage, Camera camera, TimeSpan runFor)
        {
            var viewModel = await stage.StartAsync();
            var window = MainWindowViews.Open(viewModel, camera);
            foreach (var sample in Samples)
            {
                await AddAsync(stage, viewModel, sample);
            }

            await Task.Delay(runFor);
            viewModel.Tick();
            viewModel.SelectedTorrent = viewModel.Torrents[1];
            Dispatcher.UIThread.RunJobs();
            await camera.TakeAsync(window, "site-main");
            foreach (var torrent in viewModel.Torrents)
            {
                _ = torrent.StopAsync();
            }

            window.Close();
        }

        private static async Task AddAsync(Stage stage, MainWindowViewModel viewModel, Sample sample)
        {
            await viewModel.AddTorrentsAsync([stage.WriteTorrent(sample.Name, sample.Length)], forceDialog: false);
            var torrent = viewModel.Torrents[^1];
            torrent.Settings.ClientFamily = sample.Client;
            torrent.Settings.FinishedPercent = sample.Finished;
            torrent.Settings.UploadKb = sample.UploadKb;
            torrent.Settings.DownloadKb = sample.DownloadKb;
            if (sample.Answer is { } answer)
            {
                (stage.Tracker.Complete, stage.Tracker.Incomplete, stage.Tracker.Interval) = (answer.Seeds, answer.Leechers, answer.Interval);
                var before = stage.Tracker.Announces.Count;
                torrent.Start();
                await Stage.WaitUntilAsync(() => stage.Tracker.Announces.Count > before && torrent.Seeders == answer.Seeds);
            }
        }

        /// <summary>What the tracker says about a torrent.</summary>
        private sealed record Answer(int Seeds, int Leechers, int Interval);

        /// <summary>One of the torrents; one without an answer of the tracker is not started.</summary>
        private sealed record Sample(string Name, long Length, string Client, decimal Finished, decimal UploadKb, decimal DownloadKb, Answer? Answer);
    }
}
