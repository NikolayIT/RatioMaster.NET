namespace RatioMaster.App.Tests.Views
{
    using Avalonia.Controls;
    using Avalonia.Media;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Services;
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views;
    using RatioMaster.Core.Logging;
    using RatioMaster.Core.Settings;

    public sealed class ThemeTests
    {
        [Fact]
        public Task TheColoursOnTheScreenFollowTheTheme() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            ThemeApplier.Apply(AppTheme.Light);
            var window = new MainWindow { DataContext = app.ViewModel };
            window.Show();
            var torrent = (await app.AddAsync("one.iso"))[0];
            app.ViewModel.SelectedTorrent = torrent;
            torrent.Log.Enqueue(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Error, "a problem"));
            app.ViewModel.Tick();
            var tabs = window.GetVisualDescendants().OfType<TabControl>().Single();
            for (tabs.SelectedIndex = 0; !tabs.GetVisualDescendants().OfType<ListBox>().Any(l => l.Name == "Lines"); tabs.SelectedIndex++)
            {
                Dispatcher.UIThread.RunJobs();
            }

            Dispatcher.UIThread.RunJobs();
            var status = window.GetVisualDescendants().OfType<DataGridRow>().Single(row => row.IsVisible).GetVisualDescendants().OfType<PathIcon>().First();
            var line = window.GetVisualDescendants().OfType<TextBlock>().First(t => t.DataContext is LogEntry { Level: LogLevel.Error });
            var light = (ColorOf(status.Foreground), ColorOf(line.Foreground));

            ThemeApplier.Apply(AppTheme.Dark);
            Dispatcher.UIThread.RunJobs();
            var dark = (ColorOf(status.Foreground), ColorOf(line.Foreground));
            Assert.NotEqual(light.Item1, dark.Item1);
            Assert.NotEqual(light.Item2, dark.Item2);

            ThemeApplier.Apply(AppTheme.Light);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(light, (ColorOf(status.Foreground), ColorOf(line.Foreground)));
            window.Close();
        });

        private static Color ColorOf(IBrush? brush) => Assert.IsAssignableFrom<ISolidColorBrush>(brush).Color;
    }
}
