namespace RatioMaster.App.Tests.Views
{
    using System.Net;

    using Avalonia.Controls;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Resources;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views.Controls;
    using RatioMaster.Core.Tracker;

    public sealed class TrackerHistoryViewTests
    {
        /// <summary>It scrolled as soon as the columns could not all be as wide as they usually are.</summary>
        [Fact]
        public Task TheListScrollsOnlyWhenItsTextsNeedMoreRoom() => UiThread.Run(() =>
        {
            var (window, grid) = Show(DateTimeOffset.UnixEpoch);
            var usual = grid.Columns.Where(column => column.Header as string != Strings.ColumnResult).Sum(column => column.ActualWidth);
            window.Width = 500;
            Dispatcher.UIThread.RunJobs();
            var needed = grid.Columns.Sum(column => column.ActualWidth);
            Assert.True(needed + 4 < usual + grid.Columns[2].ActualWidth, $"{needed} of {usual}");
            Assert.Empty(CutShort(grid));

            ResizeList(window, grid, needed + 1);
            Assert.Equal(grid.Bounds.Width, grid.Columns.Sum(column => column.ActualWidth), 0.01);
            Assert.Empty(CutShort(grid));
            window.Close();
        });

        /// <summary>A tracker is waited for for a minute. Ten seconds were too much for the column in a language with a long unit.</summary>
        [Theory]
        [InlineData(1600)]
        [InlineData(500)]
        public Task ALongResponseTimeIsNotCutShort(double width) => UiThread.Run(() =>
        {
            var (window, grid) = Show(DateTimeOffset.UnixEpoch, exchange => exchange with { DurationMs = 60_000 });
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(grid.GetVisualDescendants().OfType<TextBlock>(), text => text.Text is "60000 ms");
            Assert.Empty(CutShort(grid));
            window.Close();
        });

        /// <summary>In a small window the columns were as narrow as their headers, which are short in many languages.</summary>
        [Theory]
        [InlineData(1600)]
        [InlineData(500)]
        public Task ManySeedsAndLeechersAreNotCutShort(double width) => UiThread.Run(() =>
        {
            var (window, grid) = Show(DateTimeOffset.UnixEpoch, exchange => exchange with { Complete = 125_488, Incomplete = 888_888 });
            window.Width = width;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, grid.GetVisualDescendants().OfType<TextBlock>().Count(text => text.Text is "125488" or "888888"));
            Assert.Empty(CutShort(grid));
            window.Close();
        });

        [Fact]
        public Task TheColumnsCanBeResized() => UiThread.Run(() =>
        {
            for (var index = 0; index < 8; index++)
            {
                var (window, grid) = Show(DateTimeOffset.UnixEpoch);
                var column = grid.Columns[index];
                var width = column.ActualWidth;
                HeaderMouse.DragEdge(window, column, 40);
                Assert.Equal(width + 40, column.ActualWidth, 1.0);
                HeaderMouse.DragEdge(window, column, -30);
                Assert.Equal(width + 10, column.ActualWidth, 1.0);
                window.Close();
            }
        });

        /// <summary>A time of another day has the date before it.</summary>
        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public Task ALongerTimeHasItsRoom(bool isEdgeClicked) => UiThread.Run(() =>
        {
            var (window, grid) = Show(DateTimeOffset.Now);
            var time = grid.Columns[0];
            var width = time.ActualWidth;
            if (isEdgeClicked)
            {
                HeaderMouse.DragEdge(window, time, 0);
            }

            window.Width = 500;
            Dispatcher.UIThread.RunJobs();
            ResizeList(window, grid, grid.Columns.Sum(column => column.ActualWidth) + 5);
            Add((TrackerHistoryViewModel)grid.DataContext!, DateTimeOffset.UnixEpoch);
            Dispatcher.UIThread.RunJobs();
            Assert.True(time.ActualWidth > width + 20, $"{time.ActualWidth} instead of {width}");
            Assert.Empty(CutShort(grid));
            window.Close();
        });

        /// <summary>It is often longer than the column, and nothing else in this tab shows it.</summary>
        [Fact]
        public Task WhatTheTrackerSaysIsInATooltip() => UiThread.Run(() =>
        {
            var (window, grid) = Show(DateTimeOffset.UnixEpoch);
            var viewModel = (TrackerHistoryViewModel)grid.DataContext!;
            var answered = viewModel.Exchanges.Single();
            var refused = answered with { Error = "The tracker refused the torrent: it is not registered with this tracker" };
            viewModel.Enqueue(refused);
            viewModel.Drain();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([null, refused.Error], new[] { answered, refused }.Select(exchange => ToolTip.GetTip(grid.Columns[2].GetCellContent(exchange)!)));
            window.Close();
        });

        /// <summary>Gets the texts in the list that have an ellipsis.</summary>
        private static IEnumerable<string?> CutShort(DataGrid grid) =>
            grid.GetVisualDescendants().OfType<TextBlock>().Where(text => text.TextLayout.TextLines.Any(line => line.HasCollapsed)).Select(text => text.Text);

        private static void ResizeList(Window window, DataGrid grid, double width)
        {
            window.Width += width - grid.Bounds.Width;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(width, grid.Bounds.Width, 1.0);
        }

        private static void Add(TrackerHistoryViewModel viewModel, DateTimeOffset timestamp, Func<TrackerExchange, TrackerExchange>? change = null)
        {
            var exchange = new TrackerExchange
            {
                Timestamp = timestamp,
                Kind = "get",
                RequestUrl = "http://tracker.example/announce",
                ResponseHeaders = $"HTTP/1.1 {(int)HttpStatusCode.OK} OK",
                Interval = 1800,
                Complete = 5,
                Incomplete = 7,
                PeerCount = 12,
                DurationMs = 48,
            };
            viewModel.Enqueue(change?.Invoke(exchange) ?? exchange);
            viewModel.Drain();
        }

        private static (Window Window, DataGrid Grid) Show(DateTimeOffset timestamp, Func<TrackerExchange, TrackerExchange>? change = null)
        {
            var viewModel = new TrackerHistoryViewModel();
            Add(viewModel, timestamp, change);
            var view = new TrackerHistoryView { DataContext = viewModel };
            var window = new Window { Content = view, Width = 1600, Height = 300 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            return (window, view.ExchangesGrid);
        }
    }
}
