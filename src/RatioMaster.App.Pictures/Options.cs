namespace RatioMaster.App.Pictures
{
    using System.Globalization;

    using RatioMaster.Core.Settings;

    /// <summary>What to draw and how, from the command line.</summary>
    internal sealed record Options
    {
        public const string Usage = """
            Draws every view of the program in every language into picture files, without opening a window, and names the
            texts and boxes that are cut off.

              dotnet run --project RatioMaster.App.Pictures -c Release -- <folder for the pictures> [options]
              dotnet run --project RatioMaster.App.Pictures -c Release -- --check [options]

              --languages <codes>   for example en,de,ar; without this all of them
              --themes <names>      light, dark or light,dark; without this light
              --views <names>       for example main-log,settings-*; without this all but the two for the website
              --width <pixels>      of the main window; without this what it has when the program starts for the first time
              --height <pixels>     the same
              --scale <factor>      the scaling of the screen, for example 1.5
              --region <culture>    for numbers and dates, for example en-US; without this that of the language
              --check               only look for what is cut off, and write no pictures
              --columns             also write how wide the columns of the list are
              --torrents <folder>   where the torrents are, which some views show; without this a temporary folder
              --seconds <number>    how long the torrents of the website's picture have been running; without this 5

            It ends with code 1 when something is cut off.
            """;

        /// <summary>Gets the folder for the pictures, or nothing when none are to be written.</summary>
        public string? Folder { get; init; }

        public IReadOnlyList<UiLanguage> Languages { get; init; } = UiLanguages.All;

        public IReadOnlyList<string> Themes { get; init; } = ["light"];

        /// <summary>Gets the names of the views; one that ends with * stands for all that begin like it.</summary>
        public IReadOnlyList<string> Views { get; init; } = ["main-*", "dialog-*"];

        public double? Width { get; init; }

        public double? Height { get; init; }

        public double? Scale { get; init; }

        public string? Region { get; init; }

        public bool WriteColumns { get; init; }

        public string? Torrents { get; init; }

        public double Seconds { get; init; } = 5;

        private bool OnlyCheck { get; init; }

        /// <summary>Reads the command line; what is wrong with it is the message of the <see cref="FormatException"/>.</summary>
        public static Options Parse(IReadOnlyList<string> args)
        {
            var options = new Options();
            for (var i = 0; i < args.Count; i++)
            {
                var name = args[i];
                string Value() => ++i < args.Count ? args[i] : throw new FormatException($"There is no value after {name}.");
                options = name switch
                {
                    "--languages" => options with { Languages = [.. Value().Split(',').Select(Language)] },
                    "--themes" => options with { Themes = [.. Value().Split(',').Select(Theme)] },
                    "--views" => options with { Views = [.. Value().Split(',').Select(View)] },
                    "--width" => options with { Width = Number(Value()) },
                    "--height" => options with { Height = Number(Value()) },
                    "--scale" => options with { Scale = Number(Value()) },
                    "--region" => options with { Region = Value() },
                    "--check" => options with { OnlyCheck = true },
                    "--columns" => options with { WriteColumns = true },
                    "--torrents" => options with { Torrents = Value() },
                    "--seconds" => options with { Seconds = Number(Value()) },
                    _ when i == 0 && !name.StartsWith('-') => options with { Folder = name },
                    _ => throw new FormatException($"{name} is not an option."),
                };
            }

            return options switch
            {
                { OnlyCheck: true } => options with { Folder = null },
                { Folder: null } => throw new FormatException("The folder for the pictures is missing."),
                _ => options,
            };
        }

        /// <summary>Tells whether a view is one of those to draw.</summary>
        public bool Wants(string view) => this.Views.Any(wanted => Fits(view, wanted));

        private static bool Fits(string view, string wanted) =>
            wanted.EndsWith('*') ? view.StartsWith(wanted[..^1], StringComparison.Ordinal) : view == wanted;

        private static UiLanguage Language(string code) =>
            UiLanguages.All.FirstOrDefault(language => language.Code.Equals(code, StringComparison.OrdinalIgnoreCase))
            ?? throw new FormatException($"The program has no language {code}. It has {string.Join(", ", UiLanguages.All.Select(language => language.Code))}.");

        private static string Theme(string name) =>
            name is "light" or "dark" ? name : throw new FormatException($"{name} is not a theme. There are light and dark.");

        private static string View(string name)
        {
            string[] all = [.. MainWindowViews.Names, .. DialogViews.Names, .. WebsiteViews.Names];
            return all.Any(view => Fits(view, name)) ? name : throw new FormatException($"There is no view {name}. There are {string.Join(", ", all)}.");
        }

        private static double Number(string text) =>
            double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) && number > 0
                ? number
                : throw new FormatException($"{text} is not a number above zero.");
    }
}
