namespace RatioMaster.App.Tests.Views
{
    using System.Net;

    using Avalonia.Controls;
    using Avalonia.Threading;

    using RatioMaster.App.ViewModels;
    using RatioMaster.App.Views.Controls;
    using RatioMaster.Core.Tracker;

    public sealed class TrackerHistoryViewTests
    {
        /// <summary>It scrolled as soon as the columns could not all be as wide as they usually are.</summary>
        [Fact]
        public Task TheListScrollsOnlyWhenItsTextsNeedMoreRoom() => UiThread.Run(() =>
        {
            var (window, grid) = Show();
            var beside = window.Width - grid.Bounds.Width;
            var needed = grid.Columns.Sum(column => column.Width.IsAuto ? column.ActualWidth : column.MinWidth);
            Assert.True(needed + 4 < grid.Columns.Sum(column => column.Width.IsStar ? column.MinWidth : column.ActualWidth), $"{needed}");
            foreach (var width in new[] { needed + 1, needed - 40 })
            {
                window.Width = width + beside;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Math.Max(width, needed), grid.Columns.Sum(column => column.ActualWidth), 2.0);
            }

            window.Close();
        });

        [Fact]
        public Task TheColumnsCanBeResized() => UiThread.Run(() =>
        {
            var (window, grid) = Show();
            foreach (var column in grid.Columns.Take(2))
            {
                var width = column.ActualWidth;
                HeaderMouse.DragEdge(window, column, 40);
                Assert.Equal(width + 40, column.ActualWidth, 1.0);
                HeaderMouse.DragEdge(window, column, -30);
                Assert.Equal(width + 10, column.ActualWidth, 1.0);
            }

            window.Width = 1100;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(grid.Bounds.Width, grid.Columns.Sum(column => column.ActualWidth), 3.0);
            window.Close();
        });

        /// <summary>It is often longer than the column, and nothing else in this tab shows it.</summary>
        [Fact]
        public Task WhatTheTrackerSaysIsInATooltip() => UiThread.Run(() =>
        {
            var (window, grid) = Show();
            var viewModel = (TrackerHistoryViewModel)grid.DataContext!;
            var answered = viewModel.Exchanges.Single();
            var refused = answered with { Error = "The tracker refused the torrent: it is not registered with this tracker" };
            viewModel.Enqueue(refused);
            viewModel.Drain();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([null, refused.Error], new[] { answered, refused }.Select(exchange => ToolTip.GetTip(grid.Columns[2].GetCellContent(exchange)!)));
            window.Close();
        });

        private static (Window Window, DataGrid Grid) Show()
        {
            var viewModel = new TrackerHistoryViewModel();
            viewModel.Enqueue(new TrackerExchange
            {
                Timestamp = DateTimeOffset.UnixEpoch,
                Kind = "started",
                RequestUrl = "http://tracker.example/announce",
                ResponseHeaders = $"HTTP/1.1 {(int)HttpStatusCode.OK} OK",
                Interval = 1800,
                Complete = 5,
                Incomplete = 7,
                PeerCount = 12,
                DurationMs = 48,
            });
            viewModel.Drain();
            var view = new TrackerHistoryView { DataContext = viewModel };
            var window = new Window { Content = view, Width = 1600, Height = 300 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            return (window, view.ExchangesGrid);
        }
    }
}
