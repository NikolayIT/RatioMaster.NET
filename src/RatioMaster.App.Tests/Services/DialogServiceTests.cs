namespace RatioMaster.App.Tests.Services
{
    using System.Reflection;

    using Avalonia.Controls;
    using Avalonia.Threading;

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

        /// <summary>On macOS a click on the icon in the Dock put the window before its own dialog.</summary>
        [Fact]
        public Task TheDialogOnTopIsWhatComesToTheFront() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            var dialogs = new DialogService(new MainWindowProvider { Window = window });
            window.Show();
            var first = dialogs.ShowMessageAsync("first", "text");
            var second = dialogs.ShowMessageAsync("second", "text");
            Dispatcher.UIThread.RunJobs();
            var dialog = Assert.Single(window.OwnedWindows);
            var top = Assert.Single(dialog.OwnedWindows);
            var activated = new List<string?>();
            foreach (var each in (Window[])[window, dialog, top])
            {
                each.Activated += (_, _) => activated.Add(each.Title);
            }

            window.RestoreFromTray();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(["second"], activated);

            top.Close();
            await second;
            dialog.Close();
            await first;
            Dispatcher.UIThread.RunJobs();
            activated.Clear();
            window.RestoreFromTray();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([window.Title], activated);
            window.Close();
        });

        /// <summary>It went to the tray with the window and did not come back, and the settings could not be opened again.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task AWindowWithADialogStaysOutOfTheTray(bool isClosed) => UiThread.Run(async () =>
        {
            using var app = new TestApp(settings => settings with { MinimizeToTray = true, CloseToTray = true });
            var window = new MainWindow { DataContext = app.ViewModel };
            var dialogs = new DialogService(new MainWindowProvider { Window = window });
            window.Show();

            var answer = dialogs.ConfirmAsync("title", "text");
            var dialog = Assert.Single(window.OwnedWindows);
            Leave();
            Assert.True(window.IsVisible);
            Assert.True(dialog.IsVisible);

            window.RestoreFromTray();
            Assert.Equal(WindowState.Normal, window.WindowState);
            dialog.Close();
            Assert.False(await answer);
            Leave();
            Assert.False(window.IsVisible);
            window.Close();

            void Leave()
            {
                if (isClosed)
                {
                    CloseByTheUser(window);
                }
                else
                {
                    window.WindowState = WindowState.Minimized;
                }
            }
        });

        [Fact]
        public Task ADialogThatIsHiddenWithItsWindowIsCancelled() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var window = new MainWindow { DataContext = app.ViewModel };
            var dialogs = new DialogService(new MainWindowProvider { Window = window });
            window.Show();
            var answer = dialogs.PromptAsync("title", "label", "text");

            window.Hide();

            Assert.Null(await answer.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken));
            Assert.Empty(window.OwnedWindows);
            window.Close();
        });

        /// <summary>Closes the window as the button in its title bar does, which only the platform can.</summary>
        private static void CloseByTheUser(Window window)
        {
            var platform = typeof(Window).GetProperty("PlatformImpl", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly)?.GetValue(window);
            var closing = platform?.GetType().GetProperty("Closing")?.GetValue(platform);
            Assert.Equal(true, Assert.IsAssignableFrom<Delegate>(closing).DynamicInvoke(WindowCloseReason.WindowClosing));
        }
    }
}
