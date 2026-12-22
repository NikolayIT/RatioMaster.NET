namespace RatioMaster.Core.Tests.Fakes
{
    using System.Text;

    using RatioMaster.Core.Bencode;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Tracker;

    /// <summary>A scripted <see cref="ITrackerClient"/> that records calls and answers from configurable fields.</summary>
    internal sealed class FakeTrackerClient : ITrackerClient
    {
        private readonly List<(TrackerEvent Event, AnnounceValues Values)> announces = [];
        private readonly List<ProxySettings> proxies = [];

        /// <summary>Gets the announces so far. Several sessions announce at the same time, so this is a copy.</summary>
        public IReadOnlyList<(TrackerEvent Event, AnnounceValues Values)> Announces
        {
            get
            {
                lock (this.announces)
                {
                    return [.. this.announces];
                }
            }
        }

        /// <summary>Gets the proxy each of the announces went through.</summary>
        public IReadOnlyList<ProxySettings> Proxies
        {
            get
            {
                lock (this.announces)
                {
                    return [.. this.proxies];
                }
            }
        }

        public int ScrapeCount { get; private set; }

        public int? Interval { get; set; } = 1800;

        public int? Complete { get; set; } = 10;

        public int? Incomplete { get; set; } = 5;

        public int PeerCount { get; set; } = 1;

        public string? FailureReason { get; set; }

        public string? WarningMessage { get; set; }

        /// <summary>Gets or sets when set, throws this on every announce (simulates no connection).</summary>
        public Exception? AnnounceError { get; set; }

        /// <summary>Gets or sets the optional per-event override of the response.</summary>
        public Func<TrackerEvent, AnnounceResponse>? AnnounceOverride { get; set; }

        /// <summary>Gets or sets what happens between the announce and its answer (a slow tracker).</summary>
        public Func<TrackerEvent, CancellationToken, Task>? BeforeAnswer { get; set; }

        /// <summary>Gets or sets what happens between the scrape and its answer.</summary>
        public Func<CancellationToken, Task>? BeforeScrapeAnswer { get; set; }

        public bool ScrapeSupported { get; set; } = true;

        public int? ScrapeComplete { get; set; }

        public int? ScrapeIncomplete { get; set; }

        public async Task<TrackerAnnounceOutcome> AnnounceAsync(
            ClientProfile profile,
            string trackerUrl,
            AnnounceValues values,
            TrackerEvent trackerEvent,
            ProxySettings proxy,
            bool ignoreCertificateErrors,
            CancellationToken cancellationToken)
        {
            lock (this.announces)
            {
                this.announces.Add((trackerEvent, values));
                this.proxies.Add(proxy);
            }

            if (this.BeforeAnswer is not null)
            {
                await this.BeforeAnswer(trackerEvent, cancellationToken);
            }

            if (this.AnnounceError is not null)
            {
                throw this.AnnounceError;
            }

            var response = this.AnnounceOverride?.Invoke(trackerEvent) ?? this.BuildAnnounce();
            var exchange = new TrackerExchange
            {
                Timestamp = DateTimeOffset.UnixEpoch,
                Kind = trackerEvent.ToString().ToLowerInvariant(),
                RequestUrl = trackerUrl,
                Interval = response.Interval,
                Complete = response.Complete,
                Incomplete = response.Incomplete,
                PeerCount = response.Peers.Count,
                Error = response.FailureReason,
            };
            return new TrackerAnnounceOutcome(response, exchange);
        }

        public async Task<TrackerScrapeOutcome> ScrapeAsync(
            ClientProfile profile,
            string trackerUrl,
            string infoHashEncoded,
            byte[] infoHash,
            ProxySettings proxy,
            bool ignoreCertificateErrors,
            CancellationToken cancellationToken)
        {
            this.ScrapeCount++;
            if (this.BeforeScrapeAnswer is not null)
            {
                await this.BeforeScrapeAnswer(cancellationToken);
            }

            var exchange = new TrackerExchange { Timestamp = DateTimeOffset.UnixEpoch, Kind = "scrape", RequestUrl = trackerUrl };
            if (!this.ScrapeSupported)
            {
                return new TrackerScrapeOutcome(null, exchange);
            }

            var stats = new BencodeDictionary();
            if (this.ScrapeComplete is { } c)
            {
                stats.Set("complete", c);
            }

            if (this.ScrapeIncomplete is { } i)
            {
                stats.Set("incomplete", i);
            }

            var files = new BencodeDictionary().Set(Encoding.Latin1.GetString(infoHash), stats);
            var dict = new BencodeDictionary().Set("files", files);
            return new TrackerScrapeOutcome(ScrapeResponse.Parse(dict, infoHash), exchange);
        }

        private AnnounceResponse BuildAnnounce()
        {
            var dict = new BencodeDictionary();
            if (this.FailureReason is not null)
            {
                dict.Set("failure reason", this.FailureReason);
                return AnnounceResponse.Parse(dict);
            }

            if (this.WarningMessage is not null)
            {
                dict.Set("warning message", this.WarningMessage);
            }

            if (this.Interval is { } interval)
            {
                dict.Set("interval", interval);
            }

            if (this.Complete is { } complete)
            {
                dict.Set("complete", complete);
            }

            if (this.Incomplete is { } incomplete)
            {
                dict.Set("incomplete", incomplete);
            }

            if (this.PeerCount > 0)
            {
                dict.Set("peers", new BencodeString(new byte[this.PeerCount * 6]));
            }

            return AnnounceResponse.Parse(dict);
        }
    }
}
