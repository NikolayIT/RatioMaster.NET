namespace RatioMaster.Core.Settings
{
    /// <summary>
    /// A file in the configuration folder, which is read when the program starts and written over from then on, but not as long
    /// as there is something in it that would be lost.
    /// </summary>
    internal sealed class KeptFile(string path)
    {
        private bool wasMissing;
        private bool needsCopy;

        /// <summary>When the file was written and how long it is, as this program last read or wrote it.</summary>
        private (DateTime Written, long Length)? known;

        /// <summary>
        /// Reads the file. Returns null when there is none, or when it cannot be read: one wrong character in a file edited by
        /// hand must not cost everything else in it, so a copy is made of it then.
        /// </summary>
        public T? Read<T>(Func<string, T> parse, out FileProblem? problem)
            where T : class
        {
            problem = null;
            this.needsCopy = false;
            this.known = this.Look();
            this.wasMissing = this.known is null;
            if (this.wasMissing)
            {
                return null;
            }

            try
            {
                return parse(ConfigFile.Read(path));
            }
            catch (Exception ex)
            {
                // Whatever is wrong with it.
                this.needsCopy = true;
                problem = new FileProblem(ex.Message, this.TrySetAside());
                return null;
            }
        }

        /// <summary>Writes the file. Throws when it cannot be written, or holds something nobody has read and nobody can copy.</summary>
        public void Write(string content)
        {
            var current = this.Look();
            if (this.wasMissing && current is not null)
            {
                // The drive it is on was connected only after the program had started without any settings or torrents.
                throw new IOException($"The file '{path}' already exists.");
            }

            if (this.needsCopy)
            {
                // Not when the user has moved it away meanwhile.
                if (current is not null)
                {
                    ConfigFile.SetAside(path);
                }

                this.needsCopy = false;
            }
            else if (this.known is not null && current is not null && this.known != current)
            {
                // Somebody else has written it: a copy of the program that had the folder until now, or a text editor.
                ConfigFile.SetAside(path, ".other");
            }

            ConfigFile.Write(path, content);
            this.wasMissing = false;
            this.known = this.Look();
        }

        private (DateTime Written, long Length)? Look()
        {
            var file = new FileInfo(path);
            return file.Exists ? (file.LastWriteTimeUtc, file.Length) : null;
        }

        private string? TrySetAside()
        {
            try
            {
                var copy = ConfigFile.SetAside(path);
                this.needsCopy = false;
                return copy;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Tried again before it is written over.
                return null;
            }
        }
    }
}
