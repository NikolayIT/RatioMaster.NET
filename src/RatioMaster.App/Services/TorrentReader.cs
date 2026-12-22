namespace RatioMaster.App.Services
{
    using System;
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
        /// <summary>
        /// Reads the files that can be read, and says what is wrong with each of the others. Only what is wanted of each one is
        /// kept: a torrent can have thousands of files in it, and a folder thousands of torrents.
        /// </summary>
        public static Task<(List<T> Torrents, List<string> Problems)> ReadAsync<T>(IReadOnlyList<string> paths, Func<TorrentFile, T> select) => Task.Run(() =>
        {
            var torrents = new List<T>();
            var problems = new List<string>();
            foreach (var path in paths)
            {
                try
                {
                    torrents.Add(select(TorrentFile.Load(path)));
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
