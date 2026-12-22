namespace RatioMaster.App.Tests.Views
{
    using Avalonia.Controls;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views;
    using RatioMaster.App.Views.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;

    /// <summary>Every view loads, finds its view model and has no binding that fails.</summary>
    public sealed class ViewLoadTests
    {
        [Fact]
        public Task TheMainWindowShowsATorrentAndItsDetails() => UiThread.Run(async () =>
        {
            using var errors = new BindingErrors();
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            Assert.Equal(!app.ViewModel.HasTorrents, IsShown(window, "Drop a .torrent or .session file here, or press Ctrl+O"));

            await app.AddAsync("ubuntu.iso", "debian.iso");
            app.ViewModel.SelectedTorrent = app.ViewModel.Torrents[0];
            app.ViewModel.Torrents[0].Start();
            await TestApp.WaitUntilAsync(() => app.Tracker.Announces.Count > 0);
            app.ViewModel.Tick();

            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            for (var tab = 0; tab < tabs.ItemCount; tab++)
            {
                tabs.SelectedIndex = tab;
                Dispatcher.UIThread.RunJobs();
            }

            window.Close();
            Assert.Empty(errors.Messages);
        });

        [Fact]
        public Task EveryDialogShows() => UiThread.Run(async () =>
        {
            using var errors = new BindingErrors();
            using var app = new TestApp();
            var catalog = ClientProfileCatalog.Load();
            var add = new AddTorrentViewModel(new TorrentSettingsViewModel(catalog), app.Files, new TorrentSettings(), startImmediately: true);
            await add.AddFilesAsync([app.WriteTorrent()]);
            var addMany = new AddTorrentViewModel(new TorrentSettingsViewModel(catalog), app.Files, new TorrentSettings(), startImmediately: true);
            await addMany.AddFilesAsync([app.WriteTorrent("one.iso"), app.WriteTorrent("two.iso"), Path.Combine(app.Folder, "missing.torrent")]);

            Show(add);
            Show(addMany);
            Show(new SettingsViewModel(app.ViewModel.Settings, new TorrentSettingsViewModel(catalog), catalog));
            Show(new AboutViewModel(app.Launcher));
            Show(new NewVersionViewModel("9999", app.Launcher));
            Show(new InputDialogViewModel("Rename torrent", "Name shown in the list:", "ubuntu.iso"));
            Show(new NumberDialogViewModel("Set upload speed", "New upload speed for every torrent (kB/s):", 60));
            Show(new MessageDialogViewModel("Remove torrent", "Remove ubuntu.iso from the list?", [new DialogButton("Remove", "ok", IsDefault: true)]));
            Assert.Empty(errors.Messages);

            static void Show(object viewModel)
            {
                var window = new DialogWindow { DataContext = viewModel };
                window.Show();
                foreach (var tabs in window.GetVisualDescendants().OfType<TabControl>().ToList())
                {
                    for (var tab = 0; tab < tabs.ItemCount; tab++)
                    {
                        tabs.SelectedIndex = tab;
                        Dispatcher.UIThread.RunJobs();
                    }
                }

                Assert.DoesNotContain(window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text?.StartsWith("View not found", StringComparison.Ordinal) == true);
                window.Close();
            }
        });

        private static bool IsShown(Window window, string text) =>
            window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text && t.IsEffectivelyVisible);
    }
}
