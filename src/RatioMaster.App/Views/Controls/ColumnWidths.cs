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
    /// usually shows, and it keeps that where the window is too narrow for all of them: then the list scrolls. Narrower than that
    /// is only a column that somebody has made so.
    /// </summary>
    public sealed class ColumnWidths
    {
        /// <summary>How narrow a column can be dragged.</summary>
        private const double Least = 40;

        private readonly DataGrid grid;
        private readonly Func<DataGridColumn, double> widthOfValues;

        /// <summary>The one column that has what the others leave.</summary>
        private readonly DataGridColumn restColumn;

        /// <summary>What the view declares, before any saved width is applied.</summary>
        private readonly Dictionary<DataGridColumn, (DataGridLength Width, double MinWidth)> declared;

        /// <summary>The widths of the columns that nobody has set one for: the declared ones, or what the texts of this language need.</summary>
        private readonly Dictionary<DataGridColumn, double> usual;

        /// <summary>What the columns cannot do without in this language, once their headers are measured.</summary>
        private readonly Dictionary<DataGridColumn, double> needed = [];

        /// <summary>The widths that somebody has set. The column with the rest has its one only while the list scrolls.</summary>
        private readonly Dictionary<DataGridColumn, double> chosen = [];

        /// <summary>The columns of which that is not sure, until their header is measured.</summary>
        private readonly HashSet<DataGridColumn> unsure = [];

        /// <summary>What was left of the columns that somebody dragged others over.</summary>
        private readonly Dictionary<DataGridColumn, double> squeezed = [];

        /// <summary>The header that is pressed, and the widths the columns had then: the one they want, and what they got of it.</summary>
        private (DataGridColumnHeader Header, Dictionary<DataGridColumn, (double Wanted, double Actual)> Widths)? pressed;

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
            foreach (var column in grid.Columns)
            {
                column.PropertyChanged += this.OnColumnPropertyChanged;
            }

            // The arrow in the header takes its room from the text.
            grid.Sorting += (_, _) => this.Fit();
            grid.SizeChanged += (_, _) => this.Share();
            grid.AddHandler(InputElement.PointerPressedEvent, this.OnPressed, RoutingStrategies.Tunnel);
            grid.PointerCaptureLost += (_, _) => this.OnLetGo();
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

            this.chosen[column] = width;
            if (column == this.restColumn)
            {
                return;
            }

            column.Width = new DataGridLength(width);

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

        /// <summary>Gets the least room for a column. For one that goes by its values that is the one for the longest.</summary>
        private static double LeastWidth(DataGridColumn column) =>
            column.Width.IsAuto && column.Width.DesiredValue > column.MinWidth ? column.Width.DesiredValue : column.MinWidth;

        /// <summary>Lets go of a column that is resized or moved, and takes the pictures for that off the list.</summary>
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "OnLostMouseCapture")]
        private static extern void EndDrag(DataGridColumnHeader header);

        /// <summary>
        /// Lets a column take the room that another one gives. The grid itself allows that only when a row has been shown, so in
        /// an empty list a column could be dragged wider, but not back.
        /// </summary>
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "set_IsInitialDesiredWidthDetermined")]
        private static extern void LetTakeRoom(DataGridColumn column, bool value);

        private void FitNow()
        {
            if (this.pressed is not null)
            {
                return;
            }

            var isAnyTooNarrow = false;
            foreach (var header in this.grid.GetVisualDescendants().OfType<DataGridColumnHeader>())
            {
                var column = this.grid.Columns.FirstOrDefault(c => c.Header is not null && Equals(c.Header, header.Content));
                if (column is null || !column.IsVisible || !this.HasOwnWidth(column))
                {
                    continue;
                }

                var forValues = Math.Max(Math.Ceiling(this.widthOfValues(column)), this.declared[column].MinWidth);
                header.Measure(Size.Infinity);
                var forHeader = Math.Ceiling(header.DesiredSize.Width) + 2;
                header.InvalidateMeasure();

                // The widths it had made were saved like those the user had set.
                if (this.unsure.Remove(column) && this.chosen[column].Equals(forHeader))
                {
                    this.chosen.Remove(column);
                }

                this.needed[column] = Math.Max(forHeader, forValues);
                this.usual[column] = Math.Max(this.usual[column], Math.Max(forHeader, forValues + 2));

                // The grid squeezes its last columns first, down to this, also when others have room to spare.
                var byHand = Math.Min(
                    this.chosen.GetValueOrDefault(column, double.PositiveInfinity),
                    this.squeezed.GetValueOrDefault(column, double.PositiveInfinity));
                var least = Math.Min(this.needed[column], byHand);
                isAnyTooNarrow |= least > column.ActualWidth;
                column.MinWidth = least;
            }

            this.Share(isAnyTooNarrow);
        }

        /// <summary>Gets a value indicating whether a column has a width in pixels: not the one with the rest, or one that goes by its values.</summary>
        private bool HasOwnWidth(DataGridColumn column) => column.Width.IsAbsolute && column != this.restColumn;

        /// <summary>
        /// The grid makes room for a column that gets wider by squeezing the ones after it. While its columns cannot be
        /// resized, each has its own width instead, and the one that takes what is left gives the room.
        /// </summary>
        private void ShareAgain()
        {
            var canResize = this.grid.CanUserResizeColumns;
            this.grid.SetCurrentValue(DataGrid.CanUserResizeColumnsProperty, false);
            this.grid.UpdateLayout();
            this.grid.SetCurrentValue(DataGrid.CanUserResizeColumnsProperty, canResize);
        }

        /// <summary>
        /// Shares the width of the list among the columns. Where there is not enough of it, the list scrolls, and they have only
        /// what they need, so that there is less to scroll. The one that takes what is left gets a width of its own then: next to
        /// one with a star the grid lets nobody resize a column while it scrolls.
        /// </summary>
        private void Share(bool isAnyTooNarrow = false)
        {
            if (this.pressed is not null)
            {
                return;
            }

            var isEnough = this.grid.Columns.Where(column => column.IsVisible).Sum(LeastWidth) <= this.grid.Bounds.Width;
            var wasEnough = this.restColumn.Width.IsStar;

            // Next to a star, the grid takes the room for a column that gets wider from the ones after it.
            if (!isEnough && wasEnough)
            {
                this.restColumn.Width = new DataGridLength(Math.Max(this.restColumn.MinWidth, this.chosen.GetValueOrDefault(this.restColumn)));
            }

            foreach (var column in this.grid.Columns.Where(this.HasOwnWidth))
            {
                var width = this.OwnWidth(column, isEnough);
                if (!column.Width.Value.Equals(width))
                {
                    column.Width = new DataGridLength(width);
                    isAnyTooNarrow = true;
                }
            }

            if (isEnough && !wasEnough)
            {
                this.restColumn.Width = this.declared[this.restColumn].Width;
            }
            else if (isEnough && isAnyTooNarrow)
            {
                this.ShareAgain();
            }
        }

        private double OwnWidth(DataGridColumn column, bool isEnough)
        {
            if (this.chosen.TryGetValue(column, out var width))
            {
                return width;
            }

            return isEnough ? this.usual[column] : this.needed.GetValueOrDefault(column, this.usual[column]);
        }

        private void OnColumnPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
        {
            if (e.Property == DataGridColumn.IsVisibleProperty)
            {
                this.Fit();
            }
        }

        /// <summary>
        /// The list does not squeeze a column to less than its texts need, but somebody who drags the edge of a header can. One that
        /// gets wider that way takes its room from those after it.
        /// </summary>
        private void OnPressed(object? sender, PointerPressedEventArgs e)
        {
            if ((e.Source as Visual)?.FindAncestorOfType<DataGridColumnHeader>(includeSelf: true) is not { } header)
            {
                return;
            }

            this.pressed = (header, this.grid.Columns.ToDictionary(column => column, column => (column.Width.Value, column.ActualWidth)));
            foreach (var column in this.grid.Columns.Where(this.HasOwnWidth))
            {
                column.MinWidth = Math.Min(column.MinWidth, Least);
                LetTakeRoom(column, true);
            }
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
            foreach (var (column, (wanted, actual)) in drag.Widths)
            {
                // The one that is dragged, and not those that make room for it. After a click on an edge the grid wants what it
                // shows, also where that is less than the column is to have, and one that went by its values has a width of its own.
                var isSameAsBefore = column.ActualWidth.Equals(actual);
                var isDragged = !isSameAsBefore || !this.declared[column].Width.IsAbsolute;
                if (isDragged && column.Width.IsAbsolute && !column.Width.Value.Equals(wanted))
                {
                    this.chosen[column] = column.Width.Value;
                    this.unsure.Remove(column);
                }

                if (isSameAsBefore)
                {
                    continue;
                }

                // Also one that has got a part of its room back.
                if (column.ActualWidth < column.Width.Value)
                {
                    this.squeezed[column] = column.ActualWidth;
                }
                else
                {
                    this.squeezed.Remove(column);
                }
            }

            this.Fit();
        }
    }
}
