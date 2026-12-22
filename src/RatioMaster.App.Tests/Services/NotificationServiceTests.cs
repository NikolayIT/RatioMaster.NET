namespace RatioMaster.App.Tests.Services
{
    using Avalonia.Controls;
    using Avalonia.Controls.Notifications;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Services;

    public sealed class NotificationServiceTests
    {
        [Fact]
        public Task ANotificationWaitsUntilTheWindowIsOnTheScreen() => UiThread.Run(() =>
        {
            var window = new Window { Width = 800, Height = 600 };
            var notifications = new NotificationService();
            notifications.Attach(window);
            notifications.ShowWarning("before", "the window opens");
            Dispatcher.UIThread.RunJobs();

            window.Show();
            Assert.Equal(["before"], Titles(window));

            window.WindowState = WindowState.Minimized;
            notifications.ShowInformation("minimized", "text");
            Assert.Equal(["before"], Titles(window));
            window.WindowState = WindowState.Normal;
            Assert.Equal(["before", "minimized"], Titles(window));

            window.Hide();
            notifications.ShowInformation("hidden", "text");
            Dispatcher.UIThread.RunJobs();
            window.Show();
            Assert.Equal("hidden", Titles(window)[^1]);
            window.Close();
        });

        [Fact]
        public Task OnlyTheLatestWait() => UiThread.Run(() =>
        {
            var window = new Window { Width = 800, Height = 600 };
            var notifications = new NotificationService();
            notifications.Attach(window);
            for (var i = 1; i <= 7; i++)
            {
                notifications.ShowInformation($"{i}", "text");
            }

            Dispatcher.UIThread.RunJobs();
            window.Show();
            Assert.Equal(["4", "5", "6", "7"], Titles(window));
            window.Close();
        });

        /// <summary>The settings and the session cannot be saved for the same reason, for example.</summary>
        [Fact]
        public Task TheSameTextIsThereOnce() => UiThread.Run(() =>
        {
            var window = new Window { Width = 800, Height = 600 };
            var notifications = new NotificationService();
            notifications.Attach(window);
            notifications.ShowWarning("failed", "the reason");
            notifications.ShowWarning("failed", "the reason");
            notifications.ShowWarning("failed", "another reason");
            Dispatcher.UIThread.RunJobs();
            window.Show();
            Assert.Equal(["failed", "failed"], Titles(window));

            notifications.ShowWarning("failed", "the reason");
            Assert.Equal(["failed", "failed"], Titles(window));
            window.Close();
        });

        /// <summary>The theme shows four lines of a text, cuts off the rest, and takes it away after five seconds.</summary>
        [Fact]
        public Task ALongTextIsShownInFullAndForLonger() => UiThread.Run(() =>
        {
            var window = new Window { Width = 800, Height = 600 };
            var notifications = new NotificationService();
            notifications.Attach(window);
            window.Show();
            notifications.ShowWarning("title", string.Join(' ', Enumerable.Repeat("word", 40)));
            Assert.Equal(["title"], Titles(window));

            var text = window.GetVisualDescendants().OfType<TextBlock>().Single(block => block.Text!.StartsWith("word", StringComparison.Ordinal));
            Assert.InRange(text.TextLayout.TextLines.Count, 5, 11);
            Assert.True(text.Bounds.Height >= text.TextLayout.Height, $"{text.Bounds.Height} of {text.TextLayout.Height}");
            window.Close();

            Assert.Equal(TimeSpan.FromSeconds(5), new Toast("title", "short", NotificationType.Information).Expiration);
            Assert.Equal(TimeSpan.FromSeconds(18), new Toast("title", text.Text!, NotificationType.Warning).Expiration);
        });

        private static List<string?> Titles(Window window)
        {
            Dispatcher.UIThread.RunJobs();
            return [.. window.GetVisualDescendants().OfType<NotificationCard>().Where(card => !card.IsClosing).Select(card => (card.Content as Toast)?.Title)];
        }
    }
}
