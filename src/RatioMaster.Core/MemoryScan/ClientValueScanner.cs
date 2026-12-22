namespace RatioMaster.Core.MemoryScan
{
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;

    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Resources;

    /// <summary>
    /// Copies a running client's real announce values (peer id, key, port, numwant) out of its memory,
    /// reproducing the old RM.GETDATA scan.
    /// </summary>
    public sealed partial class ClientValueScanner
    {
        /// <summary>
        /// How long a search that found nothing stands before the next one. Every torrent that starts looks for its
        /// client, on the UI thread, and a search goes through the whole process list, and through the client's memory
        /// when it runs: starting a thousand uTorrent torrents at once kept the window busy for 11 seconds.
        /// </summary>
        internal const int MissWaitSeconds = 60;

        /// <summary>
        /// How long the values read out of a running client are used again, so that torrents started together read its
        /// memory once (issue #60). A few seconds later the client may have rolled its key.
        /// </summary>
        internal const int HitWaitSeconds = 5;

        private const int BlockSize = 64 * 1024;

        /// <summary>How much of a block is searched again together with the next one: more than the longest announce.</summary>
        private const int OverlapSize = 4 * 1024;

        private readonly IProcessMemoryScanner scanner;
        private readonly ISystemClock clock;
        private readonly Lock gate = new();

        /// <summary>The newest search that ended for each profile, by name: its number, when it ended, and what it found (null when nothing).</summary>
        private readonly Dictionary<string, (long Search, DateTimeOffset CheckedAt, ScanValues? Values)> results = new(StringComparer.Ordinal);

        private long searches;

        public ClientValueScanner(IProcessMemoryScanner? scanner = null, ISystemClock? clock = null)
        {
            this.scanner = scanner ?? ProcessMemoryScanners.ForCurrentPlatform();
            this.clock = clock ?? SystemClock.Instance;
        }

        public bool IsSupported => this.scanner.IsSupported;

        /// <summary>
        /// Scans the client's process and returns the values found, or null when the client is not running,
        /// the platform does not allow it, or nothing matched. <paramref name="fallback"/> fills any missing field.
        /// A recent result is reused for <see cref="HitWaitSeconds"/> seconds, or <see cref="MissWaitSeconds"/>
        /// seconds when nothing was found. Explicit regeneration bypasses both waits.
        /// </summary>
        public ClientIdentity? TryScan(ClientProfile profile, ClientIdentity fallback, Action<string>? log = null, bool ignoreRecentMiss = false)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(fallback);

            var spec = profile.MemoryScan;
            if (spec is null || !this.scanner.IsSupported)
            {
                return null;
            }

            bool skipMiss = false;
            ScanValues? cached = null;
            long search = 0;
            lock (this.gate)
            {
                if (!ignoreRecentMiss &&
                    this.results.TryGetValue(profile.Name, out var previous) &&
                    this.IsRecent(previous.CheckedAt, previous.Values is null ? MissWaitSeconds : HitWaitSeconds))
                {
                    if (previous.Values is { } found)
                    {
                        cached = found;
                    }
                    else
                    {
                        skipMiss = true;
                    }
                }

                if (!skipMiss && cached is null)
                {
                    search = ++this.searches;
                }
            }

            if (cached is not null)
            {
                return ApplyFallback(cached, fallback);
            }

            if (skipMiss)
            {
                log?.Invoke(string.Format(CultureInfo.CurrentCulture, Strings.ScanSkippedAfterMiss, spec.ProcessName));
                return null;
            }

            var values = this.Scan(profile, spec, log);
            lock (this.gate)
            {
                // Searches can overlap (a start on the UI thread, Regenerate on the thread pool). The one that began last
                // saw the client last, so an older one that ends after it does not undo what it found.
                if (!this.results.TryGetValue(profile.Name, out var newest) || newest.Search < search)
                {
                    this.results[profile.Name] = (search, this.clock.Now, values);
                }
            }

            return values is null ? null : ApplyFallback(values, fallback);
        }

        /// <summary>
        /// Gets the first whole announce in the client's memory, or else the best one there is. It can lie across two blocks,
        /// so the end of each block is searched again with the next one, and an announce that runs into the end of a block
        /// waits for the rest of it: taking what the first block has would put made-up values next to the client's own.
        /// </summary>
        private static string? FindAnnounce(ProcessMemorySession session, ClientMemoryScanSpec spec, int keyLength)
        {
            var block = new byte[BlockSize];
            var searched = new byte[OverlapSize + BlockSize];
            var kept = 0;
            Announce? best = null;
            for (var offset = spec.StartOffset; offset < spec.MaxOffset; offset += BlockSize)
            {
                if (!session.ReadAroundGaps(offset, block))
                {
                    if (best is { Worth: Announce.Whole })
                    {
                        break;
                    }

                    kept = 0;
                    continue;
                }

                block.CopyTo(searched.AsSpan(kept));
                var length = kept + BlockSize;
                if (FindAnnounce(spec.SearchString, Encoding.Latin1.GetString(searched, 0, length), keyLength) is { } found)
                {
                    if (found is { Worth: Announce.Whole, GoesOn: false })
                    {
                        return found.Text;
                    }

                    // The one that went on at the end of the last block is the first in this one, as far as it goes.
                    if (best is null or { GoesOn: true } || found.Worth > best.Worth)
                    {
                        best = found;
                    }
                }

                kept = Math.Min(OverlapSize, length);
                searched.AsSpan(length - kept, kept).CopyTo(searched);
            }

            return best?.Text;
        }

        /// <summary>
        /// Gets the first of the best announces in the text, so that all the values come from one announce and none from
        /// another nearby.
        /// </summary>
        private static Announce? FindAnnounce(string marker, string text, int keyLength)
        {
            Announce? best = null;
            for (var at = text.IndexOf(marker, StringComparison.Ordinal);
                at >= 0 && best is not { Worth: Announce.Whole };
                at = text.IndexOf(marker, at + marker.Length, StringComparison.Ordinal))
            {
                foreach (var place in PlacesInAnnounce(marker, at, text))
                {
                    var announce = AnnounceAt(place, text, keyLength);
                    if (announce is not null && (best is null || announce.Worth > best.Worth))
                    {
                        best = announce;
                    }
                }
            }

            return best;
        }

        /// <summary>
        /// Gets where the announce that a marker was found in can be. The marker can be any part of its address: "?info_hash=",
        /// "&amp;peer_id=", or "/announce", which the "?" is still to come after. That one may belong to the next address, though,
        /// which can follow without anything in between.
        /// </summary>
        private static int[] PlacesInAnnounce(string marker, int at, string text)
        {
            if (marker.LastIndexOf('?') is var last and >= 0)
            {
                return [at + last + 1];
            }

            var end = EndOfPart(text, at + marker.Length);
            return end < text.Length && text[end] == '?' ? [at, end + 1] : [at];
        }

        /// <summary>
        /// Cuts out what the client itself has put into the announce that is around a place in the text: from the info hash or
        /// the peer ID on, whichever comes first. What stands before them belongs to the address of the tracker, which can have
        /// a key of its own in it: the user's private one. That is all there is when there is no peer ID, so there is no
        /// announce then. The memory of an old announce can be in use again for something else, which cuts it off at any place,
        /// so one whose key is shorter than the client's is not a whole one.
        /// </summary>
        private static Announce? AnnounceAt(int place, string text, int keyLength)
        {
            var start = place;
            while (start > 0 && place - start < OverlapSize && IsPartOfQuery(text[start - 1]))
            {
                start--;
            }

            var end = EndOfPart(text, place);

            // Every parameter gets a "&" before it, also the first one, which has a "?" there.
            var query = "&" + text[start..end] + " ";
            var own = OwnParametersRegex().Match(query);
            if (!own.Success || Match(PeerIdRegex(), own.Value) is null)
            {
                return null;
            }

            var worth = PortRegex().IsMatch(own.Value) && Match(KeyRegex(), own.Value) is { } key
                ? key.Length == keyLength ? Announce.Whole : Announce.WithKey
                : 0;
            return new Announce(own.Value, worth, end == text.Length);
        }

        /// <summary>Gets where the part of an address that goes on at a place ends: at a "?" or at the end of the address.</summary>
        private static int EndOfPart(string text, int place)
        {
            while (place < text.Length && IsPartOfQuery(text[place]))
            {
                place++;
            }

            return place;
        }

        /// <summary>Tells whether a character can be in the part of an address behind the "?".</summary>
        private static bool IsPartOfQuery(char character) => character is > ' ' and <= '~' and not '?';

        private static ScanValues Extract(string text, ClientProfile profile, Action<string>? log)
        {
            var peerId = Match(PeerIdRegex(), text);
            var key = Match(KeyRegex(), text);
            var port = Match(PortRegex(), text);
            var numWant = Match(NumWantRegex(), text);

            if (peerId is not null)
            {
                log?.Invoke($"====> PeerID = {peerId}");
            }

            if (key is not null)
            {
                log?.Invoke($"====> Key = {key}");
            }

            if (port is not null)
            {
                log?.Invoke($"====> Port = {port}");
            }

            if (numWant is not null)
            {
                log?.Invoke($"====> NumWant = {numWant}");
            }

            if (numWant is not null && !int.TryParse(numWant, NumberStyles.Integer, CultureInfo.InvariantCulture, out _))
            {
                numWant = profile.DefaultNumWant.ToString(CultureInfo.InvariantCulture);
            }

            return new ScanValues(peerId, key, port, numWant);
        }

        private static ClientIdentity ApplyFallback(ScanValues values, ClientIdentity fallback) => new()
        {
            PeerId = values.PeerId ?? fallback.PeerId,
            Key = values.Key ?? fallback.Key,
            Port = values.Port ?? fallback.Port,
            NumWant = values.NumWant ?? fallback.NumWant,

            // A key that was made up is to be made up again when the client would, which goes by the source.
            Source = values.Key is null ? ClientIdentitySource.Generated : ClientIdentitySource.CopiedFromProcess,
        };

        private static string? Match(Regex regex, string text)
        {
            var match = regex.Match(text);
            return match.Success ? match.Groups[1].Value : null;
        }

        [GeneratedRegex("&(info_hash|peer_id)=.*")]
        private static partial Regex OwnParametersRegex();

        [GeneratedRegex("&peer_id=(.+?)(&| )")]
        private static partial Regex PeerIdRegex();

        [GeneratedRegex("&key=(.+?)(&| )")]
        private static partial Regex KeyRegex();

        [GeneratedRegex("&port=(.+?)(&| )")]
        private static partial Regex PortRegex();

        [GeneratedRegex("&numwant=(.+?)(&| )")]
        private static partial Regex NumWantRegex();

        private ScanValues? Scan(ClientProfile profile, ClientMemoryScanSpec spec, Action<string>? log)
        {
            log?.Invoke(string.Format(CultureInfo.CurrentCulture, Strings.ScanLookingForProcess, spec.ProcessName));
            using var session = this.Open(spec.ProcessName, log);
            if (session is null)
            {
                return null;
            }

            if (FindAnnounce(session, spec, profile.Key.Length) is not { } announce)
            {
                log?.Invoke(string.Format(CultureInfo.CurrentCulture, Strings.ScanFailed, profile.Name));
                return null;
            }

            var values = Extract(announce, profile, log);
            log?.Invoke(Strings.ScanSucceeded);
            return values;
        }

        private ProcessMemorySession? Open(string processName, Action<string>? log)
        {
            try
            {
                if (this.scanner.Open(processName) is { } session)
                {
                    return session;
                }

                log?.Invoke(string.Format(CultureInfo.CurrentCulture, Strings.ScanProcessNotFound, processName));
            }
            catch (UnauthorizedAccessException ex)
            {
                log?.Invoke($"{processName}: {ex.Message}");
            }

            return null;
        }

        private bool IsRecent(DateTimeOffset checkedAt, int seconds)
        {
            // A clock adjustment backwards should not extend a cached result.
            var since = this.clock.Now - checkedAt;
            return since >= TimeSpan.Zero && since < TimeSpan.FromSeconds(seconds);
        }

        /// <summary>An announce found in the memory; one that goes on reaches the end of what was searched, and more of it may follow.</summary>
        private sealed record Announce(string Text, int Worth, bool GoesOn)
        {
            /// <summary>What one with a port and a key is worth.</summary>
            public const int WithKey = 1;

            /// <summary>What one with a port and a key as long as the client's is worth.</summary>
            public const int Whole = 2;
        }

        private sealed record ScanValues(string? PeerId, string? Key, string? Port, string? NumWant);
    }
}
