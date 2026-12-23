namespace RatioMaster.App.Views.Controls
{
    using System;
    using System.Collections.Generic;
    using System.Linq;
    using System.Runtime.CompilerServices;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.Primitives;
    using Avalonia.Input;
    using Avalonia.Interactivity;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    /// <summary>
    /// The widths of the columns of a list. The declared ones suit the English texts; many translations are longer, and a header
    /// cut short is hard to read even with its ellipsis and tooltip. So a column gets the room that its header needs, and what it
    /// usually shows, and it keeps that where the window is too narrow for all of them: then the list scrolls. A column that
    /// somebody has dragged has the width it was given.
    /// </summary>
    public sealed class ColumnWidths
    {
        /// <summary>How narrow a column can be dragged.</summary>
        private const double Least = 40;

        private readonly DataGrid grid;
        private readonly Func<DataGridColumn, double> widthOfValues;

        /// <summary>The one column that has what the others leave.</summary>
        private readonly DataGridColumn restColumn;

        /// <summary>What the view declares.</summary>
        private readonly Dictionary<DataGridColumn, (DataGridLength Width, double MinWidth)> declared;

        /// <summary>The widths of the columns that nobody has set one for: the declared ones, or what the texts of this language need.</summary>
        private readonly Dictionary<DataGridColumn, double> usual;

        /// <summary>What the columns cannot do without: the declared least widths, and more where the texts of this language need it.</summary>
        private readonly Dictionary<DataGridColumn, double> needed = [];

        /// <summary>
        /// The widths that somebody has set. For the column with the rest that is the least one. They are whole numbers, as all the
        /// others are, so that they add up to the width of the list: a sum that is wrong in its last digit can be too much for the
        /// grid, which then scrolls, or makes the columns a pixel wider.
        /// </summary>
        private readonly Dictionary<DataGridColumn, double> chosen = [];

        /// <summary>The columns of which that is not sure, until their header is measured.</summary>
        private readonly HashSet<DataGridColumn> unsure = [];

        /// <summary>The header that is pressed, and the widths the columns had then.</summary>
        private (DataGridColumnHeader Header, Dictionary<DataGridColumn, DataGridLength> Widths)? pressed;

        /// <summary>
        /// Initializes a new instance of the <see cref="ColumnWidths"/> class for a list with one column that has a star for its
        /// width. <paramref name="widthOfValues"/> gives what a column needs for the values it usually shows, if that is more than
        /// its declared least width.
        /// </summary>
        public ColumnWidths(DataGrid grid, Func<DataGridColumn, double>? widthOfValues = null)
        {
            ArgumentNullException.ThrowIfNull(grid);
            this.grid = grid;
            this.widthOfValues = widthOfValues ?? (_ => 0);
            this.restColumn = grid.Columns.Single(column => column.Width.IsStar);
            this.declared = grid.Columns.ToDictionary(column => column, column => (column.Width, column.MinWidth));
            this.usual = grid.Columns.ToDictionary(column => column, column => column.Width.Value);

            // Next to a star the grid itself shares the room when a column is dragged, and cuts the last ones short for it. The
            // one with the star cannot be dragged at all.
            this.restColumn.Width = new DataGridLength(this.restColumn.MinWidth);
            foreach (var column in grid.Columns)
            {
                if (this.declared[column].Width.IsAbsolute)
                {
                    this.needed[column] = Math.Max(Least, column.MinWidth);
                    column.MinWidth = Least;
                }

                column.PropertyChanged += this.OnColumnPropertyChanged;
            }

            // The arrow in the header takes its room from the text.
            grid.Sorting += (_, _) => this.Fit();

            // The first comes in time for the layout of a window that is being resized. The other one is for a column that goes
            // by its values, when a longer one has come.
            grid.SizeChanged += (_, _) => this.Share();
            grid.LayoutUpdated += (_, _) => this.Share();
            grid.AddHandler(InputElement.PointerPressedEvent, this.OnPressed, RoutingStrategies.Tunnel);
            grid.PointerCaptureLost += (_, _) => this.OnLetGo();
        }

        /// <summary>
        /// Gets the width that a column needs for the longest of these values. The size of the text and the space before it are
        /// the ones in the styles of the list.
        /// </summary>
        public static double WidthOf(DataGrid grid, double fontSize, double spaceBefore, params IEnumerable<string> values)
        {
            ArgumentNullException.ThrowIfNull(grid);

            // The last two are for what is lost where a pixel of the screen is not one of the window, as each part begins on a
            // whole one.
            var text = new TextBlock { FontFamily = grid.FontFamily, FontSize = fontSize, Padding = new Thickness(spaceBefore, 0, 8 + 2, 0) };
            return values.Select(WidthOf).DefaultIfEmpty().Max();

            double WidthOf(string value)
            {
                text.Text = value;
                text.Measure(Size.Infinity);
                return text.DesiredSize.Width;
            }
        }

        /// <summary>
        /// Gives every column the room it needs. The header of a column that was hidden, or one that has got an arrow, can be
        /// measured after the next layout only.
        /// </summary>
        public void Fit() => Dispatcher.UIThread.Post(this.FitNow, DispatcherPriority.Loaded);

        /// <summary>
        /// Gives a column the width that was remembered for it, if somebody has chosen it. When <paramref name="isChosen"/> is null
        /// that is not known.
        /// </summary>
        public void Restore(DataGridColumn column, double width, bool? isChosen = true)
        {
            var mayBeChosen = isChosen ?? !width.Equals(this.declared[column].Width.Value);
            if (!mayBeChosen || width < Least)
            {
                return;
            }

            this.chosen[column] = Math.Round(width);
            if (column == this.restColumn)
            {
                return;
            }

            column.Width = new DataGridLength(this.chosen[column]);

            // 1.3.1 made columns wider for their headers, and never narrower.
            if (isChosen is null && width > this.declared[column].Width.Value)
            {
                this.unsure.Add(column);
            }
        }

        /// <summary>
        /// Gets a value indicating whether somebody has set the width of a column, or null when that is not known: a header that has
        /// not been shown yet has not been measured either.
        /// </summary>
        public bool? IsChosen(DataGridColumn column) => this.unsure.Contains(column) ? null : this.chosen.ContainsKey(column);

        /// <summary>
        /// Gets the width to remember. For a column that was only widened for its texts that is the declared one: the next start
        /// can be in another language, where they need another width.
        /// </summary>
        public double WidthToSave(DataGridColumn column) =>
            this.chosen.GetValueOrDefault(column, column == this.restColumn ? 0 : this.declared[column].Width.Value);

        /// <summary>Lets go of a column that is resized or moved, and takes the pictures for that off the list.</summary>
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "OnLostMouseCapture")]
        private static extern void EndDrag(DataGridColumnHeader header);

        /// <summary>
        /// Gets the room that the list has for its rows, or null when it had none yet. Its width can differ from that of the control
        /// by a part of a pixel, and columns that need more make the list scroll.
        /// </summary>
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_RowsPresenterAvailableSize")]
        private static extern Size? RoomForRows(DataGrid grid);

        private void FitNow()
        {
            if (this.pressed is not null)
            {
                return;
            }

            foreach (var header in this.grid.GetVisualDescendants().OfType<DataGridColumnHeader>())
            {
                var column = this.grid.Columns.FirstOrDefault(c => c.Header is not null && Equals(c.Header, header.Content));
                if (column is null || !column.IsVisible || !this.declared[column].Width.IsAbsolute)
                {
                    continue;
                }

                var forValues = Math.Max(Math.Ceiling(this.widthOfValues(column)), Math.Max(Least, this.declared[column].MinWidth));
                header.Measure(Size.Infinity);
                var forHeader = Math.Ceiling(header.DesiredSize.Width) + 2;
                header.InvalidateMeasure();

                // The widths it had made were saved like those the user had set. The last header has no line at its end, so the
                // width it had is a little smaller than the one it needs with a column behind it.
                if (this.unsure.Remove(column) && Math.Abs(this.chosen[column] - forHeader) <= 2)
                {
                    this.chosen.Remove(column);
                }

                this.needed[column] = Math.Max(forHeader, forValues);
                this.usual[column] = Math.Max(this.usual[column], Math.Max(forHeader, forValues + 2));
            }

            this.Share();
        }

        /// <summary>
        /// Shares the width of the list among the columns. Where it is not enough for their usual widths they give what they can
        /// spare, the last ones first, and where that is not enough either the list scrolls.
        /// </summary>
        private void Share()
        {
            if (this.pressed is not null || this.grid.Bounds.Width <= 0)
            {
                return;
            }

            var least = Math.Max(this.restColumn.MinWidth, this.chosen.GetValueOrDefault(this.restColumn));
            var missing = least - this.LeftByOthers();
            foreach (var column in this.Others().OrderByDescending(column => column.DisplayIndex))
            {
                var width = this.FullWidth(column);
                var spare = this.chosen.ContainsKey(column) ? 0 : width - this.needed.GetValueOrDefault(column, width);
                var given = Math.Clamp(missing, 0, spare);
                missing -= given;
                SetWidth(column, width - given);
            }

            SetWidth(this.restColumn, least - Math.Min(missing, 0));

            static void SetWidth(DataGridColumn column, double width)
            {
                if (column.Width.IsAbsolute && !column.Width.Value.Equals(width))
                {
                    column.Width = new DataGridLength(width);
                }
            }
        }

        private IEnumerable<DataGridColumn> Others() => this.grid.Columns.Where(column => column.IsVisible && column != this.restColumn);

        /// <summary>Gets what is left of the width of the list when the other columns have all they want, which can be less than nothing.</summary>
        private double LeftByOthers()
        {
            var width = RoomForRows(this.grid)?.Width ?? this.grid.Bounds.Width;
            return width - this.Others().Sum(this.FullWidth);
        }

        /// <summary>Gets the width of a column in a list that has room enough. For one that goes by its values that is the one for the longest.</summary>
        private double FullWidth(DataGridColumn column)
        {
            if (this.chosen.TryGetValue(column, out var width))
            {
                return width;
            }

            if (!column.Width.IsAuto)
            {
                return this.usual[column];
            }

            return column.Width.DesiredValue > column.MinWidth ? column.Width.DesiredValue : column.MinWidth;
        }

        private void OnColumnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == DataGridColumn.IsVisibleProperty)
            {
                this.Fit();
            }
        }

        private void OnPressed(object? sender, PointerPressedEventArgs e)
        {
            if ((e.Source as Visual)?.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true) is not { } header)
            {
                return;
            }

            // Another button can be pressed in the middle of a drag.
            this.pressed = (header, this.pressed?.Widths ?? this.grid.Columns.ToDictionary(column => column, column => column.Width));

            // What the others leave it has anyway, so it cannot be dragged narrower than that.
            this.restColumn.MinWidth = Math.Clamp(this.LeftByOthers(), this.restColumn.MinWidth, this.restColumn.ActualWidth);
        }

        private void OnLetGo()
        {
            if (this.pressed is not { } drag)
            {
                return;
            }

            // A dialog can open in the middle of it, and the grid does this only when the button is let go over a header.
            this.pressed = null;
            EndDrag(drag.Header);
            var leastOfRest = this.restColumn.MinWidth;
            this.restColumn.MinWidth = this.declared[this.restColumn].MinWidth;
            foreach (var (column, width) in drag.Widths)
            {
                if (column.ActualWidth.Equals(width.DisplayValue))
                {
                    // After a click on its edge one that goes by its values would have a width of its own.
                    column.Width = width;
                }
                else if (column == this.restColumn && column.Width.Value <= leastOfRest)
                {
                    // Dragged back as far as it goes: it has what the others leave again.
                    this.chosen.Remove(column);
                }
                else if (column.Width.IsAbsolute)
                {
                    // In the direction it was dragged in: what has just come to fit goes on fitting.
                    var value = column.Width.Value;
                    this.chosen[column] = value > width.DisplayValue ? Math.Ceiling(value) : Math.Floor(value);
                    this.unsure.Remove(column);
                }
            }

            this.Fit();
        }
    }
}
