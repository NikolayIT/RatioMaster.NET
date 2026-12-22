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

        private static List<string?> Titles(Window window)
        {
            Dispatcher.UIThread.RunJobs();
            return [.. window.GetVisualDescendants().OfType<NotificationCard>().Where(card => !card.IsClosing).Select(card => (card.Content as INotification)?.Title)];
        }
    }
}
