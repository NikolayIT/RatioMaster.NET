namespace RatioMaster.App.Pictures
{
    using RatioMaster.Core.Tracker;

    /// <summary>What the Tracker tab lists: requests of two days, one of them refused, with long values in every column.</summary>
    internal static class SampleExchanges
    {
        private const string Request = Stage.Announce
            + "?info_hash=%F4%EC%7C%2A%08%A5%0B%B5%1E%9C%98%B4%B5%13%8D%2A%AE%0D%3C%5E&peer_id=-qB5240-6BQtBtLv~com&port=62295"
            + "&uploaded=2147483648&downloaded=1073741824&left=402653184&corrupt=0&key=0FCD1884&event=started&numwant=200&compact=1&no_peer_id=1";

        private const string Headers = """
            HTTP/1.1 200 OK
            Server: nginx
            Date: Sun, 28 Dec 2025 20:58:58 GMT
            Content-Type: text/plain; charset=utf-8
            Content-Length: 1239
            Connection: close
            """;

        /// <summary>Gets the oldest first. The days are not today, so that their dates are written as well.</summary>
        public static IReadOnlyList<TrackerExchange> All { get; } =
        [
            Create(28, "started", 1843.2) with { Interval = 86400, Complete = 125488, Incomplete = 88888, PeerCount = 200 },
            Create(28, "scrape", 88.8) with { Complete = 125488, Incomplete = 88888 },
            Create(29, "update", 12888.8) with { Error = Stage.Refusal + ", " + Stage.Refusal },
            Create(29, "update", 288.8) with { Interval = 1800, Complete = 1482, Incomplete = 37, PeerCount = 200 },
        ];

        private static TrackerExchange Create(int day, string kind, double milliseconds) => new()
        {
            Timestamp = new DateTimeOffset(2025, 12, day, 22, 58, 58, TimeSpan.Zero),
            Kind = kind,
            RequestUrl = Request,
            ResponseHeaders = Headers,
            DurationMs = milliseconds,
        };
    }
}
