namespace RatioMaster.App.Pictures
{
    using System.Globalization;
    using System.Text;

    using Avalonia;
    using Avalonia.Headless;
    using Avalonia.Styling;
    using RatioMaster.App.Services;
    using RatioMaster.Core.Settings;

    /// <summary>
    /// Draws every view of the program in every language, to look at them and to find texts that are cut off: a translation is
    /// often longer than the English text, and numbers are longer in some regions.
    /// </summary>
    internal static class Program
    {
        /// <summary>Used by the session, which looks for a method of this name.</summary>
        public static AppBuilder BuildAvaloniaApp() => AppBuilder.Configure<App>()
            .UseSkia()
            .WithInterFont()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false });

        private static int Main(string[] args)
        {
            Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            Options options;
            try
            {
                options = Options.Parse(args);
            }
            catch (FormatException error)
            {
                Console.Error.WriteLine(error.Message);
                Console.Error.WriteLine();
                Console.Error.WriteLine(Options.Usage);
                return 2;
            }

            if (options.Folder is not null)
            {
                Directory.CreateDirectory(options.Folder);
            }

            var cut = new CutReport();
            var taken = 0;
            using (var session = HeadlessUnitTestSession.StartNew(typeof(Program), AvaloniaTestIsolationLevel.PerAssembly))
            {
                foreach (var language in options.Languages)
                {
                    foreach (var theme in options.Themes)
                    {
                        // Not awaited: that would go on in the thread of the session, which could not end it then.
                        taken += session.Dispatch(() => TakeAsync(options, language, theme, cut), CancellationToken.None).GetAwaiter().GetResult();
                    }
                }
            }

            cut.Write(Console.Out);
            Console.WriteLine(options.Folder is null ? $"{taken} views checked" : $"{taken} pictures in {Path.GetFullPath(options.Folder)}");
            return cut.IsEmpty ? 0 : 1;
        }

        private static async Task<int> TakeAsync(Options options, UiLanguage language, string theme, CutReport cut)
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(options.Region ?? language.Code);
            CultureInfo.DefaultThreadCurrentCulture = CultureInfo.CurrentCulture;
            Localization.Apply(language.Code);
            Application.Current!.RequestedThemeVariant = theme == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;

            var camera = new Camera(options, language.Code, theme, cut);
            await using var stage = new Stage(options.Torrents);
            await MainWindowViews.TakeAsync(stage, camera);
            await DialogViews.TakeAsync(stage, camera);
            await WebsiteViews.TakeAsync(stage, camera, TimeSpan.FromSeconds(options.Seconds));
            return camera.Taken;
        }
    }
}
