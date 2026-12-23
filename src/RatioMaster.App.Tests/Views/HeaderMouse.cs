namespace RatioMaster.App.Tests.Views
{
    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Headless;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    /// <summary>Drags the headers of a list with the mouse.</summary>
    internal static class HeaderMouse
    {
        public static DataGridColumnHeader HeaderOf(Window window, DataGridColumn column) =>
            window.GetVisualDescendants().OfType<DataGridColumnHeader>().Single(header => Equals(header.Content, column.Header));

        /// <summary>Gets the width that the header of a column needs, as the list gives it.</summary>
        public static double WidthFor(Window window, DataGridColumn column)
        {
            var header = HeaderOf(window, column);
            header.Measure(Size.Infinity);
            var width = Math.Ceiling(header.DesiredSize.Width) + 2;
            header.InvalidateMeasure();
            Dispatcher.UIThread.RunJobs();
            return width;
        }

        /// <summary>Gets the point of the right edge of a header, where it can be dragged to resize the column.</summary>
        public static Point EdgeOf(Window window, DataGridColumn column)
        {
            var header = HeaderOf(window, column);
            return header.TranslatePoint(new Point(header.Bounds.Width - 2, header.Bounds.Height / 2), window)!.Value;
        }

        public static void DragEdge(Window window, DataGridColumn column, double by)
        {
            var edge = EdgeOf(window, column);
            window.MouseMove(edge);
            window.MouseDown(edge, MouseButton.Left);
            window.MouseMove(edge + new Point(by / 2, 0));
            window.MouseMove(edge + new Point(by, 0));
            window.MouseUp(edge + new Point(by, 0), MouseButton.Left);
            Dispatcher.UIThread.RunJobs();
        }
    }
}
