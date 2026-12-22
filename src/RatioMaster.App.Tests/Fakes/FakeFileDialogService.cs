namespace RatioMaster.App.Tests.Fakes
{
    using RatioMaster.App.Services.Abstractions;

    /// <summary>File pickers that return what the test chose, and remember where they were opened.</summary>
    internal sealed class FakeFileDialogService : IFileDialogService
    {
        public IReadOnlyList<string> TorrentFiles { get; set; } = [];

        public string? Folder { get; set; }

        public string? SessionFile { get; set; }

        public string? SessionTarget { get; set; }

        public string? LogTarget { get; set; }

        public string? StartDirectory { get; private set; }

        public string? SuggestedName { get; private set; }

        public Task<IReadOnlyList<string>> PickTorrentFilesAsync(string? startDirectory = null)
        {
            this.StartDirectory = startDirectory;
            return Task.FromResult(this.TorrentFiles);
        }

        public Task<string?> PickFolderAsync(string? startDirectory = null)
        {
            this.StartDirectory = startDirectory;
            return Task.FromResult(this.Folder);
        }

        public Task<string?> PickSessionFileAsync(string? startDirectory = null)
        {
            this.StartDirectory = startDirectory;
            return Task.FromResult(this.SessionFile);
        }

        public Task<string?> SaveSessionFileAsync(string suggestedName, string? startDirectory = null)
        {
            this.SuggestedName = suggestedName;
            this.StartDirectory = startDirectory;
            return Task.FromResult(this.SessionTarget);
        }

        public Task<string?> SaveLogFileAsync(string suggestedName)
        {
            this.SuggestedName = suggestedName;
            return Task.FromResult(this.LogTarget);
        }
    }
}
