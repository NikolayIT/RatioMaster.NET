namespace RatioMaster.Core.Settings
{
    using System.Text.Json;

    using RatioMaster.Core.Sessions;

    public sealed class SettingsStore : ISettingsStore
    {
        private readonly KeptFile settingsFile;
        private readonly KeptFile lastSessionFile;

        public SettingsStore(string? filePath = null)
        {
            this.FilePath = filePath ?? AppPaths.SettingsFile;
            this.settingsFile = new KeptFile(this.FilePath);
            this.lastSessionFile = new KeptFile(Path.Combine(Path.GetDirectoryName(this.FilePath) ?? string.Empty, AppPaths.LastSessionFileName));
        }

        public string FilePath { get; }

        public FileProblem? LoadError { get; private set; }

        /// <summary>
        /// Gets what is called before anything is written. It throws when the folder is another program's, which would lose its
        /// settings and torrents.
        /// </summary>
        public Action? BeforeWriting { get; init; }

        /// <summary>Loads the settings, returning defaults when the file is missing or cannot be read.</summary>
        public AppSettings Load()
        {
            var settings = this.settingsFile.Read(CoreJson.ReadSettings, out var problem);
            this.LoadError = problem;
            return settings ?? new AppSettings();
        }

        public void Save(AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            this.BeforeWriting?.Invoke();
            this.settingsFile.Write(JsonSerializer.Serialize(settings, CoreJsonContext.Default.AppSettings));
        }

        public SessionDocument? LoadLastSession(out FileProblem? problem) => this.lastSessionFile.Read(SessionFile.Parse, out problem);

        public void SaveLastSession(SessionDocument session)
        {
            ArgumentNullException.ThrowIfNull(session);
            this.BeforeWriting?.Invoke();
            this.lastSessionFile.Write(SessionFile.Serialize(session));
        }
    }
}
