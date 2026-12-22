namespace RatioMaster.App.Converters
{
    using System;
    using System.Globalization;

    using Avalonia.Controls;
    using Avalonia.Data.Converters;
    using Avalonia.Styling;
    using RatioMaster.Core.Logging;
    using RatioMaster.Core.Sessions;

    /// <summary>Converters used by the views. Exposed as static instances for compiled bindings.</summary>
    public static class Converters
    {
        public static FuncValueConverter<long, string> Bytes { get; } = new(Formatting.Bytes);

        public static FuncValueConverter<long, string> Speed { get; } = new(Formatting.Speed);

        public static FuncValueConverter<TimeSpan?, string> Duration { get; } = new(Formatting.Duration);

        public static FuncValueConverter<double?, string> Ratio { get; } = new(Formatting.Ratio);

        public static FuncValueConverter<double, string> Percent { get; } = new(Formatting.Percent);

        public static FuncValueConverter<int?, string> Count { get; } = new(Formatting.Count);

        public static FuncValueConverter<string?, string> Host { get; } = new(Formatting.Host);

        /// <summary>Gets the converter that shows an enum value by its translated name.</summary>
        public static FuncValueConverter<object?, string> DisplayName { get; } = new(DisplayNames.Of);

        /// <summary>Gets the converter that shows an em dash instead of an empty value.</summary>
        public static FuncValueConverter<string?, string> OrDash { get; } =
            new(value => string.IsNullOrWhiteSpace(value) ? Formatting.Unknown : value);

        /// <summary>
        /// Gets the brush for a session state in a theme. The theme is bound as well, so that the colours follow when it is
        /// switched while the row is on the screen.
        /// </summary>
        public static ThemedBrushConverter<TorrentSessionState> StatusBrush { get; } =
            new(state => state switch
            {
                TorrentSessionState.Downloading => "StatusDownloadingBrush",
                TorrentSessionState.Seeding => "StatusSeedingBrush",
                TorrentSessionState.Starting or TorrentSessionState.Updating => "StatusUpdatingBrush",
                TorrentSessionState.Stopping => "StatusStoppingBrush",
                TorrentSessionState.Stopped => "StatusStoppedBrush",
                TorrentSessionState.Error => "StatusErrorBrush",
                _ => "StatusIdleBrush",
            });

        /// <summary>Gets the icon geometry for a session state.</summary>
        public static FuncValueConverter<TorrentSessionState, object?> StatusIcon { get; } =
            new(state => Resource(state switch
            {
                TorrentSessionState.Downloading => "IconDownloading",
                TorrentSessionState.Seeding => "IconSeeding",
                TorrentSessionState.Starting or TorrentSessionState.Updating => "IconUpdate",
                TorrentSessionState.Error => "IconError",
                _ => "IconCircle",
            }));

        /// <summary>Gets the brush for a log level in a theme.</summary>
        public static ThemedBrushConverter<LogLevel> LogBrush { get; } =
            new(level => level switch
            {
                LogLevel.Warning => "LogWarningBrush",
                LogLevel.Error => "LogErrorBrush",
                _ => "LogInfoBrush",
            });

        internal static object? Resource(string key, ThemeVariant? theme = null) =>
            Avalonia.Application.Current is { } app && app.TryFindResource(key, theme ?? app.ActualThemeVariant, out var value)
                ? value
                : null;
    }
}
