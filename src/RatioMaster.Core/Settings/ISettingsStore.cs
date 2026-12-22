namespace RatioMaster.Core.Settings
{
    using RatioMaster.Core.Sessions;

    /// <summary>
    /// Reads and writes the settings and the torrents of the last run, which are JSON files next to each other in the
    /// configuration folder.
    /// </summary>
    public interface ISettingsStore
    {
        string FilePath { get; }

        /// <summary>Gets what kept the last <see cref="Load"/> from reading the file; null when nothing did.</summary>
        FileProblem? LoadError { get; }

        AppSettings Load();

        void Save(AppSettings settings);

        /// <summary>Loads the torrents of the last run; returns null when there are none, or they cannot be read.</summary>
        SessionDocument? LoadLastSession(out FileProblem? problem);

        void SaveLastSession(SessionDocument session);
    }
}
