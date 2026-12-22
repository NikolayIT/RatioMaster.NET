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
        /// Reads the file. Returns null when there is none, or when it cannot be read: one wrong character in a file edited by
        /// hand must not cost everything else in it, so a copy is made of it then.
        /// </summary>
        public T? Read<T>(Func<string, T> parse, out FileProblem? problem)
            where T : class
        {
            problem = null;
            this.needsCopy = false;
            this.wasMissing = !File.Exists(path);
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
            if (this.wasMissing && File.Exists(path))
            {
                // The drive it is on was connected only after the program had started without any settings or torrents.
                throw new IOException($"The file '{path}' already exists.");
            }

            if (this.needsCopy)
            {
                ConfigFile.SetAside(path);
                this.needsCopy = false;
            }

            ConfigFile.Write(path, content);
            this.wasMissing = false;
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
