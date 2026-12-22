namespace RatioMaster.Core.Sessions
{
    using RatioMaster.Core.Torrents;

    /// <summary>The torrent facts the session engine needs, independent of the .torrent file object.</summary>
    public sealed record TorrentDescriptor
    {
        public required byte[] InfoHash { get; init; }

        public required long TotalLength { get; init; }

        public required string TrackerUrl { get; init; }

        public string Name { get; init; } = string.Empty;

        /// <summary>Gets the local .torrent path, when the torrent was loaded from disk.</summary>
        public string? FilePath { get; init; }

        /// <summary>
        /// Gets a torrent out of a saved session without its .torrent file, which may have been moved or deleted since, or
        /// be on a drive that is not connected. Null when the session has only the file's path, as it did before 1.4.
        /// </summary>
        public static TorrentDescriptor? FromSession(SessionEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);
            if (entry.InfoHash is not { Length: 40 } hash || !hash.All(char.IsAsciiHexDigit) || entry.TotalLength is not { } length || length < 0)
            {
                return null;
            }

            return new TorrentDescriptor
            {
                InfoHash = Convert.FromHexString(hash),
                TotalLength = length,
                TrackerUrl = entry.TrackerUrl ?? string.Empty,
                Name = entry.Name,
                FilePath = entry.TorrentPath,
            };
        }

        public static TorrentDescriptor FromFile(TorrentFile file, string? trackerUrl = null)
        {
            ArgumentNullException.ThrowIfNull(file);
            return new TorrentDescriptor
            {
                InfoHash = file.GetInfoHashBytes(),
                TotalLength = file.TotalLength,
                TrackerUrl = trackerUrl ?? file.PreferredAnnounce,
                Name = file.Name,
                FilePath = file.Path,
            };
        }
    }
}
