namespace RatioMaster.App.Tests.Views
{
    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Resources;
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views;

    /// <summary>The list of the torrents in the main window.</summary>
    public sealed class TorrentGridTests
    {
        [Fact]
        public Task TheListIsSortedAtTheNextStartAsItWas() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("b.iso", "c.iso", "a.iso");
            var window = Show(app.ViewModel);

            ClickHeader(window);
            Assert.Equal(["a.iso", "b.iso", "c.iso"], Listed(app.ViewModel));
            ClickHeader(window);
            Assert.Equal(["c.iso", "b.iso", "a.iso"], Listed(app.ViewModel));
            window.Close();

            var restarted = app.Restart();
            await restarted.InitializeAsync();
            window = Show(restarted);
            Assert.Equal(["c.iso", "b.iso", "a.iso"], Listed(restarted));
            Assert.Contains(":sortdescending", NameHeader(window).Classes);

            // The third click is the way back to the order they were added in.
            ClickHeader(window);
            Assert.Equal(["b.iso", "c.iso", "a.iso"], Listed(restarted));
            Assert.DoesNotContain(":sortdescending", NameHeader(window).Classes);
            window.Close();
            Assert.Null(restarted.Settings.SortBy);
        });

        /// <summary>The font of the tests is wider than the real one, so the headers are too long for their columns in English as well.</summary>
        [Fact]
        public Task EveryHeaderIsShownInFull() => UiThread.Run(() =>
        {
            using var app = new TestApp();
            var window = Show(app.ViewModel, width: 2400);
            Assert.Empty(HeadersCutShort(window));

            // Total time and Tracker are not shown at first, and are measured when they are.
            var columns = window.TorrentGrid.Columns;
            foreach (var column in columns)
            {
                column.IsVisible = true;
            }

            Dispatcher.UIThread.RunJobs();
            Assert.Empty(HeadersCutShort(window));
            Assert.All(columns.Skip(1), column => Assert.Equal(column.Width.Value, column.ActualWidth));
            window.Close();
        });

        [Fact]
        public Task OnlyWidthsTheUserChoseAreRemembered() => UiThread.Run(() =>
        {
            using var app = new TestApp();
            var window = Show(app.ViewModel, width: 2400);
            var declared = new MainWindow().TorrentGrid.Columns.ToDictionary(column => (string)column.Tag!, column => column.Width.Value);
            var columns = window.TorrentGrid.Columns.ToDictionary(column => (string)column.Tag!);
            Assert.True(columns["Downloaded"].Width.Value > declared["Downloaded"]);
            Assert.True(columns["Update in"].Width.Value > declared["Update in"]);
            columns["Update in"].Width = new DataGridLength(222);
            window.Close();

            var saved = app.ViewModel.Settings.Columns.ToDictionary(column => column.Name, column => column.Width);
            Assert.Equal(declared["Downloaded"], saved["Downloaded"]);
            Assert.Equal(222, saved["Update in"]);
        });

        private static IEnumerable<object?> HeadersCutShort(MainWindow window) =>
            window.GetVisualDescendants().OfType<DataGridColumnHeader>()
                .Where(header => header.IsVisible && header.GetVisualDescendants().OfType<TextBlock>().Any(t => t.TextLayout.TextLines.Any(line => line.HasCollapsed)))
                .Select(header => header.Content);

        private static MainWindow Show(MainWindowViewModel viewModel, double? width = null)
        {
            var window = new MainWindow { DataContext = viewModel };
            window.Width = width ?? window.Width;
            window.Show();
            Dispatcher.UIThread.RunJobs();
            return window;
        }

        private static DataGridColumnHeader NameHeader(MainWindow window) =>
            window.GetVisualDescendants().OfType<DataGridColumnHeader>().Single(header => header.Content as string == Strings.Name);

        private static void ClickHeader(MainWindow window)
        {
            var header = NameHeader(window);
            var point = header.TranslatePoint(new Point(20, header.Bounds.Height / 2), window)!.Value;
            window.MouseDown(point, MouseButton.Left);
            window.MouseUp(point, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }

        private static IEnumerable<string> Listed(MainWindowViewModel viewModel) =>
            viewModel.TorrentsView.OfType<TorrentItemViewModel>().Select(torrent => torrent.DisplayName);
    }
}
