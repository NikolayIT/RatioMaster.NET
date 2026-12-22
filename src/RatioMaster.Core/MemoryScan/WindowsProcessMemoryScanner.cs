namespace RatioMaster.Core.MemoryScan
{
    using System.Diagnostics;
    using System.Runtime.InteropServices;
    using System.Runtime.Versioning;

    /// <summary>Reads another process's memory with kernel32, as the old ProcessMemoryReader did.</summary>
    [SupportedOSPlatform("windows")]
    public sealed partial class WindowsProcessMemoryScanner : IProcessMemoryScanner
    {
        private const uint ProcessVmRead = 0x0010;
        private const int ErrorAccessDenied = 5;

        public bool IsSupported => true;

        public ProcessMemorySession? Open(string processName)
        {
            ArgumentException.ThrowIfNullOrEmpty(processName);
            ProcessMemorySession? session = null;
            var isDenied = false;
            foreach (var process in Process.GetProcessesByName(processName))
            {
                using (process)
                {
                    // The first one that lets itself be read: another copy of the client may run as administrator.
                    if (session is null)
                    {
                        var handle = OpenProcess(ProcessVmRead, 0, (uint)process.Id);
                        isDenied |= handle == IntPtr.Zero && Marshal.GetLastPInvokeError() == ErrorAccessDenied;
                        session = handle == IntPtr.Zero ? null : new Session(handle);
                    }
                }
            }

            return session is null && isDenied
                ? throw new UnauthorizedAccessException(Marshal.GetPInvokeErrorMessage(ErrorAccessDenied))
                : session;
        }

        [LibraryImport("kernel32.dll", SetLastError = true)]
        private static partial IntPtr OpenProcess(uint desiredAccess, int inheritHandle, uint processId);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool ReadProcessMemory(IntPtr process, IntPtr baseAddress, [Out] byte[] buffer, nuint size, out nuint bytesRead);

        [LibraryImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static partial bool CloseHandle(IntPtr handle);

        private sealed class Session(IntPtr handle) : ProcessMemorySession
        {
            private IntPtr handle = handle;

            public override int Read(long address, byte[] buffer)
            {
                if (this.handle == IntPtr.Zero)
                {
                    return 0;
                }

                return ReadProcessMemory(this.handle, (IntPtr)address, buffer, (nuint)buffer.Length, out var read)
                    ? (int)read
                    : 0;
            }

            public override void Dispose()
            {
                if (this.handle != IntPtr.Zero)
                {
                    CloseHandle(this.handle);
                    this.handle = IntPtr.Zero;
                }

                base.Dispose();
            }
        }
    }
}
