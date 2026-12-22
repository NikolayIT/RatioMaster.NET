namespace RatioMaster.App.ViewModels
{
    using RatioMaster.App.Resources;

    /// <summary>
    /// Names for the boxes in the settings of a torrent whose own label does not say which one they are: used in messages
    /// and read out by screen readers.
    /// </summary>
    public static class BoxNames
    {
        public static string UploadRandom => $"{Strings.LabelUploadSpeed} {Strings.RandomExtra}";

        public static string UploadRandomMin => $"{UploadRandom} {Strings.RangeMin}";

        public static string UploadRandomMax => $"{UploadRandom} {Strings.RangeMax}";

        public static string DownloadRandom => $"{Strings.LabelDownloadSpeed} {Strings.RandomExtra}";

        public static string DownloadRandomMin => $"{DownloadRandom} {Strings.RangeMin}";

        public static string DownloadRandomMax => $"{DownloadRandom} {Strings.RangeMax}";

        public static string NextUpdateUploadMin => $"{Strings.Upload} {Strings.RangeMin}";

        public static string NextUpdateUploadMax => $"{Strings.Upload} {Strings.RangeMax}";

        public static string NextUpdateDownloadMin => $"{Strings.Download} {Strings.RangeMin}";

        public static string NextUpdateDownloadMax => $"{Strings.Download} {Strings.RangeMax}";

        public static string ProxyHost => $"{Strings.Proxy} – {Strings.LabelHost}";

        public static string ProxyPort => $"{Strings.Proxy} – {Strings.Port}";
    }
}
