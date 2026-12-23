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

        /// <summary>The columns whose width somebody has set.</summary>
        private readonly HashSet<DataGridColumn> chosen = [];

        /// <summary>Those of them of which that is not sure, until their header is measured.</summary>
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
            foreach (var column in grid.Columns)
            {
                column.PropertyChanged += this.OnColumnPropertyChanged;
            }

            // The arrow in the header takes its room from the text.
            grid.Sorting += (_, _) => this.Fit();
            grid.SizeChanged += (_, _) => this.ShareTheRest();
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
            if (!mayBeChosen || width < Least || column == this.restColumn)
            {
                return;
            }

            column.Width = new DataGridLength(width);
            this.chosen.Add(column);
            if (isChosen is null)
            {
                this.unsure.Add(column);
            }
        }

        /// <summary>
        /// Gets a value indicating whether somebody has set the width of a column, or null when that is not known: a header that has
        /// not been shown yet has not been measured either.
        /// </summary>
        public bool? IsChosen(DataGridColumn column) => this.unsure.Contains(column) ? null : this.chosen.Contains(column);

        /// <summary>
        /// Gets the width to remember. For a column that was only widened for its texts that is the declared one: the next start
        /// can be in another language, where they need another width.
        /// </summary>
        public double WidthToSave(DataGridColumn column)
        {
            if (column == this.restColumn)
            {
                return 0;
            }

            return this.chosen.Contains(column) ? column.Width.Value : this.declared[column].Width.Value;
        }

        /// <summary>Lets go of a column that is resized or moved, and takes the pictures for that off the list.</summary>
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "OnLostMouseCapture")]
        private static extern void EndDrag(DataGridColumnHeader header);

        private void FitNow()
        {
            if (this.pressed is not null)
            {
                return;
            }

            var isAnyWidthNew = false;
            foreach (var header in this.grid.GetVisualDescendants().OfType<DataGridColumnHeader>())
            {
                var column = this.grid.Columns.FirstOrDefault(c => c.Header is not null && Equals(c.Header, header.Content));
                if (column is null || !column.IsVisible || !column.Width.IsAbsolute || column == this.restColumn)
                {
                    continue;
                }

                var forValues = Math.Max(Math.Ceiling(this.widthOfValues(column)), this.declared[column].MinWidth);
                header.Measure(Size.Infinity);
                var forHeader = Math.Ceiling(header.DesiredSize.Width) + 2;
                header.InvalidateMeasure();

                // 1.3.1 saved the widths it had made for the headers like those the user had set.
                if (this.unsure.Remove(column) && column.Width.Value.Equals(forHeader))
                {
                    this.chosen.Remove(column);
                }

                var needed = Math.Max(forHeader, forValues + 2);
                if (needed > column.Width.Value && !this.chosen.Contains(column))
                {
                    column.Width = new DataGridLength(needed);
                    isAnyWidthNew = true;
                }

                // The grid squeezes its last columns first, down to this, also when others have room to spare.
                var byHand = Math.Min(column.Width.Value, this.squeezed.GetValueOrDefault(column, double.PositiveInfinity));
                var least = Math.Min(Math.Max(forHeader, forValues), byHand);
                isAnyWidthNew |= least > column.ActualWidth;
                column.MinWidth = least;
            }

            if (isAnyWidthNew)
            {
                this.ShareAgain();
            }

            this.ShareTheRest();
        }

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
        /// Where there is not enough room for all the columns, the one that has the rest gets a width of its own: next to one with
        /// a star the grid lets nobody resize a column when it scrolls.
        /// </summary>
        private void ShareTheRest()
        {
            if (this.pressed is not null)
            {
                return;
            }

            var isEnough = this.grid.Columns.Where(column => column.IsVisible).Sum(column => column.MinWidth) <= this.grid.Bounds.Width;
            if (isEnough != this.restColumn.Width.IsStar)
            {
                this.restColumn.Width = isEnough ? this.declared[this.restColumn].Width : new DataGridLength(this.restColumn.MinWidth);
            }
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
            foreach (var column in this.grid.Columns.Where(column => column.Width.IsAbsolute && column != this.restColumn))
            {
                column.MinWidth = Math.Min(column.MinWidth, Least);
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
                // The one that is dragged, and not those that make room for it.
                if (column != this.restColumn && !column.Width.Value.Equals(wanted))
                {
                    this.chosen.Add(column);
                    this.unsure.Remove(column);
                }

                if (column.ActualWidth < actual)
                {
                    this.squeezed[column] = column.ActualWidth;
                }
                else if (column.ActualWidth > actual)
                {
                    this.squeezed.Remove(column);
                }
            }

            this.Fit();
        }
    }
}
