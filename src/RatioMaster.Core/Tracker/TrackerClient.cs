namespace RatioMaster.Core.Tracker
{
    using System.Diagnostics;
    using System.Globalization;
    using System.Text;

    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Bencode;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Resources;

    /// <summary>The production <see cref="ITrackerClient"/>: builds URLs and requests over <see cref="TrackerHttpClient"/>.</summary>
    public sealed class TrackerClient : ITrackerClient
    {
        /// <summary>The longest text of an answer, in bytes, that is shown as the reason it is not a tracker's.</summary>
        private const int MaxShownText = 200;

        /// <summary>The longest headers that are kept with an exchange: the Tracker tab has a hundred of them for each torrent.</summary>
        private const int MaxShownHeaders = 8 * 1024;

        private readonly TrackerHttpClient http;
        private readonly ISystemClock clock;

        public TrackerClient(TrackerHttpClient? http = null, ISystemClock? clock = null)
        {
            this.http = http ?? new TrackerHttpClient();
            this.clock = clock ?? SystemClock.Instance;
        }

        public async Task<TrackerAnnounceOutcome> AnnounceAsync(
            ClientProfile profile,
            string trackerUrl,
            AnnounceValues values,
            TrackerEvent trackerEvent,
            ProxySettings proxy,
            bool ignoreCertificateErrors,
            CancellationToken cancellationToken)
        {
            var url = AnnounceUrlBuilder.Build(trackerUrl, profile, values, trackerEvent);
            var kind = trackerEvent == TrackerEvent.None ? "announce" : trackerEvent.ToString().ToLowerInvariant();
            var started = Stopwatch.GetTimestamp();
            TrackerResponse? raw = null;
            try
            {
                raw = await this.WithCertificatePolicy(ignoreCertificateErrors).GetAsync(url, profile, proxy, cancellationToken).ConfigureAwait(false);

                // A tracker may have nothing to say to a torrent that leaves.
                var answered = raw.Dictionary is not null
                    || (trackerEvent == TrackerEvent.Stopped && raw.StatusCode is >= 200 and < 300 && raw.Body.AsSpan().Trim(" \t\r\n"u8).IsEmpty);
                if (!answered)
                {
                    throw new TrackerException(NotATracker(raw));
                }

                var response = AnnounceResponse.Parse(raw.Dictionary ?? new BencodeDictionary());
                var exchange = this.Exchange(kind, url, started, raw, response.FailureReason) with
                {
                    Interval = response.Interval,
                    Complete = response.Complete,
                    Incomplete = response.Incomplete,
                    PeerCount = response.HasFailure ? null : response.Peers.Count,
                };
                return new TrackerAnnounceOutcome(response, exchange);
            }
            catch (Exception ex) when (IsTrackerFailure(ex, cancellationToken))
            {
                throw new TrackerException(string.Format(CultureInfo.CurrentCulture, Strings.TrackerAnnounceFailed, trackerUrl, ex.Message), ex)
                {
                    Exchange = this.Exchange(kind, url, started, raw, ex.Message),
                };
            }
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
            const string kind = "scrape";
            var url = ScrapeUrlBuilder.TryBuild(trackerUrl, infoHashEncoded);
            var started = Stopwatch.GetTimestamp();
            if (url is null)
            {
                return new TrackerScrapeOutcome(null, this.Exchange(kind, trackerUrl, started, null, Strings.TrackerScrapeUnsupported));
            }

            TrackerResponse? raw = null;
            try
            {
                raw = await this.WithCertificatePolicy(ignoreCertificateErrors).GetAsync(url, profile, proxy, cancellationToken).ConfigureAwait(false);
                var response = raw.Dictionary is not null ? ScrapeResponse.Parse(raw.Dictionary, infoHash) : null;
                var exchange = this.Exchange(kind, url, started, raw, response is null ? NotATracker(raw) : response.FailureReason) with
                {
                    Complete = response?.Complete,
                    Incomplete = response?.Incomplete,
                };
                return new TrackerScrapeOutcome(response, exchange);
            }
            catch (Exception ex) when (IsTrackerFailure(ex, cancellationToken))
            {
                throw new TrackerException(string.Format(CultureInfo.CurrentCulture, Strings.TrackerScrapeFailed, trackerUrl, ex.Message), ex)
                {
                    Exchange = this.Exchange(kind, url, started, raw, ex.Message),
                };
            }
        }

        /// <summary>
        /// Every way a request can go wrong (refused connection, TLS, proxy, malformed reply, a bug in the
        /// transport) is one thing to the engine: this announce did not happen, try again later. Only the
        /// caller's own cancellation passes through unchanged.
        /// </summary>
        private static bool IsTrackerFailure(Exception ex, CancellationToken cancellationToken) =>
            ex is not OperationCanceledException || !cancellationToken.IsCancellationRequested;

        /// <summary>Gets what answered in the tracker's place: the HTTP status, and what a short plain text says.</summary>
        private static string NotATracker(TrackerResponse raw)
        {
            var answer = raw.StatusLine[..Math.Min(raw.StatusLine.Length, MaxShownText)];
            if (raw.Body.Length is > 0 and <= MaxShownText
                && Encoding.UTF8.GetString(raw.Body).Trim() is { Length: > 0 } text
                && !text.Contains('<', StringComparison.Ordinal))
            {
                answer += ": " + text;
            }

            answer = string.Concat(answer.Select(c => char.IsControl(c) ? ' ' : c));
            return string.Format(CultureInfo.CurrentCulture, Strings.TrackerNotATracker, answer);
        }

        private TrackerExchange Exchange(string kind, string url, long started, TrackerResponse? raw, string? error) => new()
        {
            Timestamp = this.clock.Now,
            Kind = kind,
            RequestUrl = url,
            ResponseHeaders = raw?.RawHeaders[..Math.Min(raw.RawHeaders.Length, MaxShownHeaders)],
            DurationMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds,
            Error = error,
        };

        private TrackerHttpClient WithCertificatePolicy(bool ignoreCertificateErrors) => ignoreCertificateErrors
            ? this.http.WithIgnoredCertificateErrors()
            : this.http;
    }
}
