namespace RatioMaster.App.Services
{
    using System.Collections.Generic;
    using System.IO;
    using System.Threading.Tasks;

    using RatioMaster.Core.Torrents;

    /// <summary>
    /// Reads .torrent files without holding up the window: a thousand of them take a while, and a network drive that does not
    /// answer takes a minute.
    /// </summary>
    internal static class TorrentReader
    {
        /// <summary>Reads the files that can be read, and says what is wrong with each of the others.</summary>
        public static Task<(List<TorrentFile> Torrents, List<string> Problems)> ReadAsync(IReadOnlyList<string> paths) => Task.Run(() =>
        {
            var torrents = new List<TorrentFile>();
            var problems = new List<string>();
            foreach (var path in paths)
            {
                try
                {
                    torrents.Add(TorrentFile.Load(path));
                }
                catch (TorrentFormatException ex)
                {
                    problems.Add($"{Path.GetFileName(path)}: {ex.Message}");
                }
            }

            return (torrents, problems);
        });
    }
}
