namespace RatioMaster.App.Tests.Views
{
    using System.ComponentModel;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Data;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    using RatioMaster.App.Views.Controls;

    /// <summary>The columns of a list, which grow with the headers of the language and can be dragged with the mouse.</summary>
    public sealed class ColumnWidthsTests
    {
        private const double NameMinWidth = 100;

        [Fact]
        public Task AWiderColumnTakesTheRoomFromTheOneThatHasTheRest() => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "In");
            var columns = grid.Columns;
            Assert.True(grid.CanUserResizeColumns);
            Assert.True(columns[1].Width.Value > 100, $"{columns[1].Width.Value}");
            Assert.True(columns[2].Width.Value > 100, $"{columns[2].Width.Value}");
            Assert.Equal(columns[1].Width.Value, columns[1].ActualWidth);
            Assert.Equal(columns[2].Width.Value, columns[2].ActualWidth);
            Assert.Equal(60, columns[3].ActualWidth);
            Assert.Equal(grid.Bounds.Width, columns.Sum(column => column.ActualWidth), 3.0);
            window.Close();
        });

        /// <summary>The last one gave its room away first, although the others had more than they needed.</summary>
        [Fact]
        public Task AHeaderIsNotCutShortForWantOfRoomButByTheUser() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("In", "A header the user has cut short", "Another long header");
            var (wide, narrow, last) = (grid.Columns[1], grid.Columns[2], grid.Columns[3]);
            widths.Restore(wide, 200);
            widths.Restore(narrow, 45);
            widths.Fit();
            Dispatcher.UIThread.RunJobs();
            var lastWidth = last.ActualWidth;
            Assert.True(lastWidth > 100, $"{lastWidth}");

            window.Width = NameMinWidth + 200 + 45 + lastWidth - 50;
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(lastWidth, last.ActualWidth);
            Assert.Equal(45, narrow.ActualWidth);
            Assert.True(wide.ActualWidth < 200, $"{wide.ActualWidth}");
            Assert.Equal([200, 45, 60], grid.Columns.Skip(1).Select(widths.WidthToSave));
            window.Close();
        });

        /// <summary>In an empty list a column could only be dragged wider.</summary>
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task AColumnCanBeDraggedNarrowerThanItsHeader(bool isEmpty) => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show(widthOfValues: 0, isEmpty ? [] : ["one", "three"], "A header that is too long", "Another long header", "In");
            var column = grid.Columns[1];
            HeaderMouse.DragEdge(window, column, 30);
            HeaderMouse.DragEdge(window, column, 45 - column.ActualWidth);
            Assert.Equal(45, column.ActualWidth, 1.0);
            foreach (var width in new[] { 250, 1200 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(45, column.ActualWidth, 1.0);
            }

            Assert.Equal(45, widths.WidthToSave(column), 1.0);
            window.Close();
        });

        /// <summary>The width a header needs was taken for one that the program had made for it, and the column got wider again.</summary>
        [Fact]
        public Task AColumnCanBeDraggedToTheWidthOfItsHeader() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show(widthOfValues: 400, "A header that is too long", "Another long header");
            var column = grid.Columns[1];
            Assert.False(widths.IsChosen(column));
            Assert.Equal(60, widths.WidthToSave(column));

            var header = HeaderMouse.HeaderOf(window, column);
            header.Measure(Size.Infinity);
            var width = Math.Ceiling(header.DesiredSize.Width) + 2;
            header.InvalidateMeasure();
            Dispatcher.UIThread.RunJobs();
            Assert.True(width < column.ActualWidth, $"{width} of {column.ActualWidth}");

            HeaderMouse.DragEdge(window, column, width - column.ActualWidth);
            Assert.Equal(width, column.ActualWidth);
            Assert.True(widths.IsChosen(column));
            Assert.Equal(width, widths.WidthToSave(column));
            window.Close();
        });

        /// <summary>1.3.1 saved the widths it had made for the headers like chosen ones, but it never made a column narrower.</summary>
        [Fact]
        public Task ANarrowWidthOfAnEarlierVersionWasChosenAlsoWhenItFitsTheHeader() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Out");
            var (wide, narrow) = (grid.Columns[1], grid.Columns[2]);
            var (forWide, forNarrow) = (wide.MinWidth, narrow.MinWidth);
            Assert.True(forWide > 60 && forNarrow is > 40 and < 60, $"{forWide}, {forNarrow}");
            widths.Restore(wide, forWide, isChosen: null);
            widths.Restore(narrow, forNarrow, isChosen: null);
            widths.Fit();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([false, true], [widths.IsChosen(wide), widths.IsChosen(narrow)]);
            Assert.Equal([60, forNarrow], [widths.WidthToSave(wide), widths.WidthToSave(narrow)]);
            Assert.Equal([forWide, forNarrow], [wide.ActualWidth, narrow.ActualWidth]);
            window.Close();
        });

        [Fact]
        public Task AColumnThatIsDraggedWiderTakesItsRoomFromThoseAfterIt() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header", "The last long header");
            window.Width = NameMinWidth + grid.Columns.Skip(1).Sum(column => column.ActualWidth) + 10;
            Dispatcher.UIThread.RunJobs();
            var before = grid.Columns.Select(column => column.ActualWidth).ToList();

            HeaderMouse.DragEdge(window, grid.Columns[1], 50);

            double[] expected = [before[0], before[1] + 50, before[2], before[3] - 50];
            Assert.All(grid.Columns, column => Assert.Equal(expected[column.DisplayIndex], column.ActualWidth, 1.0));
            Assert.Equal(60, widths.WidthToSave(grid.Columns[3]));
            window.Close();
        });

        /// <summary>The columns that had made room for it got all of their width back at once, and the edge jumped away from the mouse.</summary>
        [Fact]
        public Task AColumnThatIsDraggedBackStaysWhereItIsLetGo() => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "The last long header");
            window.Width = grid.Columns.Sum(column => column.MinWidth) + 30;
            Dispatcher.UIThread.RunJobs();
            var before = grid.Columns.Select(column => column.ActualWidth).ToList();
            HeaderMouse.DragEdge(window, grid.Columns[1], 50);
            HeaderMouse.DragEdge(window, grid.Columns[1], -20);
            double[] expected = [before[0], before[1] + 30, before[2], before[3] - 30];
            Assert.All(grid.Columns, column => Assert.Equal(expected[column.DisplayIndex], column.ActualWidth, 1.0));

            HeaderMouse.DragEdge(window, grid.Columns[1], -30);
            Assert.All(grid.Columns, column => Assert.Equal(before[column.DisplayIndex], column.ActualWidth, 1.0));
            window.Close();
        });

        /// <summary>Next to a column with a star the grid lets nobody resize one while it scrolls.</summary>
        [Fact]
        public Task AColumnCanBeDraggedWiderWhereTheListScrolls() => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "The last long header");
            var needed = NameMinWidth + grid.Columns.Skip(1).Sum(column => column.ActualWidth);
            window.Width = needed - 20;
            Dispatcher.UIThread.RunJobs();
            var before = grid.Columns.Select(column => column.ActualWidth).ToList();
            Assert.Equal(needed, before.Sum(), 1.0);

            HeaderMouse.DragEdge(window, grid.Columns[1], 50);

            double[] expected = [before[0], before[1] + 50, before[2], before[3]];
            Assert.All(grid.Columns, column => Assert.Equal(expected[column.DisplayIndex], column.ActualWidth, 1.0));

            window.Width = 1200;
            Dispatcher.UIThread.RunJobs();
            Assert.True(grid.Columns[0].Width.IsStar);
            Assert.Equal(before[1] + 50, grid.Columns[1].ActualWidth, 1.0);
            Assert.Equal(grid.Bounds.Width, grid.Columns.Sum(column => column.ActualWidth), 3.0);
            window.Close();
        });

        /// <summary>So that there is less to scroll. A width that somebody has chosen stays.</summary>
        [Fact]
        public Task WhereTheListScrollsTheColumnsHaveOnlyTheRoomTheyNeed() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header", "In", "Out", "Up");
            var columns = grid.Columns;
            var chosen = columns[3];
            HeaderMouse.DragEdge(window, chosen, 90 - chosen.ActualWidth);
            Assert.True(columns[4].MinWidth < columns[4].ActualWidth, $"{columns[4].MinWidth}");
            var needed = columns.Sum(column => column.MinWidth);
            foreach (var width in new[] { needed + 1, needed - 1, needed - 100 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(width > needed, columns[0].Width.IsStar);
                Assert.All(columns.Where(column => column != chosen), column => Assert.Equal(column.MinWidth, column.ActualWidth, 1.0));
                Assert.Equal(width > needed ? chosen.MinWidth : 90, chosen.ActualWidth, 1.0);
                Assert.Equal([0, 60, 60, 90, 60, 60], columns.Select(widths.WidthToSave));
            }

            window.Width = 1200;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([90, 60, 60], columns.Skip(3).Select(column => column.ActualWidth));
            Assert.Equal(grid.Bounds.Width, columns.Sum(column => column.ActualWidth), 3.0);
            window.Close();
        });

        /// <summary>There is no room to share out where the list scrolls, so this column can be dragged like the others.</summary>
        [Fact]
        public Task TheWidthOfTheColumnWithTheRestIsRememberedWhereTheListScrolls() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header");
            var name = grid.Columns[0];
            Assert.Equal((0, false), (widths.WidthToSave(name), widths.IsChosen(name)));
            var narrow = grid.Columns.Sum(column => column.MinWidth) - 50;
            window.Width = narrow;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(NameMinWidth, name.ActualWidth);
            HeaderMouse.DragEdge(window, name, 80);
            foreach (var width in new[] { narrow, 1200, narrow })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(width > narrow, name.Width.IsStar);
                Assert.Equal(width > narrow ? 1200 - grid.Columns.Skip(1).Sum(column => column.ActualWidth) : NameMinWidth + 80, name.ActualWidth, 3.0);
                Assert.Equal((NameMinWidth + 80, true), (widths.WidthToSave(name), widths.IsChosen(name)));
            }

            window.Close();
            (window, grid, widths) = Show("A header that is too long", "Another long header");
            widths.Restore(grid.Columns[0], NameMinWidth + 80);
            Assert.True(grid.Columns[0].Width.IsStar);
            window.Width = narrow;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(NameMinWidth + 80, grid.Columns[0].ActualWidth);
            window.Close();
        });

        [Fact]
        public Task AColumnThatGaveItsRoomToAnotherHasItBackWhereTheListScrolls() => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "The last long header");
            var (dragged, last) = (grid.Columns[1], grid.Columns[3]);
            var needed = grid.Columns.Sum(column => column.MinWidth);
            window.Width = needed;
            Dispatcher.UIThread.RunJobs();
            var (wide, before) = (dragged.ActualWidth + 50, last.ActualWidth);
            HeaderMouse.DragEdge(window, dragged, 50);
            Assert.Equal(before - 50, last.ActualWidth, 1.0);

            foreach (var isEnough in new[] { false, true })
            {
                window.Width = isEnough ? needed : needed - 80;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(isEnough, grid.Columns[0].Width.IsStar);
                Assert.Equal(isEnough ? before - 50 : before, last.ActualWidth, 1.0);
                Assert.Equal(wide, dragged.ActualWidth, 1.0);
            }

            window.Close();
        });

        /// <summary>The width the column had for want of room was taken for one that somebody wants.</summary>
        [Fact]
        public Task AClickOnTheEdgeOfAHeaderChoosesNoWidth() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "In", "Out");
            var (narrow, chosen) = (grid.Columns[2], grid.Columns[3]);
            widths.Restore(chosen, 90);
            window.Width = NameMinWidth + grid.Columns.Skip(1).Sum(column => column.MinWidth);
            Dispatcher.UIThread.RunJobs();
            Assert.True(narrow.ActualWidth < 60 && chosen.ActualWidth < 90, $"{narrow.ActualWidth}, {chosen.ActualWidth}");
            foreach (var column in new[] { narrow, grid.Columns[1] })
            {
                var width = column.ActualWidth;
                var edge = HeaderMouse.EdgeOf(window, column);
                window.MouseMove(edge);
                window.MouseDown(edge, MouseButton.Left);
                window.MouseMove(edge + new Point(-3, 0));
                window.MouseMove(edge);
                window.MouseUp(edge, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(width, column.ActualWidth, 1.0);
                Assert.False(widths.IsChosen(column));
            }

            Assert.Equal([0, 60, 60, 90], grid.Columns.Select(widths.WidthToSave));

            window.Width = 1200;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([60, 90], [narrow.ActualWidth, chosen.ActualWidth]);
            window.Close();
        });

        /// <summary>
        /// A dialog can open while the button of the mouse is down. The grid went on with the drag then: the column followed the
        /// mouse, and the next click on the edge of a header sorted the list.
        /// </summary>
        [Fact]
        public Task AColumnIsLetGoWhenTheDragIsBrokenOff() => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "The last long header");
            var column = grid.Columns[1];
            var least = grid.Columns.Skip(2).Select(other => other.MinWidth).ToList();
            var edge = HeaderMouse.EdgeOf(window, column);
            BreakOffDrag(window, edge, edge + new Point(-30, 0));
            var width = column.ActualWidth;
            Assert.Equal(least, grid.Columns.Skip(2).Select(other => other.MinWidth));

            window.MouseMove(edge + new Point(40, 0));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(width, column.ActualWidth);

            HeaderMouse.DragEdge(window, column, 25);
            Assert.Equal(width + 25, column.ActualWidth, 1.0);
            window.Close();
        });

        /// <summary>The picture of the header stayed on the list, where it had been dragged to.</summary>
        [Fact]
        public Task NothingIsLeftOfAHeaderWhoseMoveIsBrokenOff() => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "The last long header");
            grid.CanUserReorderColumns = true;
            var headers = window.GetVisualDescendants().OfType<DataGridColumnHeader>().Count();
            var start = HeaderMouse.EdgeOf(window, grid.Columns[1]) + new Point(-60, 0);
            BreakOffDrag(window, start, start + new Point(80, 0));
            Assert.Equal(headers, window.GetVisualDescendants().OfType<DataGridColumnHeader>().Count());
            Assert.Equal([0, 1, 2, 3], grid.Columns.Select(column => column.DisplayIndex));
            window.Close();
        });

        /// <summary>The arrow beside the text took its room.</summary>
        [Fact]
        public Task TheHeaderTheListIsSortedByIsShownInFull() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header", "The last long header");
            var before = grid.Columns[1].ActualWidth;
            grid.Columns[1].Sort(ListSortDirection.Ascending);
            Dispatcher.UIThread.RunJobs();

            Assert.True(grid.Columns[1].ActualWidth > before, $"{grid.Columns[1].ActualWidth}");
            Assert.DoesNotContain(HeaderMouse.HeaderOf(window, grid.Columns[1]).GetVisualDescendants().OfType<TextBlock>(), text => text.TextLayout.TextLines[0].HasCollapsed);
            Assert.Equal(60, widths.WidthToSave(grid.Columns[1]));
            window.Close();
        });

        /// <summary>Shows a list with a column that has the rest and one for each of the headers, all with a width of 60.</summary>
        private static (Window Window, DataGrid Grid, ColumnWidths Widths) Show(params string[] headers) => Show(0, headers);

        private static (Window Window, DataGrid Grid, ColumnWidths Widths) Show(double widthOfValues, params string[] headers) =>
            Show(widthOfValues, ["one", "three"], headers);

        private static (Window Window, DataGrid Grid, ColumnWidths Widths) Show(double widthOfValues, string[] rows, params string[] headers)
        {
            var grid = new DataGrid { CanUserResizeColumns = true, ItemsSource = rows };
            grid.Columns.Add(new DataGridTextColumn { Header = "Name", Width = new DataGridLength(1, DataGridLengthUnitType.Star), MinWidth = NameMinWidth });
            foreach (var header in headers)
            {
                grid.Columns.Add(new DataGridTextColumn
                {
                    Header = header,
                    Binding = new Binding(nameof(string.Length)),
                    SortMemberPath = nameof(string.Length),
                    Width = new DataGridLength(60),
                });
            }

            var widths = new ColumnWidths(grid, _ => widthOfValues);
            var window = new Window { Content = grid, Width = 1200, Height = 200 };
            window.Show();
            widths.Fit();
            Dispatcher.UIThread.RunJobs();
            return (window, grid, widths);
        }

        /// <summary>Drags a header until something else takes the mouse, and lets go of the button outside the headers.</summary>
        private static void BreakOffDrag(Window window, Point from, Point to)
        {
            IPointer? pointer = null;
            window.AddHandler(InputElement.PointerPressedEvent, (_, e) => pointer = e.Pointer, handledEventsToo: true);
            window.MouseMove(from);
            window.MouseDown(from, MouseButton.Left);
            window.MouseMove(from + ((to - from) / 2));
            window.MouseMove(to);
            pointer!.Capture(null);
            window.MouseUp(new Point(20, 180), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
