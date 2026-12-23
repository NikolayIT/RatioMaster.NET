namespace RatioMaster.App.Tests.Views
{
    using System.ComponentModel;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Converters;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views;
    using RatioMaster.Core.Sessions;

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

        /// <summary>The arrow beside the text took its room.</summary>
        [Theory]
        [InlineData(2400)]
        [InlineData(900)]
        public Task TheHeaderTheListIsSortedByIsShownInFull(double width) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("a.iso");
            var window = Show(app.ViewModel, width);
            var declared = new MainWindow().TorrentGrid.Columns.ToDictionary(column => (string)column.Tag!, column => column.Width);
            foreach (var column in window.TorrentGrid.Columns.Where(column => column.IsVisible))
            {
                column.Sort(ListSortDirection.Ascending);
                Dispatcher.UIThread.RunJobs();
                var sorted = window.GetVisualDescendants().OfType<DataGridColumnHeader>().Single(header => header.Classes.Contains(":sortascending"));
                Assert.Equal(column.Header, sorted.Content);
                Assert.Empty(HeadersCutShort(window));
            }

            window.Close();
            Assert.All(app.ViewModel.Settings.Columns, column => Assert.Equal(column.Name == "Name" ? 0 : declared[column.Name].Value, column.Width));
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
            var width = columns["Leechers"].ActualWidth + 20;
            HeaderMouse.DragEdge(window, columns["Leechers"], 20);
            window.Close();

            var saved = app.ViewModel.Settings.Columns.ToDictionary(column => column.Name, column => (column.Width, column.IsWidthChosen));
            Assert.Equal((declared["Downloaded"], false), saved["Downloaded"]);
            Assert.Equal((declared["Update in"], false), saved["Update in"]);
            Assert.Equal((width, true), saved["Leechers"]);
        });

        /// <summary>
        /// 1.3.1 saved the widths it had made for the headers, and they are too narrow for the headers of another language. The last
        /// one has no line at its end, so it needs a little more as soon as it is not the last any more.
        /// </summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task WidthsAnEarlierVersionMadeForTheHeadersAreNotOnesTheUserChose(bool isStillTheLast) => UiThread.Run(() =>
        {
            using var app = new TestApp();
            var window = Show(app.ViewModel, width: 2400);
            var declared = new MainWindow().TorrentGrid.Columns.ToDictionary(column => (string)column.Tag!, column => column.Width.Value);
            var fitted = window.TorrentGrid.Columns.Single(column => column.Tag is "Update in").Width.Value;
            Assert.True(fitted > declared["Update in"]);
            window.Close();
            app.ViewModel.ApplySettings(app.ViewModel.Settings with
            {
                Columns = [.. app.ViewModel.Settings.Columns.Select(column => column with
                {
                    Width = column.Name switch { "Update in" => fitted, "Leechers" or "Total time" => fitted + 1, _ => column.Width },
                    IsWidthChosen = null,
                    IsVisible = column.Name == "Tracker" ? !isStillTheLast : column.IsVisible,
                })],
            });

            window = Show(app.ViewModel, width: 2400);
            Assert.InRange(window.TorrentGrid.Columns.Single(column => column.Tag is "Update in").Width.Value, fitted, isStillTheLast ? fitted : fitted + 1);
            window.Close();

            var saved = app.ViewModel.Settings.Columns.ToDictionary(column => column.Name, column => (column.Width, column.IsWidthChosen));
            Assert.Equal((declared["Update in"], false), saved["Update in"]);
            Assert.Equal((declared["Seeds"], false), saved["Seeds"]);
            Assert.Equal((fitted + 1, true), saved["Leechers"]);

            // Hidden, so there is no header to compare it with.
            Assert.Equal((fitted + 1, null), saved["Total time"]);
        });

        /// <summary>They had less room for the states than the versions since, too little for ten of the languages.</summary>
        [Theory]
        [InlineData(115, null, false)]
        [InlineData(115, true, true)]
        [InlineData(116, null, true)]
        public Task TheWidthTheFirstVersionsHadForTheStatesIsNotOneTheUserChose(double width, bool? isChosen, bool isKept) => UiThread.Run(() =>
        {
            using var app = new TestApp();
            Show(app.ViewModel).Close();
            app.ViewModel.ApplySettings(app.ViewModel.Settings with
            {
                Columns = [.. app.ViewModel.Settings.Columns.Select(column => column.Name == "Status" ? column with { Width = width, IsWidthChosen = isChosen } : column)],
            });

            var window = Show(app.ViewModel, width: 2400);
            var shown = window.TorrentGrid.Columns.Single(column => column.Tag is "Status").ActualWidth;
            Assert.True(isKept ? shown.Equals(width) : shown >= 135, $"{shown}");
            window.Close();
            var saved = app.ViewModel.Settings.Columns.Single(column => column.Name == "Status");
            Assert.Equal((isKept ? width : 135, isKept), (saved.Width, saved.IsWidthChosen));
        });

        /// <summary>1.3.1 let somebody make a column narrower than its texts.</summary>
        [Theory]
        [InlineData(2400)]
        [InlineData(900)]
        public Task AColumnSomebodyMadeNarrowStaysSo(double width) => UiThread.Run(() =>
        {
            using var app = new TestApp();
            Show(app.ViewModel).Close();
            app.ViewModel.ApplySettings(app.ViewModel.Settings with
            {
                Columns = [.. app.ViewModel.Settings.Columns.Select(column => column.Name == "Client" ? column with { Width = 60, IsWidthChosen = null } : column)],
            });

            var window = Show(app.ViewModel, width);
            Assert.Equal(60, window.TorrentGrid.Columns.Single(column => column.Tag is "Client").ActualWidth);
            window.Close();
            Assert.Equal(60, app.ViewModel.Settings.Columns.Single(column => column.Name == "Client").Width);
        });

        [Theory]
        [InlineData(1)]
        [InlineData(1.25)]
        [InlineData(1.5)]
        [InlineData(1.75)]
        public Task HeadersAndValuesAreReadableInANarrowWindow(double scaling) => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            await app.AddAsync("a.iso");
            var window = Show(app.ViewModel, width: 900, scaling);
            Assert.Empty(HeadersCutShort(window));
            string[] measured = ["Status", "Client", "Uploaded", "Downloaded", "Ratio", "Up speed", "Down speed"];
            foreach (var column in window.TorrentGrid.Columns.Where(column => measured.Contains(column.Tag)))
            {
                var content = column.GetCellContent(app.ViewModel.TorrentsView.OfType<TorrentItemViewModel>().Single())!;
                var text = content as TextBlock ?? content.GetVisualDescendants().OfType<TextBlock>().Single();
                if (column.Tag is "Status")
                {
                    text.Text = Enum.GetValues<TorrentSessionState>().Select(DisplayNames.Of).MaxBy(name => name.Length);
                    window.UpdateLayout();
                }

                Assert.False(string.IsNullOrEmpty(text.Text));
                Assert.False(text.TextLayout.TextLines[0].HasCollapsed, $"{column.Tag}: {text.Text} in {column.ActualWidth}");
            }

            window.Close();
        });

        [Fact]
        public Task ATorrentTheFilterHidesIsNotSelected() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            var torrent = (await app.AddAsync("one.iso"))[0];
            var window = Show(app.ViewModel);
            Assert.Same(torrent, app.ViewModel.SelectedTorrent);

            app.ViewModel.Filter = TorrentFilter.Running;
            Dispatcher.UIThread.RunJobs();
            AssertNothingSelected("the filter");

            await app.AddAsync("two.iso");
            Dispatcher.UIThread.RunJobs();
            AssertNothingSelected("adding one");

            app.ViewModel.Filter = TorrentFilter.All;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, app.ViewModel.TorrentsView.Count);
            window.Close();

            void AssertNothingSelected(string after)
            {
                Assert.True(app.ViewModel.SelectedTorrent is null, $"{app.ViewModel.SelectedTorrent?.DisplayName} is selected after {after}.");
                Assert.False(app.ViewModel.RemoveSelectedCommand.CanExecute(null));
                Assert.False(app.ViewModel.StartSelectedCommand.CanExecute(null));
            }
        });

        private static IEnumerable<object?> HeadersCutShort(MainWindow window) =>
            window.GetVisualDescendants().OfType<DataGridColumnHeader>()
                .Where(header => header.IsVisible && header.GetVisualDescendants().OfType<TextBlock>().Any(t => t.TextLayout.TextLines.Any(line => line.HasCollapsed)))
                .Select(header => header.Content);

        private static MainWindow Show(MainWindowViewModel viewModel, double? width = null, double scaling = 1)
        {
            var window = new MainWindow { DataContext = viewModel };
            window.Width = width ?? window.Width;
            window.SetRenderScaling(scaling);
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
