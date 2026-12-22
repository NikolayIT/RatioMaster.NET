namespace RatioMaster.Core.Settings
{
    using System.Text.Json;

    /// <summary>Reads and writes <see cref="AppSettings"/> as JSON, replacing the old registry storage.</summary>
    public interface ISettingsStore
    {
        string FilePath { get; }

        /// <summary>Gets what kept the last <see cref="Load"/> from reading the file; null when nothing did.</summary>
        string? LoadError { get; }

        AppSettings Load();

        void Save(AppSettings settings);
    }
}
