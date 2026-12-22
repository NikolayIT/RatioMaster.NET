namespace RatioMaster.Core.Sessions
{
    /// <summary>An immutable snapshot of a session's live counters, read once per second by the UI.</summary>
    public sealed record TorrentStats
    {
        public required TorrentSessionState State { get; init; }

        public string? StopReason { get; init; }

        public long Uploaded { get; init; }

        public long Downloaded { get; init; }

        public long Left { get; init; }

        public long TotalSize { get; init; }

        /// <summary>
        /// Gets the upload/download ratio, or null until at least 100 KB has been downloaded. For a complete torrent that
        /// downloaded less than that in this run it is the upload against the size of the torrent.
        /// </summary>
        public double? Ratio { get; init; }

        public double FinishedPercent { get; init; }

        /// <summary>
        /// Gets the Finished (%) to start from next time: the progress reached, rounded down to four decimals, so a torrent
        /// never resumes as complete before it is. Null while this run has downloaded nothing.
        /// </summary>
        public double? ResumeFinishedPercent { get; init; }

        public int? Seeders { get; init; }

        public int? Leechers { get; init; }

        /// <summary>Gets the upload speed of the last second in bytes, its random part included; 0 while the counter does not grow (stopped, paused, or no answer from the tracker yet).</summary>
        public long UploadRateBytes { get; init; }

        /// <summary>Gets the download speed of the last second in bytes, its random part included; 0 while the counter does not grow (stopped, complete, or no answer from the tracker yet).</summary>
        public long DownloadRateBytes { get; init; }

        public TimeSpan TotalRunningTime { get; init; }

        public TimeSpan? NextUpdateIn { get; init; }

        public TimeSpan? StopAfterRemaining { get; init; }

        /// <summary>Gets the tracker key the announces carry now, which changes while running for the clients that roll theirs.</summary>
        public string Key { get; init; } = string.Empty;

        /// <summary>
        /// Gets the number of peers an announce asks for now, which some clients lower once they seed. Empty for those that do
        /// not say one.
        /// </summary>
        public string NumWant { get; init; } = string.Empty;

        public bool IsRunning => this.State is TorrentSessionState.Downloading or TorrentSessionState.Seeding
            or TorrentSessionState.Updating or TorrentSessionState.Starting;
    }
}
