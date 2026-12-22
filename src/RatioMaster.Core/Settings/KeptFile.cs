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

        /// <summary>
        /// What was in the file when this program last read or wrote it, and nothing when it was not there because another
        /// program is still to write it. Null when that is not known.
        /// </summary>
        private string? known;

        /// <summary>
        /// Reads the file. Returns null when there is none, or when it cannot be read: one wrong character in a file edited by
        /// hand must not cost everything else in it, so a copy is made of it then. <paramref name="isTaken"/> tells that
        /// another copy of the program has the folder.
        /// </summary>
        public T? Read<T>(Func<string, T> parse, bool isTaken, out FileProblem? problem)
            where T : class
        {
            problem = null;
            this.needsCopy = false;
            var isThere = File.Exists(path);
            this.wasMissing = !isThere && !isTaken;
            this.known = isThere || !isTaken ? null : string.Empty;
            if (!isThere)
            {
                return null;
            }

            try
            {
                this.known = ConfigFile.Read(path);
                return parse(this.known);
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
            this.KeepWhatIsThere();
            ConfigFile.Write(path, content, this.KeepWhatIsThere);
            this.wasMissing = false;
            this.needsCopy = false;
            this.known = content;
        }

        /// <summary>Makes a copy of the file when there is something in it that is not in this program.</summary>
        private void KeepWhatIsThere()
        {
            if (!File.Exists(path))
            {
                return;
            }

            if (this.wasMissing)
            {
                // The drive it is on was connected only after the program had started without any settings or torrents.
                throw new IOException($"The file '{path}' already exists.");
            }

            if (this.needsCopy)
            {
                ConfigFile.SetAside(path);
            }
            else if (this.known is not null && this.known != ConfigFile.Read(path))
            {
                // Somebody else has written it: a copy of the program that had the folder until now, or a text editor.
                ConfigFile.SetAside(path, ".other");
            }
        }

        private string? TrySetAside()
        {
            try
            {
                var copy = ConfigFile.SetAside(path);

                // From one that could be copied only after all attempts to read it, this is what it held.
                this.known ??= ConfigFile.Read(copy);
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
