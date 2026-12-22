namespace RatioMaster.Core.MemoryScan
{
    using System.Diagnostics;
    using System.Runtime.Versioning;

    /// <summary>
    /// Best-effort reader using /proc/&lt;pid&gt;/mem. Needs the same user (or ptrace permission), so it can
    /// legitimately fail; callers fall back to generated values.
    /// </summary>
    [SupportedOSPlatform("linux")]
    public sealed class LinuxProcessMemoryScanner : IProcessMemoryScanner
    {
        public bool IsSupported => true;

        public ProcessMemorySession? Open(string processName)
        {
            ArgumentException.ThrowIfNullOrEmpty(processName);
            ProcessMemorySession? session = null;
            UnauthorizedAccessException? denied = null;
            foreach (var process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    try
                    {
                        session ??= OpenMemory(process.Id);
                    }
                    catch (UnauthorizedAccessException ex)
                    {
                        denied = ex;
                    }
                }
            }

            return session is null && denied is not null ? throw denied : session;
        }

        private static Session? OpenMemory(int processId)
        {
            try
            {
                return new Session(new FileStream($"/proc/{processId}/mem", FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            }
            catch (Exception ex) when (ex is IOException or ArgumentException)
            {
                // It has just ended.
                return null;
            }
        }

        private sealed class Session(FileStream stream) : ProcessMemorySession
        {
            public override int Read(long address, byte[] buffer)
            {
                try
                {
                    stream.Seek(address, SeekOrigin.Begin);
                    return stream.Read(buffer, 0, buffer.Length);
                }
                catch (Exception ex) when (ex is IOException or ArgumentOutOfRangeException or NotSupportedException)
                {
                    // Unmapped region: skip it.
                    return 0;
                }
            }

            public override void Dispose()
            {
                stream.Dispose();
                base.Dispose();
            }
        }
    }
}
