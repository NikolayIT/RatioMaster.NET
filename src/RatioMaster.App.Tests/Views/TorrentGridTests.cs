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

        private static MainWindow Show(MainWindowViewModel viewModel)
        {
            var window = new MainWindow { DataContext = viewModel };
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
