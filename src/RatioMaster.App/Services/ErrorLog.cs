namespace RatioMaster.App.Services
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Runtime.InteropServices;

    using RatioMaster.Core.Settings;
    using RatioMaster.Core.Updates;

    /// <summary>
    /// Keeps the unexpected errors in a file in the configuration folder, so that a bug report can say more than that the
    /// program closed.
    /// </summary>
    internal static class ErrorLog
    {
        public const string FileName = "errors.log";

        private const long MaxLength = 1024 * 1024;

        public static string FilePath => Path.Combine(AppPaths.ConfigDirectory, FileName);

        public static void Write(object? error) => Write(FilePath, error);

        internal static void Write(string path, object? error)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                if (File.Exists(path) && new FileInfo(path).Length > MaxLength)
                {
                    File.Delete(path);
                }

                var time = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz", CultureInfo.InvariantCulture);
                File.AppendAllText(
                    path,
                    $"{time} RatioMaster.NET {AppVersion.Public}, {RuntimeInformation.OSDescription} {RuntimeInformation.OSArchitecture}, .NET {Environment.Version}{Environment.NewLine}{error}{Environment.NewLine}{Environment.NewLine}");
            }
            catch (Exception)
            {
                // There is nowhere left to report this to.
            }
        }
    }
}
