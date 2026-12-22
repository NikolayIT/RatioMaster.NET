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
    }
}
