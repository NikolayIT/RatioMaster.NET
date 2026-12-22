namespace RatioMaster.Core.MemoryScan
{
    /// <summary>Opens another process's memory so a running client's announce values can be copied.</summary>
    public interface IProcessMemoryScanner
    {
        /// <summary>Gets a value indicating whether scanning is available; false on platforms where reading another process's memory is not possible.</summary>
        bool IsSupported { get; }

        /// <summary>
        /// Opens the first process with this name that can be read, or null when it is not running. Throws an
        /// <see cref="UnauthorizedAccessException"/> when it runs, but as another user.
        /// </summary>
        ProcessMemorySession? Open(string processName);
    }
}
