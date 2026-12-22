namespace RatioMaster.Core.Sessions
{
    using System.Text.Json.Serialization;

    /// <summary>One torrent inside a saved session.</summary>
    public sealed record SessionEntry
    {
        [JsonConstructor]
        public SessionEntry()
        {
        }

        public string Name { get; set; } = string.Empty;

        /// <summary>Gets or sets the path of the .torrent file this entry was created from.</summary>
        public string? TorrentPath { get; set; }

        /// <summary>Gets or sets the tracker URL in use, which may differ from the torrent's announce.</summary>
        public string? TrackerUrl { get; set; }

        /// <summary>
        /// Gets or sets the info hash in hex. With <see cref="TotalLength"/> it is all an announce needs of the .torrent
        /// file, so the torrent comes back also when the file is gone. Sessions saved before 1.4 do not have it.
        /// </summary>
        public string? InfoHash { get; set; }

        /// <summary>Gets or sets the size of the torrent's content in bytes.</summary>
        public long? TotalLength { get; set; }

        /// <summary>
        /// Gets or sets whether the user has been told that the .torrent file is not there, which it may be again another time.
        /// Not set for a torrent that was loaded.
        /// </summary>
        public bool? ReportedMissing { get; set; }

        public TorrentSettings Settings { get; set; } = new();
    }
}
