namespace RatioMaster.App.Services
{
    using System;
    using System.Threading.Tasks;

    using RatioMaster.App.Services.Abstractions;

    /// <summary>Opens links with the desktop's default handler.</summary>
    public sealed class UrlLauncher(IMainWindowProvider windows) : IUrlLauncher
    {
        public async Task OpenUrlAsync(string url)
        {
            var launcher = windows.Window?.Launcher;
            if (launcher is not null && Uri.TryCreate(url, UriKind.Absolute, out var uri))
            {
                await launcher.LaunchUriAsync(uri);
            }
        }
    }
}
