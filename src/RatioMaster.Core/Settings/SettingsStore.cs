namespace RatioMaster.Core.Settings
{
    using System.Text.Json;

    public sealed class SettingsStore : ISettingsStore
    {
        public SettingsStore(string? filePath = null)
        {
            this.FilePath = filePath ?? AppPaths.SettingsFile;
        }

        public string FilePath { get; }

        public string? LoadError { get; private set; }

        /// <summary>
        /// Loads the settings, returning defaults when the file is missing or unreadable. An unreadable one is copied first
        /// (see <see cref="ConfigFile.SetAside"/>), as the next change of a setting writes over it.
        /// </summary>
        public AppSettings Load()
        {
            this.LoadError = null;
            try
            {
                return File.Exists(this.FilePath) ? CoreJson.ReadSettings(ConfigFile.Read(this.FilePath)) : new AppSettings();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                ConfigFile.SetAside(this.FilePath);
                this.LoadError = ex.Message;
                return new AppSettings();
            }
        }

        public void Save(AppSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            ConfigFile.Write(this.FilePath, JsonSerializer.Serialize(settings, CoreJsonContext.Default.AppSettings));
        }
    }
}
