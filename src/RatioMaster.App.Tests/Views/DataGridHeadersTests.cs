namespace RatioMaster.App.Tests.Views
{
    using Avalonia.Controls;
    using Avalonia.Threading;

    using RatioMaster.App.Views.Controls;

    /// <summary>The columns of a list, which grow with the headers of the language.</summary>
    public sealed class DataGridHeadersTests
    {
        [Fact]
        public Task AWiderColumnTakesTheRoomFromTheOneThatHasTheRest() => UiThread.Run(() =>
        {
            var name = new DataGridTextColumn { Header = "Name", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 100 };
            var first = new DataGridTextColumn { Header = "A header that is too long", Width = new DataGridLength(60), MinWidth = 40 };
            var second = new DataGridTextColumn { Header = "Another long header", Width = new DataGridLength(60), MinWidth = 40 };
            var last = new DataGridTextColumn { Header = "In", Width = new DataGridLength(60), MinWidth = 40 };
            var grid = new DataGrid { Columns = { name, first, second, last }, CanUserResizeColumns = true };
            var window = new Window { Content = grid, Width = 1200, Height = 200 };
            window.Show();
            Dispatcher.UIThread.RunJobs();

            DataGridHeaders.Fit(grid, _ => true);
            Dispatcher.UIThread.RunJobs();

            Assert.True(grid.CanUserResizeColumns);
            Assert.True(first.Width.Value > 100, $"{first.Width.Value}");
            Assert.True(second.Width.Value > 100, $"{second.Width.Value}");
            Assert.Equal(first.Width.Value, first.ActualWidth);
            Assert.Equal(second.Width.Value, second.ActualWidth);
            Assert.Equal(60, last.ActualWidth);
            Assert.Equal(grid.Bounds.Width, name.ActualWidth + first.ActualWidth + second.ActualWidth + last.ActualWidth, 3.0);
            window.Close();
        });

        /// <summary>The last one gave its room away first, although the others had more than they needed.</summary>
        [Fact]
        public Task AHeaderIsNotCutShortForWantOfRoomButByTheUser() => UiThread.Run(() =>
        {
            var name = new DataGridTextColumn { Header = "Name", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = 100 };
            var wide = new DataGridTextColumn { Header = "In", Width = new DataGridLength(200), MinWidth = 40 };
            var narrow = new DataGridTextColumn { Header = "A header the user has cut short", Width = new DataGridLength(60), MinWidth = 40 };
            var last = new DataGridTextColumn { Header = "Another long header", Width = new DataGridLength(60), MinWidth = 40 };
            var grid = new DataGrid { Columns = { name, wide, narrow, last }, CanUserResizeColumns = true };
            var window = new Window { Content = grid, Width = 1200, Height = 200 };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            DataGridHeaders.Fit(grid, column => column != narrow);
            var lastWidth = last.Width.Value;
            Assert.True(lastWidth > 100, $"{lastWidth}");

            window.Width = 100 + 200 + 60 + lastWidth - 50;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(lastWidth, last.ActualWidth);
            Assert.Equal(40, narrow.MinWidth);
            Assert.True(wide.ActualWidth < 200, $"{wide.ActualWidth}");
            window.Close();
        });
    }
}
