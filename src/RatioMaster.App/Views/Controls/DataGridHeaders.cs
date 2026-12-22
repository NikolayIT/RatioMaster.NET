namespace RatioMaster.App.Views.Controls
{
    using System;
    using System.Collections.Generic;
    using System.Linq;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.Primitives;
    using Avalonia.VisualTree;

    /// <summary>
    /// Widens grid columns whose header, or what they usually show, does not fit. The default widths suit the English texts;
    /// many translations are longer, and a header cut short is hard to read even with its ellipsis and tooltip.
    /// </summary>
    public static class DataGridHeaders
    {
        /// <summary>
        /// Measures every header the grid has created and widens its column to fit it, and the width that
        /// <paramref name="widthOfValues"/> gives for what is shown below it. Columns for which <paramref name="mayWiden"/>
        /// returns false keep their width, unless it is the one their header needs, and a column is never made narrower. Where
        /// there is no room for all the columns, they keep what their header and their values need, and the grid scrolls. Only
        /// a header that somebody has cut short stays so.
        /// </summary>
        /// <returns>The columns that go by their texts now, and not by a width somebody chose.</returns>
        public static IReadOnlyList<DataGridColumn> Fit(DataGrid grid, Func<DataGridColumn, bool> mayWiden, Func<DataGridColumn, double>? widthOfValues = null)
        {
            ArgumentNullException.ThrowIfNull(grid);
            ArgumentNullException.ThrowIfNull(mayWiden);
            var fitted = new List<DataGridColumn>();
            var isAnyWidthNew = false;
            foreach (var header in grid.GetVisualDescendants().OfType<DataGridColumnHeader>())
            {
                var column = grid.Columns.FirstOrDefault(c => c.Header is not null && Equals(c.Header, header.Content));
                if (column is null || !column.Width.IsAbsolute)
                {
                    continue;
                }

                var forValues = Math.Ceiling(widthOfValues?.Invoke(column) ?? 0);
                header.Measure(Size.Infinity);
                var forHeader = Math.Ceiling(header.DesiredSize.Width) + 2;
                header.InvalidateMeasure();

                // 1.3.1 saved the widths it had made for the headers like those the user had set.
                if (mayWiden(column) || column.Width.Value.Equals(forHeader))
                {
                    fitted.Add(column);
                    var needed = Math.Max(forHeader, forValues + 2);
                    if (needed > column.Width.Value)
                    {
                        column.Width = new DataGridLength(needed);
                        isAnyWidthNew = true;
                    }
                }

                // The grid squeezes its last columns first, down to this, also when others have room to spare.
                var least = column.Width.Value < forHeader ? forValues : Math.Max(forHeader, forValues);
                if (least > column.MinWidth)
                {
                    column.MinWidth = least;
                    isAnyWidthNew = true;
                }
            }

            if (isAnyWidthNew)
            {
                ShareWidthAgain(grid);
            }

            return fitted;
        }

        /// <summary>
        /// The grid makes room for a column that gets wider by squeezing the ones after it. While its columns cannot be
        /// resized, each has its own width instead, and the one that takes what is left gives the room.
        /// </summary>
        private static void ShareWidthAgain(DataGrid grid)
        {
            var canResize = grid.CanUserResizeColumns;
            grid.SetCurrentValue(DataGrid.CanUserResizeColumnsProperty, false);
            grid.UpdateLayout();
            grid.SetCurrentValue(DataGrid.CanUserResizeColumnsProperty, canResize);
        }
    }
}
