namespace RatioMaster.App.Pictures
{
    using System.Globalization;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.Presenters;
    using Avalonia.Controls.Primitives;
    using Avalonia.Layout;
    using Avalonia.VisualTree;
    using RatioMaster.App.ViewModels;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tracker;

    /// <summary>Finds the texts and boxes of a window that are cut off, or did not get the room they need.</summary>
    internal static class CutTexts
    {
        /// <summary>Less than a pixel comes from rounding, and nobody sees it.</summary>
        private const double Tolerance = 0.6;

        public static IEnumerable<string> Find(Window window)
        {
            var cut = new List<Control>();
            foreach (var control in window.GetVisualDescendants().OfType<Control>().Where(IsLookedAt))
            {
                // The text in a button that is cut off goes without saying.
                if (!cut.Exists(box => box.IsVisualAncestorOf(control)) && FindProblem(control, window) is { } problem)
                {
                    cut.Add(control);
                    yield return $"{control.GetType().Name} \"{ContentOf(control)}\" {problem}, in {string.Join(" < ", PlaceOf(control))}";
                }
            }
        }

        /// <summary>All texts, and of the boxes and buttons those that are not themselves a part of another one.</summary>
        private static bool IsLookedAt(Control control) => control.IsEffectivelyVisible && control switch
        {
            TextBlock text => !string.IsNullOrEmpty(text.Text),
            NumericUpDown or ComboBox or Button or CheckBox or TextBox or RadioButton or Image => control.TemplatedParent is null,
            _ => false,
        };

        /// <summary>The name of a torrent and what its tracker says. The lists have to shorten them, and show all of it elsewhere.</summary>
        private static bool CanBeOfAnyLength(TextBlock text) => text.DataContext switch
        {
            TorrentItemViewModel torrent => text.Text == torrent.DisplayName || (torrent.State == TorrentSessionState.Error && text.Text == torrent.StatusText),
            TrackerExchange exchange => text.Text == exchange.Error,
            _ => false,
        };

        private static string? FindProblem(Control control, Window window)
        {
            if (control is TextBlock text)
            {
                var lines = text.TextLayout.TextLines;
                if (lines.Any(line => line.HasCollapsed))
                {
                    return CanBeOfAnyLength(text) ? null : "is shortened with an ellipsis";
                }

                var needed = lines.Max(line => line.Width);
                var room = text.Bounds.Width - text.Padding.Left - text.Padding.Right;
                if (needed > room + 1)
                {
                    return Invariant($"needs {needed:0} and has {room:0}");
                }
            }

            var box = PlaceIn(window, control);
            var (left, right) = VisibleFromSideToSide(control, window);
            if (box.Left < left - Tolerance || box.Right > right + Tolerance)
            {
                return Invariant($"is cut off at the side: {box.Left:0} to {box.Right:0}, of which {left:0} to {right:0} can be seen");
            }

            return VisibleFromTopToBottom(control, window) is var (top, bottom) && (box.Top < top - Tolerance || box.Bottom > bottom + Tolerance)
                ? Invariant($"is cut off above or below: {box.Top:0} to {box.Bottom:0}, of which {top:0} to {bottom:0} can be seen")
                : null;
        }

        /// <summary>Gets what can be seen of a place from side to side. Only the lists can be scrolled there.</summary>
        private static (double Left, double Right) VisibleFromSideToSide(Visual visual, Window window)
        {
            var (left, right) = (double.NegativeInfinity, double.PositiveInfinity);
            foreach (var parent in visual.GetVisualAncestors())
            {
                if (parent == window || parent.ClipToBounds || parent is ScrollContentPresenter)
                {
                    var place = parent == window ? new Rect(window.ClientSize) : PlaceIn(window, parent);
                    (left, right) = (Math.Max(left, place.Left), Math.Min(right, place.Right));
                }

                if (parent is DataGridCell or DataGridColumnHeader && IsScrolledSideways(parent.FindAncestorOfType<DataGrid>()!))
                {
                    break;
                }
            }

            return (left, right);
        }

        /// <summary>The same from top to bottom, or nothing for what can be scrolled up and down.</summary>
        private static (double Top, double Bottom)? VisibleFromTopToBottom(Visual visual, Window window)
        {
            var (top, bottom) = (0.0, window.ClientSize.Height);
            foreach (var parent in visual.GetVisualAncestors().Where(parent => parent != window))
            {
                if (parent is ScrollContentPresenter || IsPartOfList(parent))
                {
                    return null;
                }

                if (parent.ClipToBounds)
                {
                    var place = PlaceIn(window, parent);
                    (top, bottom) = (Math.Max(top, place.Top), Math.Min(bottom, place.Bottom));
                }
            }

            return (top, bottom);
        }

        private static Rect PlaceIn(Window window, Visual visual) =>
            visual.TransformToVisual(window) is { } transform ? new Rect(visual.Bounds.Size).TransformToAABB(transform) : default;

        /// <summary>Tells whether the columns of a list need more room than it has, so that it has got a scroll bar for them.</summary>
        private static bool IsScrolledSideways(DataGrid list) =>
            list.GetVisualDescendants().OfType<ScrollBar>().Any(bar => bar is { Orientation: Orientation.Horizontal, IsVisible: true });

        private static bool IsPartOfList(Visual visual) => visual.GetType().Name.StartsWith("DataGrid", StringComparison.Ordinal);

        private static string ContentOf(Control control) => control switch
        {
            TextBlock text => text.Text!,
            ContentControl { Content: string content } => content,
            NumericUpDown number => number.Value?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
            TextBox text => text.Text ?? string.Empty,
            ComboBox list => list.SelectedItem?.ToString() ?? string.Empty,
            _ => control.Name ?? string.Empty,
        };

        /// <summary>Gets the nearest things with a name that says where to look.</summary>
        private static IEnumerable<string> PlaceOf(Visual visual) => visual.GetVisualAncestors()
            .Where(parent => parent is UserControl or Window or Expander or TabItem or Button || IsPartOfList(parent))
            .Select(parent => parent.GetType().Name)
            .Distinct()
            .Take(3);

        private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
    }
}
