namespace RatioMaster.Core.Tracker
{
    using System.Globalization;

    using RatioMaster.Core.Resources;

    /// <summary>
    /// Checks a tracker URL before anything is sent to it. The engine only speaks HTTP, so a torrent whose
    /// tracker is udp:// (or has no tracker at all) must fail with a clear reason instead of retrying forever.
    /// </summary>
    public static class TrackerUrl
    {
        /// <summary>Returns null when <paramref name="url"/> can be announced to, otherwise the reason it cannot.</summary>
        public static string? Validate(string? url)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                return Strings.TrackerUrlMissing;
            }

            var trimmed = url.Trim();
            if (!Uri.TryCreate(trimmed, UriKind.Absolute, out var uri))
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.TrackerUrlInvalid, trimmed);
            }

            if (!IsHttp(uri))
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.TrackerUrlUnsupportedScheme, uri.Scheme);
            }

            if (uri.Host.Length == 0)
            {
                return string.Format(CultureInfo.CurrentCulture, Strings.TrackerUrlInvalid, trimmed);
            }

            return null;
        }

        public static bool IsValid(string? url) => Validate(url) is null;

        /// <summary>
        /// Gets the address as a request begins with it: without blanks around it, and without a fragment ("#...") at its end,
        /// which would take in all that is added to it and is never sent. Two addresses with the same are one tracker.
        /// </summary>
        public static string ForRequest(string url)
        {
            ArgumentNullException.ThrowIfNull(url);
            var fragment = url.IndexOf('#', StringComparison.Ordinal);
            return (fragment < 0 ? url : url[..fragment]).Trim();
        }

        internal static bool IsHttp(Uri uri) =>
            string.Equals(uri.Scheme, Uri.UriSchemeHttp, StringComparison.OrdinalIgnoreCase)
            || string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase);
    }
}
