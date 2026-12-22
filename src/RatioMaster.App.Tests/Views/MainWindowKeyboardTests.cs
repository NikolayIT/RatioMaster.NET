namespace RatioMaster.App.Tests.Views
{
    using Avalonia.Controls;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.Views;
    using RatioMaster.Core.Sessions;

    /// <summary>The shortcuts of the main window, with the focus where a user has it.</summary>
    public sealed class MainWindowKeyboardTests
    {
        [Fact]
        public Task DeleteInATextBoxDeletesTextAndNotTheTorrent() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = await ShowAsync(app);
            app.Dialogs.Confirm = false;

            var search = window.GetVisualDescendants().OfType<TextBox>().First(t => t.Name == "SearchBox");
            search.Focus();
            window.KeyTextInput("abc");
            window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("bc", search.Text);
            Assert.Empty(app.Dialogs.Messages);

            // At the end of the text there is nothing to delete, and still no torrent to remove.
            window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("bc", search.Text);
            Assert.Empty(app.Dialogs.Messages);
        });

        [Fact]
        public Task TheShortcutsWorkFromTheList() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = await ShowAsync(app);
            var grid = window.GetVisualDescendants().OfType<DataGrid>().First(g => g.Name == "TorrentGrid");
            grid.Focus();
            Dispatcher.UIThread.RunJobs();

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control);
            await TestApp.WaitUntilAsync(() => app.ViewModel.Torrents[0].State != TorrentSessionState.Idle);
            Assert.Equal(TorrentSessionState.Idle, app.ViewModel.Torrents[1].State);

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.Control | RawInputModifiers.Shift);
            await TestApp.WaitUntilAsync(() => app.ViewModel.Torrents[1].State != TorrentSessionState.Idle);

            app.Dialogs.Confirm = false;
            window.KeyPressQwerty(PhysicalKey.Delete, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Single(app.Dialogs.Messages);
        });

        private static async Task<MainWindow> ShowAsync(TestApp app)
        {
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            await app.AddAsync("one.iso", "two.iso");
            app.ViewModel.SelectedTorrent = app.ViewModel.Torrents[0];
            Dispatcher.UIThread.RunJobs();
            return window;
        }
    }
}
