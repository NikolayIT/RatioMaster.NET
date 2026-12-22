namespace RatioMaster.App.Services
{
    using System;

    using Avalonia.Controls.Notifications;

    /// <summary>A message in the corner of the main window. How it looks is in App.axaml.</summary>
    public sealed record Toast(string Title, string Message, NotificationType Type)
    {
        /// <summary>Gets how long it stays, which is long enough to read it.</summary>
        public TimeSpan Expiration => TimeSpan.FromSeconds(Math.Min(5 + (this.Message.Length / 15), 30));
    }
}
