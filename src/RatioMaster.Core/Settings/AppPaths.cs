namespace RatioMaster.Core.Settings
{
    /// <summary>Where the application keeps its configuration on each operating system.</summary>
    public static class AppPaths
    {
        public const string FolderName = "RatioMaster.NET";

        /// <summary>
        /// The environment variable that puts the configuration into another folder: next to the program on a USB stick, or
        /// one folder for each of several copies that run at the same time.
        /// </summary>
        public const string ConfigDirectoryVariable = "RATIOMASTER_CONFIG_DIR";

        /// <summary>The name of the autosaved session, which is kept next to the settings.</summary>
        public const string LastSessionFileName = "last-session.json";

        /// <summary>
        /// Gets %APPDATA%\RatioMaster.NET on Windows, ~/Library/Application Support/RatioMaster.NET on macOS,
        /// $XDG_CONFIG_HOME (or ~/.config)/RatioMaster.NET elsewhere, unless <see cref="ConfigDirectoryVariable"/> names
        /// another folder.
        /// </summary>
        public static string ConfigDirectory { get; } = ResolveConfigDirectory(Environment.GetEnvironmentVariable(ConfigDirectoryVariable));

        public static string SettingsFile => Path.Combine(ConfigDirectory, "settings.json");

        /// <summary>Gets the optional user-supplied client profiles that extend or override the built-in ones.</summary>
        public static string UserClientsFile => Path.Combine(ConfigDirectory, "clients.json");

        public static void EnsureConfigDirectory() => Directory.CreateDirectory(ConfigDirectory);

        internal static string ResolveConfigDirectory(string? chosen)
        {
            if (!string.IsNullOrWhiteSpace(chosen))
            {
                return Path.GetFullPath(chosen.Trim());
            }

            if (OperatingSystem.IsMacOS())
            {
                var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
                return Path.Combine(home, "Library", "Application Support", FolderName);
            }

            var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (string.IsNullOrEmpty(appData))
            {
                appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
            }

            return Path.Combine(appData, FolderName);
        }
    }
}
