namespace RatioMaster.App.Tests.Views
{
    using System.ComponentModel;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.Primitives;
    using Avalonia.Data;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.Layout;
    using Avalonia.Media;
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

        /// <summary>The last one gave its room away first, and was cut short.</summary>
        [Fact]
        public Task AHeaderIsNotCutShortForWantOfRoomButByTheUser() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("In", "A header the user has cut short", "Another long header");
            widths.Restore(grid.Columns[1], 200);
            widths.Restore(grid.Columns[2], 45);
            var last = HeaderMouse.WidthFor(window, grid.Columns[3]);
            Assert.True(last > 100, $"{last}");
            foreach (var width in new[] { NameMinWidth + 200 + 45 + last, 250 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal([NameMinWidth, 200, 45, last], grid.Columns.Select(column => column.ActualWidth));
            }

            Assert.Equal([0, 200, 45, 60], grid.Columns.Select(widths.WidthToSave));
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

            var width = HeaderMouse.WidthFor(window, column);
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
            var (forWide, forNarrow) = (HeaderMouse.WidthFor(window, wide), HeaderMouse.WidthFor(window, narrow));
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

        /// <summary>The last columns made room for one that was dragged wider, and were cut short. One that got narrower gave it to the last.</summary>
        [Theory]
        [InlineData(FlowDirection.LeftToRight)]
        [InlineData(FlowDirection.RightToLeft)]
        public Task AColumnThatIsDraggedSharesWithTheOneThatHasTheRest(FlowDirection direction) => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header", "The last long header");
            window.FlowDirection = direction;
            Dispatcher.UIThread.RunJobs();
            var expected = grid.Columns.Select(column => column.ActualWidth).ToList();
            foreach (var column in grid.Columns.Skip(1))
            {
                foreach (var by in new[] { 50, -80, 20 })
                {
                    HeaderMouse.DragEdge(window, column, direction == FlowDirection.LeftToRight ? by : -by);
                    expected[column.DisplayIndex] += by;
                    expected[0] -= by;
                    Assert.All(grid.Columns, other => Assert.Equal(expected[other.DisplayIndex], other.ActualWidth, 1.0));
                }
            }

            Assert.Equal([false, true, true, true], grid.Columns.Select(widths.IsChosen));
            Assert.All(grid.Columns.Skip(1), column => Assert.Equal(expected[column.DisplayIndex], widths.WidthToSave(column), 1.0));
            window.Close();
        });

        [Fact]
        public Task WhenThereIsNoRestTheLastColumnsGiveWhatTheyCanSpareAndThenTheListScrolls() => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "In", "Out", "Another long header");
            var before = grid.Columns.Select(column => column.ActualWidth).ToList();
            var needed = grid.Columns.Skip(1).Select(column => Math.Max(HeaderMouse.WidthFor(window, column), 40)).Prepend(NameMinWidth).ToList();
            var spare = before[3] - needed[3];
            Assert.True(spare > 5 && before[2] - needed[2] > 5, $"{spare}, {before[2] - needed[2]}");
            before[0] = NameMinWidth + 10;
            window.Width = before.Sum();
            Dispatcher.UIThread.RunJobs();
            var dragged = grid.Columns[1];

            HeaderMouse.DragEdge(window, dragged, 10 + spare + 3);
            AssertWidths(NameMinWidth, before[1] + 10 + spare + 3, before[2] - 3, needed[3], before[4]);
            Assert.False(IsScrolling(window));

            HeaderMouse.DragEdge(window, dragged, 100);
            AssertWidths(NameMinWidth, before[1] + 10 + spare + 103, needed[2], needed[3], needed[4]);
            Assert.True(IsScrolling(window));

            HeaderMouse.DragEdge(window, dragged, before[1] - dragged.ActualWidth);
            AssertWidths([.. before]);
            Assert.False(IsScrolling(window));
            window.Close();

            // The header of the last column needs a pixel more while there is room beside it, for the line there.
            void AssertWidths(params double[] expected) =>
                Assert.All(grid.Columns, column => Assert.Equal(expected[column.DisplayIndex], column.ActualWidth, 1.5));
        });

        /// <summary>Its edge did nothing, unless the list was scrolling.</summary>
        [Fact]
        public Task TheColumnWithTheRestCanBeDraggedWider() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header");
            var (name, others) = (grid.Columns[0], grid.Columns.Skip(1).Sum(column => column.ActualWidth));
            var rest = name.ActualWidth;
            Assert.Equal(1200 - others, rest, 1.0);
            Assert.Equal((0, false), (widths.WidthToSave(name), widths.IsChosen(name)));

            // Nothing else wants the room.
            HeaderMouse.DragEdge(window, name, -50);
            Assert.Equal(rest, name.ActualWidth);
            Assert.False(widths.IsChosen(name));

            HeaderMouse.DragEdge(window, name, 80);
            foreach (var width in new[] { 1200, 1600, 800 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(Math.Max(rest + 80, width - others), name.ActualWidth, 1.0);
                Assert.Equal((rest + 80, true), (widths.WidthToSave(name), widths.IsChosen(name)));
                Assert.Equal(width < 1600, IsScrolling(window));
            }

            // It has no more than that where the list scrolls, so there it can be dragged narrower.
            HeaderMouse.DragEdge(window, name, -300);
            Assert.Equal(rest - 220, name.ActualWidth, 1.0);
            window.Close();

            (window, grid, widths) = Show("A header that is too long", "Another long header");
            widths.Restore(grid.Columns[0], 180);
            window.Width = 300;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(180, grid.Columns[0].ActualWidth);
            window.Close();
        });

        /// <summary>It kept the width that it had then, so the list scrolled when the window became smaller, with little more than the names in it.</summary>
        [Theory]
        [InlineData(1200, 800, 1)]
        [InlineData(300, 700, 1)]
        [InlineData(1200.4, 800, 1.25)]
        [InlineData(1200.4, 800, 1.5)]
        [InlineData(1200.4, 800, 1.75)]
        public Task TheNameThatIsDraggedBackHasWhatTheOthersLeaveAgain(double width, double nextWidth, double scaling) => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "In", "Out");
            var name = grid.Columns[0];
            window.SetRenderScaling(scaling);
            window.Width = width;
            widths.Fit();
            Dispatcher.UIThread.RunJobs();
            var before = name.ActualWidth;

            HeaderMouse.DragEdge(window, name, 40);
            Assert.Equal(before + 40, name.ActualWidth, 1.0);
            Assert.True(widths.IsChosen(name));
            HeaderMouse.DragEdge(window, name, -90);
            Assert.Equal((before, false), (name.ActualWidth, widths.IsChosen(name)));
            Assert.Equal(0, widths.WidthToSave(name));

            window.Width = nextWidth;
            Dispatcher.UIThread.RunJobs();
            Assert.False(IsScrolling(window));
            Assert.Equal(nextWidth, grid.Columns.Sum(column => column.ActualWidth), 0.001);
            window.Close();
        });

        /// <summary>So that there is less to scroll. A width that somebody has chosen stays.</summary>
        [Fact]
        public Task WhereTheListScrollsTheColumnsHaveOnlyTheRoomTheyNeed() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header", "In", "Out", "Up");
            var columns = grid.Columns;
            HeaderMouse.DragEdge(window, columns[3], 90 - columns[3].ActualWidth);
            var needed = columns.Skip(1).Select(column => Math.Max(HeaderMouse.WidthFor(window, column), 40)).Prepend(NameMinWidth).ToList();
            needed[3] = 90;
            Assert.True(needed[4] < columns[4].ActualWidth, $"{needed[4]}");
            foreach (var width in new[] { needed.Sum(), needed.Sum() - 1, needed.Sum() - 100 })
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                Assert.All(columns, column => Assert.Equal(needed[column.DisplayIndex], column.ActualWidth, 1.0));
                Assert.Equal([0, 60, 60, 90, 60, 60], columns.Select(widths.WidthToSave));
                Assert.Equal(width < needed.Sum(), IsScrolling(window));
            }

            window.Width = 1200;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal([90, 60, 60], columns.Skip(3).Select(column => column.ActualWidth));
            Assert.Equal(grid.Bounds.Width, columns.Sum(column => column.ActualWidth), 0.01);
            window.Close();
        });

        /// <summary>Also where a pixel of the screen is not one of the window.</summary>
        [Theory]
        [InlineData(1)]
        [InlineData(1.25)]
        [InlineData(1.5)]
        [InlineData(1.75)]
        public Task AListThatHasRoomEnoughIsFilledAndDoesNotScroll(double scaling) => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "In", "Out", "Up");
            window.SetRenderScaling(scaling);
            for (var width = 850.0; width < 860; width += 0.7)
            {
                window.Width = width;
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(grid.Bounds.Width, grid.Columns.Sum(column => column.ActualWidth), 1.0);
                Assert.False(IsScrolling(window), $"{width} at {scaling}");
            }

            window.Close();
        });

        /// <summary>The grid took the last digits of the sum, which are a matter of rounding, for a width it has no room for.</summary>
        [Theory]
        [InlineData(2656, new[] { 416, 402, 227, 164, 276, 106, 290 })]
        [InlineData(2437, new[] { 241, 389, 302, 134, 122, 87, 141, 73 })]
        [InlineData(2524, new[] { 217, 285, 389, 75, 113, 80, 87, 115, 323 })]
        public Task PartsOfAPixelDoNotMakeTheListScroll(int pixels, int[] pixelsOfColumns) => UiThread.Run(() =>
        {
            const double Scaling = 1.75;
            var (window, grid, widths) = Show([.. pixelsOfColumns.Select(width => $"{width}")]);
            window.SetRenderScaling(Scaling);
            foreach (var column in grid.Columns.Skip(1))
            {
                widths.Restore(column, pixelsOfColumns[column.DisplayIndex - 1] / Scaling);
            }

            window.Width = pixels / Scaling;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(pixels / Scaling, grid.Bounds.Width);
            Assert.Equal(grid.Bounds.Width, grid.Columns.Sum(column => column.ActualWidth), 0.000001);
            Assert.False(IsScrolling(window));
            window.Close();
        });

        /// <summary>A text that has just come to fit is not cut short again when the button is let go, and a list that has just come to fit does not scroll.</summary>
        [Theory]
        [InlineData(2.4, 0, 1)]
        [InlineData(3.2, 0, 1)]
        [InlineData(-26.4, -1, 0)]
        [InlineData(-27.2, -1, 0)]
        public Task AWidthIsRoundedInTheDirectionItWasDraggedIn(double by, double least, double most) => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header");
            window.SetRenderScaling(1.25);
            var column = grid.Columns[1];
            var before = column.ActualWidth;
            HeaderMouse.DragEdge(window, column, by);
            Assert.InRange(column.ActualWidth, before + by + least, before + by + most);
            Assert.Equal(Math.Round(column.ActualWidth), column.ActualWidth);
            Assert.Equal(column.ActualWidth, widths.WidthToSave(column));
            window.Close();
        });

        /// <summary>
        /// The grid rounds up where a column ends, so one that begins a billionth before a pixel was a pixel too wide. The width can
        /// have been chosen on another screen, where a pixel is a part of one here.
        /// </summary>
        [Theory]
        [InlineData(100)]
        [InlineData(146.428571428571)]
        public Task AHeaderIsAsWideAsItsColumn(double chosen) => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "In", "Out", "Up");
            widths.Restore(grid.Columns[2], chosen);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(grid.Columns.Select(column => column.ActualWidth), grid.Columns.Select(column => HeaderMouse.HeaderOf(window, column).Bounds.Width));
            Assert.Equal(grid.Bounds.Width, grid.Columns.Sum(column => column.ActualWidth));
            window.Close();
        });

        /// <summary>The grid does not know its width before it had room for a row, and gives the sum of the columns instead.</summary>
        [Fact]
        public Task AListWithoutRoomForItsRowsSettles() => UiThread.Run(() =>
        {
            var (grid, _) = Create(widthOfValues: 0, ["one", "three"], "One", "Two");
            var window = new Window { Content = new Border { Height = 10, Child = grid }, Width = 1200, Height = 200 };
            var layouts = 0;
            grid.LayoutUpdated += (_, _) =>
            {
                // It would go on for ever.
                if (++layouts == 100)
                {
                    window.Close();
                }
            };
            window.Show();
            Dispatcher.UIThread.RunJobs();
            Assert.InRange(layouts, 1, 10);
            Assert.Equal(1200, grid.Columns.Sum(column => column.ActualWidth), 1.0);
            window.Close();
        });

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public Task AListThatWasScrolledIsAllThereWhenItFitsAgain(bool isDragged) => UiThread.Run(() =>
        {
            var (window, grid, _) = Show("A header that is too long", "Another long header", "The last long header");
            var needed = grid.Columns.Skip(1).Sum(column => column.ActualWidth) + NameMinWidth;
            window.Width = needed - 90;
            Dispatcher.UIThread.RunJobs();
            grid.ScrollIntoView("three", grid.Columns[3]);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(-90, Left(), 1.0);

            if (isDragged)
            {
                HeaderMouse.DragEdge(window, grid.Columns[2], -100);
            }
            else
            {
                window.Width = needed + 10;
                Dispatcher.UIThread.RunJobs();
            }

            Assert.False(IsScrolling(window));
            Assert.Equal(0, Left());
            window.Close();

            double Left() => HeaderMouse.HeaderOf(window, grid.Columns[0]).TranslatePoint(default, grid)!.Value.X;
        });

        /// <summary>The width the column had for want of room was taken for one that somebody wants.</summary>
        [Fact]
        public Task AClickOnTheEdgeOfAHeaderChoosesNoWidth() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "In", "Out");
            widths.Restore(grid.Columns[3], 90);
            window.Width = NameMinWidth + 60 + 90 + HeaderMouse.WidthFor(window, grid.Columns[1]) - 5;
            Dispatcher.UIThread.RunJobs();
            var before = grid.Columns.Select(column => column.ActualWidth).ToList();
            Assert.Equal((NameMinWidth, 90), (before[0], before[3]));
            Assert.Equal(55, before[2], 0.001);
            foreach (var column in grid.Columns)
            {
                var edge = HeaderMouse.EdgeOf(window, column);
                window.MouseMove(edge);
                window.MouseDown(edge, MouseButton.Left);
                window.MouseMove(edge + new Point(3, 0));
                window.MouseMove(edge);
                window.MouseUp(edge, MouseButton.Left);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(before, grid.Columns.Select(other => other.ActualWidth));
                Assert.Equal([0, 60, 60, 90], grid.Columns.Select(widths.WidthToSave));
            }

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
            var edge = HeaderMouse.EdgeOf(window, column);
            BreakOffDrag(window, edge, edge + new Point(-30, 0));
            var width = column.ActualWidth;

            window.MouseMove(edge + new Point(40, 0));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(width, column.ActualWidth);

            HeaderMouse.DragEdge(window, column, 25);
            Assert.Equal(width + 25, column.ActualWidth, 1.0);
            window.Close();
        });

        [Fact]
        public Task ASecondButtonDoesNotUndoADrag() => UiThread.Run(() =>
        {
            var (window, grid, widths) = Show("A header that is too long", "Another long header");
            var column = grid.Columns[1];
            var width = column.ActualWidth;
            var edge = HeaderMouse.EdgeOf(window, column);
            var end = edge + new Point(50, 0);
            window.MouseMove(edge);
            window.MouseDown(edge, MouseButton.Left);
            window.MouseMove(end);
            window.MouseDown(end, MouseButton.Right);
            window.MouseUp(end, MouseButton.Right);
            window.MouseUp(end, MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(width + 50, column.ActualWidth, 1.0);
            Assert.True(widths.IsChosen(column));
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
            var (grid, widths) = Create(widthOfValues, rows, headers);
            var window = new Window { Content = grid, Width = 1200, Height = 200 };
            window.Show();
            widths.Fit();
            Dispatcher.UIThread.RunJobs();
            return (window, grid, widths);
        }

        private static (DataGrid Grid, ColumnWidths Widths) Create(double widthOfValues, string[] rows, params string[] headers)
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

            return (grid, new ColumnWidths(grid, _ => widthOfValues));
        }

        private static bool IsScrolling(Window window) =>
            window.GetVisualDescendants().OfType<ScrollBar>().Single(bar => bar.Orientation == Orientation.Horizontal && bar.TemplatedParent is DataGrid).IsVisible;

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
