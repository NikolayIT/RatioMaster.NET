namespace RatioMaster.App.Pictures
{
    using System.Diagnostics;
    using System.Globalization;

    using Avalonia.Controls;
    using Avalonia.Headless;
    using Avalonia.Media.Imaging;
    using Avalonia.Threading;
    using Avalonia.VisualTree;

    /// <summary>Takes the pictures of one language and theme, and looks at each view for what is cut off.</summary>
    internal sealed class Camera(Options options, string language, string theme, CutReport cut)
    {
        /// <summary>Longer than any of the theme's animations.</summary>
        private static readonly TimeSpan AnimationTime = TimeSpan.FromMilliseconds(700);

        /// <summary>Gets how many views it was used on.</summary>
        public int Taken { get; private set; }

        /// <summary>Goes on drawing until what fades in is there.</summary>
        public static async Task WaitForAnimationsAsync()
        {
            for (var time = Stopwatch.StartNew(); time.Elapsed < AnimationTime;)
            {
                await DrawAsync();
            }
        }

        public bool Wants(string view) => options.Wants(view);

        /// <summary>Gives the main window the size that was asked for.</summary>
        public void Resize(Window window)
        {
            window.Width = options.Width ?? window.Width;
            window.Height = options.Height ?? window.Height;
        }

        /// <summary>Takes a picture of a window that is open, if the view is wanted.</summary>
        public async Task TakeAsync(Window window, string view)
        {
            if (!this.Wants(view))
            {
                return;
            }

            await this.LookAsync(window, view);
            if (options.WriteColumns && window.GetVisualDescendants().OfType<DataGrid>().FirstOrDefault() is { } grid)
            {
                WriteColumns(grid, $"{view} {language}");
            }

            if (options.Folder is not null)
            {
                using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException($"{view} was not drawn.");
                frame.Save(Path.Combine(options.Folder, $"{view}_{language}_{theme}.png"), PngBitmapEncoderOptions.Default);
            }

            this.Taken++;
        }

        /// <summary>Only looks for what is cut off.</summary>
        public async Task LookAsync(Window window, string view)
        {
            if (options.Scale is { } scale)
            {
                window.SetRenderScaling(scale);
            }

            // What is laid out can ask for another round, like the columns of the list.
            for (var i = 0; i < 4; i++)
            {
                await DrawAsync();
            }

            foreach (var text in CutTexts.Find(window))
            {
                cut.Add(language, view, text);
            }
        }

        /// <summary>
        /// Leaves everything laid out. The list gets new numbers every second, and whoever waits again before looking at them can
        /// see one in the room of the number before it.
        /// </summary>
        private static async Task DrawAsync()
        {
            await Task.Delay(1);
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
            Dispatcher.UIThread.RunJobs();
        }

        private static void WriteColumns(DataGrid grid, string title)
        {
            var columns = grid.Columns.Where(column => column.IsVisible).ToList();
            var widths = columns.Select(column => string.Create(CultureInfo.InvariantCulture, $"{column.Tag} {column.ActualWidth:0.##}"));
            var sum = columns.Sum(column => column.ActualWidth);
            Console.WriteLine(string.Create(CultureInfo.InvariantCulture, $"{title}: {sum:0.##} of {grid.Bounds.Width:0.##}: {string.Join(" | ", widths)}"));
        }
    }
}
