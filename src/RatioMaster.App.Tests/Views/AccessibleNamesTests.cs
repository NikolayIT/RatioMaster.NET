namespace RatioMaster.App.Tests.Views
{
    using Avalonia.Automation.Peers;
    using Avalonia.Controls;
    using Avalonia.Controls.Primitives;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views;
    using RatioMaster.App.Views.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;

    /// <summary>Whatever the Tab key goes to has a name for a screen reader to say.</summary>
    public sealed class AccessibleNamesTests
    {
        [Fact]
        public Task EverythingInTheMainWindowHasAName() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            await app.AddAsync("ubuntu.iso");
            app.ViewModel.SelectedTorrent = app.ViewModel.Torrents[0];

            Assert.Empty(WithoutName(window));
            var row = window.GetVisualDescendants().OfType<DataGridRow>().First();
            Assert.Equal("ubuntu.iso", NameOf(row));
            window.Close();
        });

        [Fact]
        public Task EverythingInTheDialogsHasAName() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var catalog = ClientProfileCatalog.Load();
            var add = new AddTorrentViewModel(new TorrentSettingsViewModel(catalog), app.Files, new TorrentSettings(), startImmediately: true);
            await add.AddFilesAsync([app.WriteTorrent()]);
            var addMany = new AddTorrentViewModel(new TorrentSettingsViewModel(catalog), app.Files, new TorrentSettings(), startImmediately: true);
            await addMany.AddFilesAsync([app.WriteTorrent("one.iso"), app.WriteTorrent("two.iso")]);
            addMany.Settings.StopType = StopConditionType.AfterSeconds;
            addMany.Settings.UseAutomaticIdentity = false;
            addMany.Settings.ProxyType = Core.Networking.ProxyType.Socks5;

            Assert.Empty(WithoutName(add));
            Assert.Empty(WithoutName(addMany));
            Assert.Empty(WithoutName(new SettingsViewModel(app.ViewModel.Settings, new TorrentSettingsViewModel(catalog), catalog)));
            Assert.Empty(WithoutName(new AboutViewModel(app.Launcher)));
            Assert.Empty(WithoutName(new NewVersionViewModel("9999", app.Launcher)));
            Assert.Empty(WithoutName(new InputDialogViewModel("Rename torrent", "Name shown in the list:", "ubuntu.iso")));
            Assert.Empty(WithoutName(new NumberDialogViewModel("Set upload speed", "New upload speed (kB/s):", 60)));
            Assert.Empty(WithoutName(new MessageDialogViewModel("Remove torrent", "Remove ubuntu.iso?", [new DialogButton("Remove", "ok", IsDefault: true)])));
        });

        [Fact]
        public Task ABoxToTypeIntoHasTheNameOfItsLabel() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var add = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: true);
            await add.AddFilesAsync([app.WriteTorrent()]);
            add.Settings.StopType = StopConditionType.AfterSeconds;
            var window = Show(add);

            var names = window.GetVisualDescendants().OfType<TextBox>().Where(b => b.IsEffectivelyVisible).Select(NameOf).ToList();
            Assert.Equal(
                [
                    "Name",
                    "Tracker",
                    "Upload (kB/s)",
                    "Upload (kB/s) + random min",
                    "Upload (kB/s) + random max",
                    "Download (kB/s)",
                    "Download (kB/s) + random min",
                    "Download (kB/s) + random max",
                    "Upload min",
                    "Upload max",
                    "Download min",
                    "Download max",
                    "Finished (%)",
                    "Update interval (s)",
                    "After time",
                    "Peer ID",
                    "Key",
                    "Port",
                    "Peers wanted",
                    "Proxy – Host",
                    "Proxy – Port",
                    "User",
                    "Password",
                ],
                names);
            Assert.Equal(names.Count, names.Distinct().Count());
            window.Close();
        });

        private static string? NameOf(Control control) => ControlAutomationPeer.CreatePeerForElement(control).GetName();

        private static DialogWindow Show(object viewModel)
        {
            var window = new DialogWindow { DataContext = viewModel };
            window.Show();
            Expand(window);
            return window;
        }

        private static List<string> WithoutName(object viewModel)
        {
            var window = Show(viewModel);
            var found = WithoutName(window);
            window.Close();
            return found;
        }

        /// <summary>The visible controls of the window, page by page, that take the focus and have no name.</summary>
        private static List<string> WithoutName(Window window)
        {
            var found = new List<string>();
            var tabs = window.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t.IsEffectivelyVisible);
            for (var page = 0; page < (tabs?.ItemCount ?? 1); page++)
            {
                if (tabs is not null)
                {
                    tabs.SelectedIndex = page;
                }

                Expand(window);
                found.AddRange(window.GetVisualDescendants().OfType<Control>()
                    .Where(c => c is { Focusable: true, IsEffectivelyVisible: true, TemplatedParent: not ScrollBar } and not Window)
                    .Where(c => KeyboardNavigation.GetIsTabStop(c))
                    .Where(c => string.IsNullOrWhiteSpace(NameOf(c)))
                    .Select(c => $"{c.GetType().Name} {c.Name} in {c.GetVisualAncestors().OfType<UserControl>().FirstOrDefault()?.GetType().Name} on page {page}"));
            }

            return found;
        }

        private static void Expand(Window window)
        {
            Dispatcher.UIThread.RunJobs();
            foreach (var expander in window.GetVisualDescendants().OfType<Expander>().ToList())
            {
                expander.IsExpanded = true;
            }

            Dispatcher.UIThread.RunJobs();
        }
    }
}
