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
        /// </summary>
        public static void Write(string path, string content)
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
            }
        }

        /// <summary>
        /// Keeps a copy of a file before something is written over it that does not have what is in it. Returns the copy's path.
        /// An earlier copy with something else in it stays, as that is nowhere else either.
        /// </summary>
        public static string SetAside(string path, string extension = ".broken")
        {
            var copy = path + extension;
            for (var number = 2; number <= Copies && File.Exists(copy) && !HaveSameContent(path, copy); number++)
            {
                copy = path + extension + number;
            }

            File.Copy(path, copy, overwrite: true);
            return copy;
        }

        private static bool HaveSameContent(string path, string other) => File.ReadAllBytes(path).AsSpan().SequenceEqual(File.ReadAllBytes(other));
    }
}
