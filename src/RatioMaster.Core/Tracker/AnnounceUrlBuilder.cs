namespace RatioMaster.Core.Tracker
{
    using System.Globalization;

    using RatioMaster.Core.Clients;

    /// <summary>Builds a tracker announce URL from a client query template, reproducing RM.getUrlString.</summary>
    public static class AnnounceUrlBuilder
    {
        private const string NumWantParameter = "numwant=";

        /// <summary>
        /// Gets the number of peers a client asks for when it wants <paramref name="wanted"/>: 0 means "as many as usual",
        /// which is 200, and some always ask for the same. Empty for the clients that do not say a number.
        /// </summary>
        public static string NumWantOf(ClientProfile profile, string wanted)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(wanted);
            var at = profile.Query.IndexOf(NumWantParameter, StringComparison.Ordinal);
            if (at < 0)
            {
                return string.Empty;
            }

            var value = profile.Query[(at + NumWantParameter.Length)..].Split('&')[0];
            return value != "{numwant}" ? value : wanted == "0" ? "200" : wanted;
        }

        public static string Build(string trackerUrl, ClientProfile profile, AnnounceValues values, TrackerEvent trackerEvent)
        {
            ArgumentNullException.ThrowIfNull(trackerUrl);
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(values);

            var url = TrackerUrl.ForRequest(trackerUrl);
            url += url.Contains('?', StringComparison.Ordinal) ? "&" : "?";

            var query = profile.Query;
            if (trackerEvent == TrackerEvent.Started && !profile.LocalIpOnStart)
            {
                query = query.Replace("&natmapped=1&localip={localip}", string.Empty, StringComparison.Ordinal);
            }

            if (trackerEvent != TrackerEvent.Stopped)
            {
                query = query.Replace("&trackerid=48", string.Empty, StringComparison.Ordinal);
            }

            url += query;

            // A client that is leaving has no use for peers, so nearly every real one asks for none on the last
            // announce (BitComet does not).
            var numWant = trackerEvent == TrackerEvent.Stopped && !profile.KeepNumWantOnStop
                ? "0"
                : NumWantOf(profile, values.NumWant);

            return url
                .Replace("{infohash}", values.InfoHashEncoded, StringComparison.Ordinal)
                .Replace("{peerid}", values.PeerId, StringComparison.Ordinal)
                .Replace("{port}", values.Port, StringComparison.Ordinal)
                .Replace("{uploaded}", values.Uploaded.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{downloaded}", values.Downloaded.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{left}", values.Left.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal)
                .Replace("{event}", trackerEvent.ToQueryValue(), StringComparison.Ordinal)
                .Replace("{numwant}", numWant, StringComparison.Ordinal)
                .Replace("{key}", values.Key, StringComparison.Ordinal)
                .Replace("{localip}", values.LocalIp, StringComparison.Ordinal);
        }
    }
}
