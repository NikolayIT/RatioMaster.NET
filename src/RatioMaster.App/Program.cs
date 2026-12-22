namespace RatioMaster.App
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Linq;

    using Avalonia;
    using RatioMaster.App.Services;
    using RatioMaster.Core.Settings;

    internal static class Program
    {
        // The Avalonia entry point. Must not use any Avalonia type before AppMain is called.
        [STAThread]
        public static void Main(string[] args)
        {
            AppDomain.CurrentDomain.UnhandledException += (_, e) => ErrorLog.Write(e.ExceptionObject);

            var files = FilesIn(args);
            using var instance = SingleInstance.Start(AppPaths.ConfigDirectory, files, TimeSpan.FromSeconds(15));
            if (instance is null)
            {
                return;
            }

            // The views read their texts as they load, so the language has to be settled first.
            Localization.Apply(new SettingsStore().Load().Language);
            Configure(() => new App { Instance = instance, Files = files }).StartWithClassicDesktopLifetime(args);
        }

        /// <summary>Used by the designer, which looks for a method of this name.</summary>
        public static AppBuilder BuildAvaloniaApp() => Configure(() => new App());

        /// <summary>
        /// Gets the files to open from the command line ("Open with" in a file manager), with their full paths: the copy of
        /// the program that opens them may have been started in another folder.
        /// </summary>
        internal static IReadOnlyList<string> FilesIn(IEnumerable<string> args) =>
        [
            .. args.Where(arg => arg.Length > 0 && arg[0] != '-').Select(arg => Uri.TryCreate(arg, UriKind.Absolute, out var uri) && uri.IsFile
                ? uri.LocalPath
                : Path.GetFullPath(arg)),
        ];

        private static AppBuilder Configure(Func<App> create) => AppBuilder.Configure(create)
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
    }
}
