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
    using RatioMaster.App.Views.Controls;
    using RatioMaster.App.Views.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;

    /// <summary>The size, the place and the state of the windows.</summary>
    public sealed class WindowPlacementTests
    {
        [Theory]
        [InlineData(WindowState.Normal)]
        [InlineData(WindowState.Maximized)]
        [InlineData(WindowState.FullScreen)]
        public Task TheWindowComesBackFromTheTrayAsItWas(WindowState state) => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { MinimizeToTray = true });
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            window.WindowState = state;

            window.WindowState = WindowState.Minimized;
            Assert.False(window.IsVisible);
            window.RestoreFromTray();

            Assert.True(window.IsVisible);
            Assert.Equal(state, window.WindowState);

            // As closing it does.
            window.Hide();
            Assert.False(window.IsVisible);
            window.RestoreFromTray();

            Assert.True(window.IsVisible);
            Assert.Equal(state, window.WindowState);
            window.Close();
        });

        /// <summary>A click on the picture of it that macOS leaves in the Dock.</summary>
        [Theory]
        [InlineData(WindowState.Normal)]
        [InlineData(WindowState.Maximized)]
        public Task AWindowThatTheSystemBringsBackFromTheTrayIsNotEmpty(WindowState state) => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { MinimizeToTray = true, Window = new WindowPlacement { IsMaximized = true } });
            var window = new MainWindow { DataContext = app.ViewModel };
            Assert.False(window.IsVisible);
            window.Show();
            for (var time = 0; time < 2; time++)
            {
                window.WindowState = WindowState.Minimized;
                Assert.False(window.IsVisible);

                window.WindowState = state;
                Assert.True(window.IsVisible);
                Assert.Equal(state, window.WindowState);
            }

            window.Close();
        });

        [Fact]
        public Task WhatIsSavedIsTheWindowBeforeItWasMaximized() => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { Window = new WindowPlacement { X = 60, Y = 40, Width = 960, Height = 620 } });
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // The system moves and resizes the window first, and then says that it is maximized. Minimized is not a state to
            // come back in.
            window.Position = new PixelPoint(-8, -8);
            window.Width = 1900;
            window.Height = 1200;
            window.WindowState = WindowState.Maximized;
            Dispatcher.UIThread.RunJobs();
            window.WindowState = WindowState.Minimized;
            window.Close();

            Assert.Equal(new WindowPlacement { X = 60, Y = 40, Width = 960, Height = 620, IsMaximized = true }, app.ViewModel.Settings.Window);
        });

        /// <summary>On macOS a window that goes to the full screen has grown to it before it says that it is there.</summary>
        [Theory]
        [InlineData(WindowState.FullScreen, 60, 40, 960, 620)]
        [InlineData(WindowState.Normal, 0, 0, 1900, 1200)]
        public Task WhatIsSavedIsTheWindowBeforeItWasFullScreen(WindowState state, int x, int y, int width, int height) => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { Window = new WindowPlacement { X = 60, Y = 40, Width = 960, Height = 620 } });
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            window.Position = new PixelPoint(0, 0);
            window.Width = 1900;
            window.Height = 1200;
            Dispatcher.UIThread.RunJobs();
            window.WindowState = state;
            Dispatcher.UIThread.RunJobs();
            window.Close();

            Assert.Equal(new WindowPlacement { X = x, Y = y, Width = width, Height = height }, app.ViewModel.Settings.Window);
        });

        /// <summary>On a slow Mac the way there took longer than the window waited, and the size of the screen was saved.</summary>
        [Theory]
        [InlineData(WindowState.FullScreen)]
        [InlineData(WindowState.Normal)]
        public Task TheWayToTheFullScreenIsNotSavedHoweverLongItTakes(WindowState state) => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { Window = new WindowPlacement { X = 60, Y = 40, Width = 960, Height = 620 } });
            var isOnItsWay = false;
            var window = new MainWindow { DataContext = app.ViewModel, EntersFullScreen = _ => isOnItsWay };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            // Moved right before it.
            window.Position = new PixelPoint(80, 50);
            Dispatcher.UIThread.RunJobs();
            isOnItsWay = true;
            window.Position = new PixelPoint(0, 0);
            window.Width = 1900;
            window.Height = 1200;
            Dispatcher.UIThread.RunJobs();
            window.WindowState = state;
            Dispatcher.UIThread.RunJobs();
            window.Close();

            Assert.Equal(new WindowPlacement { X = 80, Y = 50, Width = 960, Height = 620 }, app.ViewModel.Settings.Window);
        });

        [Fact]
        public Task AWindowThatStartsMinimizedComesUpMaximizedWhenItWas() => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { Window = new WindowPlacement { Width = 960, Height = 620, IsMaximized = true } });
            var window = new MainWindow { DataContext = app.ViewModel };
            window.StartMinimized();
            window.Show();

            // A click on its button on the taskbar. The system does not know that it was maximized.
            window.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(WindowState.Maximized, window.WindowState);

            // From then on it is up to the user.
            window.WindowState = WindowState.Normal;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(WindowState.Normal, window.WindowState);
            window.Close();
        });

        [Fact]
        public Task TheWindowIsNotLargerThanTheScreen() => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { Window = new WindowPlacement { Width = 9000, Height = 9000 } });
            var window = new MainWindow { DataContext = app.ViewModel };

            var screen = window.Screens.Primary!;
            Assert.Equal(screen.WorkingArea.Width / screen.Scaling, window.Width);
            Assert.InRange(window.Height, 100, (screen.WorkingArea.Height / screen.Scaling) - 1);
        });

        /// <summary>The height is from a low screen; that is no reason to forget the width.</summary>
        [Fact]
        public Task TheWidthIsKeptWhenOnlyTheHeightDoesNotFit() => UiThread.Run(() =>
        {
            using var app = new TestApp(settings => settings with { Window = new WindowPlacement { Width = 950, Height = 460 } });
            var window = new MainWindow { DataContext = app.ViewModel };
            Assert.Equal(950, window.Width);
            Assert.Equal(new MainWindow().Height, window.Height);
        });

        [Theory]
        [InlineData(820)]
        [InlineData(300)]
        public Task TheDetailsPaneEndsWhereTheWindowDoes(double height) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("one.iso");
            var window = new MainWindow { DataContext = app.ViewModel, MinHeight = 200, Height = height };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            var pane = window.GetVisualDescendants().OfType<TorrentDetailsView>().Single();
            var bottom = pane.TranslatePoint(new Point(0, pane.Bounds.Height), window.ContentGrid)!.Value.Y;
            Assert.InRange(bottom, 50, window.ContentGrid.Bounds.Height);
            Assert.True(window.TorrentGrid.Bounds.Height > 40, $"The list is {window.TorrentGrid.Bounds.Height} high.");
            window.Close();
        });

        [Theory]
        [InlineData(400)]
        [InlineData(1000)]
        public Task TheButtonsOfADialogStayInReachOnALowScreen(double height) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var catalog = ClientProfileCatalog.Load();
            var add = new AddTorrentViewModel(new TorrentSettingsViewModel(catalog), app.Files, new TorrentSettings(), startImmediately: true);
            await add.AddFilesAsync([app.WriteTorrent()]);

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
