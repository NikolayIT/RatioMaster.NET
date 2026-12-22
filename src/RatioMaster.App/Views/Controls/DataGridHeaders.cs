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
        /// returns false keep their width, and a column is never made narrower. Where there is no room for all the columns,
        /// they keep what their values need, and the grid scrolls.
        /// </summary>
        /// <returns>The columns that are wider now.</returns>
        public static IReadOnlyList<DataGridColumn> Fit(DataGrid grid, Func<DataGridColumn, bool> mayWiden, Func<DataGridColumn, double>? widthOfValues = null)
        {
            ArgumentNullException.ThrowIfNull(grid);
            ArgumentNullException.ThrowIfNull(mayWiden);
            var wider = new List<DataGridColumn>();
            var isAnyMinimumNew = false;
            foreach (var header in grid.GetVisualDescendants().OfType<DataGridColumnHeader>())
            {
                var column = grid.Columns.FirstOrDefault(c => c.Header is not null && Equals(c.Header, header.Content));
                if (column is null || !column.Width.IsAbsolute)
                {
                    continue;
                }

                var forValues = Math.Ceiling(widthOfValues?.Invoke(column) ?? 0);
                if (forValues > column.MinWidth)
                {
                    column.MinWidth = forValues;
                    isAnyMinimumNew = true;
                }

                if (!mayWiden(column))
                {
                    continue;
                }

                header.Measure(Size.Infinity);
                var needed = Math.Max(Math.Ceiling(header.DesiredSize.Width), forValues) + 2;
                header.InvalidateMeasure();
                if (needed > column.Width.Value)
                {
                    column.Width = new DataGridLength(needed);
                    wider.Add(column);
                }
            }

            if (wider.Count > 0 || isAnyMinimumNew)
            {
                ShareWidthAgain(grid);
            }

            return wider;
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
