namespace RatioMaster.App.Views
{
    using System;
    using System.Linq;

    using Avalonia;
    using Avalonia.Controls;

    /// <summary>
    /// Keeps windows inside the screen they open on. A 14" laptop at 150% has room for 1280x680, less than the main window and
    /// the larger dialogs are designed for, and their buttons are at the bottom.
    /// </summary>
    internal static class ScreenFit
    {
        /// <summary>The title bar and the frame, which the size of a window does not count.</summary>
        private const double FrameHeight = 40;

        /// <summary>
        /// Gets the largest size a window can have on the screen that shows <paramref name="point"/> (the main screen when
        /// none does), or null when the system does not say.
        /// </summary>
        public static Size? LargestSize(TopLevel window, PixelPoint? point)
        {
            try
            {
                var screens = window.Screens;
                var screen = screens?.All.FirstOrDefault(s => point is { } p && s.Bounds.Contains(p)) ?? screens?.Primary ?? screens?.All.FirstOrDefault();
                if (screen is null || screen.Scaling <= 0)
                {
                    return null;
                }

                var area = screen.WorkingArea.Size.ToSize(screen.Scaling);
                return area.Width > 0 && area.Height > FrameHeight ? new Size(area.Width, area.Height - FrameHeight) : null;
            }
            catch (Exception)
            {
                return null;
            }
        }
    }
}
