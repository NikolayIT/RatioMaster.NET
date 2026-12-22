namespace RatioMaster.App.Views.Controls
{
    using System;
    using System.Linq;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Input;
    using Avalonia.Threading;
    using Avalonia.VisualTree;
    using RatioMaster.App.ViewModels;
    using RatioMaster.Core.Logging;

    public partial class LogView : UserControl
    {
        private LogViewModel? viewModel;

        public LogView()
        {
            this.InitializeComponent();
            this.DataContextChanged += (_, _) => this.Follow(this.IsAttachedToVisualTree() ? this.DataContext as LogViewModel : null);
        }

        // The view leaves the window while another tab is shown, and comes back with the same log.
        protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
        {
            base.OnAttachedToVisualTree(e);
            this.Follow(this.DataContext as LogViewModel);
        }

        protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
        {
            this.Follow(null);
            base.OnDetachedFromVisualTree(e);
        }

        private void Follow(LogViewModel? log)
        {
            if (this.viewModel is not null)
            {
                this.viewModel.ScrollToEndRequested -= this.OnScrollToEndRequested;
            }

            this.viewModel = log;
            if (log is not null)
            {
                log.ScrollToEndRequested += this.OnScrollToEndRequested;
                if (log.AutoScroll)
                {
                    this.ScrollToEnd();
                }
            }
        }

        /// <summary>Copies the selected lines; the Copy button takes the whole log.</summary>
        private async void OnLinesKeyDown(object? sender, KeyEventArgs e)
        {
            if (this.viewModel is { } log && Application.Current?.PlatformSettings?.HotkeyConfiguration.Copy.Any(copy => copy.Matches(e)) == true)
            {
                e.Handled = true;
                await log.CopyAsync(this.Lines.Selection.SelectedItems.OfType<LogEntry>());
            }
        }

        private void OnScrollToEndRequested(object? sender, EventArgs e) => this.ScrollToEnd();

        /// <summary>
        /// Scrolls once the new lines are laid out; before that the list does not know where they are. By its place, as the
        /// list would take the first line that says the same as the last one.
        /// </summary>
        private void ScrollToEnd() => Dispatcher.UIThread.Post(
            () =>
            {
                if (this.viewModel is not null && this.Lines.ItemCount > 0)
                {
                    this.Lines.ScrollIntoView(this.Lines.ItemCount - 1);
                }
            },
            DispatcherPriority.Loaded);
    }
}
