namespace RatioMaster.App.Tests.Fakes
{
    using RatioMaster.App.Services.Abstractions;

    internal sealed class FakeUrlLauncher : IUrlLauncher
    {
        public List<string> Opened { get; } = [];

        public Task OpenUrlAsync(string url)
        {
            this.Opened.Add(url);
            return Task.CompletedTask;
        }

        public Task RevealFileAsync(string path)
        {
            this.Opened.Add(path);
            return Task.CompletedTask;
        }
    }
}
