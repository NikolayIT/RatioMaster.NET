namespace RatioMaster.Core.Settings
{
    /// <summary>Reads and writes the files in the configuration folder so that nothing in them is lost.</summary>
    public static class ConfigFile
    {
        private const int Attempts = 10;

        /// <summary>How many copies are kept of one file.</summary>
        private const int Copies = 10;

        /// <summary>
        /// Reads a file, waiting up to a second for a backup, a virus scanner or a synchronization client to let go of it.
        /// Giving up at once would start the program with the defaults, which are then saved over what the file holds.
        /// </summary>
        public static string Read(string path)
        {
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return File.ReadAllText(path);
                }
                catch (IOException ex) when (attempt < Attempts && ex is not (FileNotFoundException or DirectoryNotFoundException))
                {
                    Thread.Sleep(100);
                }
            }
        }

        /// <summary>
        /// Writes a file in one piece, so that a crash cannot leave half of it. A virus scanner looks at a file right after it
        /// was written, and Windows does not replace or rename one that is open, so this waits up to half a second for it.
        /// What had it open may have changed it: <paramref name="beforeNextAttempt"/> can look at that, and throw to give up.
        /// </summary>
        public static void Write(string path, string content, Action? beforeNextAttempt = null)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var temporary = path + ".tmp";
            File.WriteAllText(temporary, content);
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    File.Move(temporary, path, overwrite: true);
                    return;
                }
                catch (Exception ex) when (attempt < Attempts && ex is IOException or UnauthorizedAccessException)
                {
                    Thread.Sleep(50);
                }

                beforeNextAttempt?.Invoke();
            }
        }

        /// <summary>
        /// Keeps a copy of a file before something is written over it that does not have what is in it. Returns the copy's path.
        /// An earlier copy with something else in it stays, as that is nowhere else either, until there are too many.
        /// </summary>
        public static string SetAside(string path, string extension = ".broken")
        {
            string[] copies = [path + extension, .. Enumerable.Range(2, Copies - 1).Select(number => path + extension + number)];

            // A copy keeps the time of what it was made of, so this is the one with the oldest content.
            var copy = Array.Find(copies, copy => !File.Exists(copy) || HaveSameContent(path, copy)) ?? copies.MinBy(File.GetLastWriteTimeUtc)!;
            File.Copy(path, copy, overwrite: true);
            return copy;
        }

        private static bool HaveSameContent(string path, string other) => File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(other));
    }
}
