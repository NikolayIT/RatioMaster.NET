namespace RatioMaster.Core.Tracker
{
    using System.Buffers.Binary;
    using System.Net;
    using System.Text;

    using RatioMaster.Core.Bencode;

    /// <summary>The interpreted content of a tracker announce response.</summary>
    public sealed class AnnounceResponse
    {
        /// <summary>The most values that are logged one by one; trackers send about ten.</summary>
        private const int MaxExtraValues = 50;

        private AnnounceResponse(BencodeDictionary dictionary)
        {
            this.FailureReason = FailureReasonOf(dictionary);
            this.WarningMessage = dictionary.GetDisplayText("warning message");
            this.Interval = dictionary.GetCount("interval");
            this.MinInterval = dictionary.GetCount("min interval") ?? dictionary.GetCount("min_interval");
            this.Complete = dictionary.GetCount("complete");
            this.Incomplete = dictionary.GetCount("incomplete");
            this.Downloaded = dictionary.GetCount("downloaded");
            this.TrackerId = dictionary.GetLatin1Text("tracker id");
            this.Peers = ParsePeers(dictionary);
            this.ExtraValues =
            [
                .. dictionary
                    .Where(p => p.Key is not ("failure reason" or "warning message" or "peers" or "peers6"))
                    .Take(MaxExtraValues)
                    .Select(p => BencodeDictionary.DisplayText(new BencodeString(Encoding.Latin1.GetBytes(p.Key))) + ": " + BencodeDictionary.DisplayText(p.Value)),
            ];
        }

        /// <summary>Gets why the tracker refused the announce, or null when it did not.</summary>
        public string? FailureReason { get; }

        public string? WarningMessage { get; }

        public int? Interval { get; }

        public int? MinInterval { get; }

        /// <summary>Gets the seeders.</summary>
        public int? Complete { get; }

        /// <summary>Gets the leechers.</summary>
        public int? Incomplete { get; }

        public int? Downloaded { get; }

        public string? TrackerId { get; }

        public IReadOnlyList<TrackerPeer> Peers { get; }

        /// <summary>Gets what else is in the answer, as "key: value".</summary>
        public IReadOnlyList<string> ExtraValues { get; }

        public bool HasFailure => this.FailureReason is not null;

        public static AnnounceResponse Parse(BencodeDictionary dictionary)
        {
            ArgumentNullException.ThrowIfNull(dictionary);
            return new AnnounceResponse(dictionary);
        }

        /// <summary>Gets the reason of a refusal, or null when it is none. One without words is still one, as in the clients.</summary>
        internal static string? FailureReasonOf(BencodeDictionary dictionary) =>
            dictionary.GetDisplayText("failure reason") is not { } reason ? null
            : string.IsNullOrWhiteSpace(reason) ? "failure reason: \"\""
            : reason;

        private static List<TrackerPeer> ParsePeers(BencodeDictionary dictionary)
        {
            var peers = new List<TrackerPeer>();
            if (dictionary.TryGetValue("peers", out var value))
            {
                switch (value)
                {
                    case BencodeString compact:
                        AddCompactPeers(peers, compact.Span, ipv6: false);
                        break;
                    case BencodeList list:
                        AddDictionaryPeers(peers, list);
                        break;
                }
            }

            if (dictionary.GetString("peers6") is { } compact6)
            {
                AddCompactPeers(peers, compact6.Span, ipv6: true);
            }

            return peers;
        }

        private static void AddCompactPeers(List<TrackerPeer> peers, ReadOnlySpan<byte> data, bool ipv6)
        {
            var stride = ipv6 ? 18 : 6;
            var addressLength = ipv6 ? 16 : 4;
            for (var i = 0; i + stride <= data.Length; i += stride)
            {
                var ip = new IPAddress(data.Slice(i, addressLength)).ToString();
                var port = BinaryPrimitives.ReadUInt16BigEndian(data.Slice(i + addressLength, 2));
                peers.Add(new TrackerPeer(ip, port));
            }
        }

        private static void AddDictionaryPeers(List<TrackerPeer> peers, BencodeList list)
        {
            foreach (var item in list)
            {
                if (item is not BencodeDictionary peer)
                {
                    continue;
                }

                var ip = peer.GetLatin1Text("ip");
                var port = peer.GetInteger("port") ?? (int.TryParse(peer.GetLatin1Text("port"), out var p) ? p : (long?)null);
                if (ip is not null && port is >= 0 and <= IPEndPoint.MaxPort)
                {
                    peers.Add(new TrackerPeer(ip, (int)port.Value, peer.GetLatin1Text("peer id")));
                }
            }
        }
    }
}
