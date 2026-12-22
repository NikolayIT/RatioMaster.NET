namespace RatioMaster.App.Tests.Views
{
    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Resources;
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.App.Views;
    using RatioMaster.App.Views.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;

    /// <summary>The size, the place and the state of the windows.</summary>
    public sealed class WindowPlacementTests
    {
        [Fact]
        public Task TheWindowIsNotLargerThanTheScreen() => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { Window = new WindowPlacement { Width = 9000, Height = 9000 } });
            var window = new MainWindow { DataContext = app.ViewModel };

            var screen = window.Screens.Primary!;
            Assert.Equal(screen.WorkingArea.Width / screen.Scaling, window.Width);
            Assert.InRange(window.Height, 100, (screen.WorkingArea.Height / screen.Scaling) - 1);
        });

        [Theory]
        [InlineData(400)]
        [InlineData(1000)]
        public Task TheButtonsOfADialogStayInReachOnALowScreen(double height) => UiThread.Run(() =>
        {
            using var app = new TestApp();
            var catalog = ClientProfileCatalog.Load();
            var add = new AddTorrentViewModel(new TorrentSettingsViewModel(catalog), app.Files, new TorrentSettings(), startImmediately: true);
            add.AddFiles([app.WriteTorrent()]);

            Check(add, Strings.ButtonAdd);
            Check(new SettingsViewModel(app.ViewModel.Settings, new TorrentSettingsViewModel(catalog), catalog), Strings.ButtonSave);

            void Check(object viewModel, string button)
            {
                var window = new DialogWindow { DataContext = viewModel, MaxHeight = height };
                window.Show();
                Dispatcher.UIThread.RunJobs();
                var shown = window.GetVisualDescendants().OfType<Button>().Single(b => b.Content as string == button);
                var bottom = shown.TranslatePoint(new Point(0, shown.Bounds.Height), window)!.Value.Y;
                Assert.True(window.Bounds.Height <= height, $"{button}: the window is {window.Bounds.Height} high.");
                Assert.True(bottom <= window.Bounds.Height, $"{button} ends at {bottom}, below the {window.Bounds.Height} of the window.");
                window.Close();
            }
        });
    }
}
