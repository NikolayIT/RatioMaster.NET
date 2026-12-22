namespace RatioMaster.App.Tests.Services
{
    using Avalonia.Controls;

    using RatioMaster.App.Services;
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.Views;
    using RatioMaster.App.Views.Dialogs;

    public sealed class DialogServiceTests
    {
        [Fact]
        public Task AnUnaskedForDialogNeedsAWindowThatIsThereAndFree() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            var dialogs = new DialogService(new MainWindowProvider { Window = window });
            Assert.False(dialogs.CanInterrupt);
            window.Show();
            Assert.True(dialogs.CanInterrupt);

            var answer = dialogs.ShowMessageAsync("title", "text");
            Assert.False(dialogs.CanInterrupt);
            Assert.Single(window.OwnedWindows).Close();
            await answer;
            Assert.True(dialogs.CanInterrupt);

            window.WindowState = WindowState.Minimized;
            Assert.False(dialogs.CanInterrupt);
            window.Close();
        });

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task ADialogBringsBackTheWindowItOpensOn(bool hidden) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            var dialogs = new DialogService(new MainWindowProvider { Window = window });
            window.Show();
            window.WindowState = WindowState.Minimized;
            if (hidden)
            {
                window.Hide();
            }

            // About in the menu of the tray icon, twice.
            var first = dialogs.ShowMessageAsync("first", "text");
            Assert.True(window.IsVisible);
            Assert.Equal(WindowState.Normal, window.WindowState);
            var second = dialogs.ShowMessageAsync("second", "text");
            var dialog = Assert.IsType<DialogWindow>(Assert.Single(window.OwnedWindows));
            Assert.Equal("first", dialog.Title);
            Assert.Equal("second", Assert.Single(dialog.OwnedWindows).Title);

            dialog.OwnedWindows[0].Close();
            await second;
            dialog.Close();
            await first;
            window.Close();
        });
    }
}
