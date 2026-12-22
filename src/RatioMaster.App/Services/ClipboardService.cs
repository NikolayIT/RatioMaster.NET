namespace RatioMaster.App.Services
{
    using System;
    using System.Threading.Tasks;

    using Avalonia.Input.Platform;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services.Abstractions;

    /// <summary>Writes text to the system clipboard through the main window's clipboard.</summary>
    public sealed class ClipboardService(IMainWindowProvider windows, INotificationService notifications) : IClipboardService
    {
        public async Task SetTextAsync(string text)
        {
            var clipboard = windows.Window?.Clipboard;
            if (clipboard is not null)
            {
                try
                {
                    await clipboard.SetTextAsync(text);
                }
                catch (Exception ex)
                {
                    // Another program can keep the clipboard to itself, a remote desktop or a clipboard manager for one.
                    notifications.ShowWarning(Strings.UnexpectedProblem, ex.Message);
                }
            }
        }
    }
}
