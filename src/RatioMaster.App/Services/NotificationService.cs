namespace RatioMaster.App.Services
{
    using System;
    using System.Collections.Generic;

    using Avalonia;
    using Avalonia.Controls;
    using Avalonia.Controls.Notifications;
    using Avalonia.Threading;
    using RatioMaster.App.Services.Abstractions;

    /// <summary>
    /// Shows toasts inside the main window. They go away after some seconds, so one for a window that is in the tray, or not
    /// open yet, waits until the window is on the screen.
    /// </summary>
    public sealed class NotificationService : INotificationService
    {
        private const int MaxShown = 4;

        private readonly Queue<Toast> waiting = new();
        private WindowNotificationManager? manager;
        private Window? window;

        private bool IsWindowOnScreen => this.window is { IsVisible: true } shown && shown.WindowState != WindowState.Minimized;

        public void Attach(Window window)
        {
            this.window = window;
            this.manager = new WindowNotificationManager(window) { Position = NotificationPosition.BottomRight, MaxItems = MaxShown };
            window.PropertyChanged += (_, e) =>
            {
                if (e.Property == Visual.IsVisibleProperty || e.Property == Window.WindowStateProperty)
                {
                    Dispatcher.UIThread.Post(this.ShowWaiting, DispatcherPriority.Loaded);
                }
            };
        }

        public void ShowInformation(string title, string message) => this.Show(title, message, NotificationType.Information);

        public void ShowWarning(string title, string message) => this.Show(title, message, NotificationType.Warning);

        private void Show(string title, string message, NotificationType type) => Dispatcher.UIThread.Post(
            () =>
            {
                var toast = new Toast(title, message, type);
                if (!this.waiting.Contains(toast))
                {
                    this.waiting.Enqueue(toast);
                }

                while (this.waiting.Count > MaxShown)
                {
                    this.waiting.Dequeue();
                }

                this.ShowWaiting();
            },
            DispatcherPriority.Loaded);

        private void ShowWaiting()
        {
            while (this.IsWindowOnScreen && this.waiting.TryDequeue(out var toast))
            {
                // One with the same text that is still there makes room for it.
                this.manager?.Close(toast);
                this.manager?.Show(toast, toast.Type, toast.Expiration);
            }
        }
    }
}
