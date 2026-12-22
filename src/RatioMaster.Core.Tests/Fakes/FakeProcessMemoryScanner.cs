namespace RatioMaster.Core.Tests.Fakes
{
    using RatioMaster.Core.MemoryScan;

    /// <summary>A "running client" whose memory is the given bytes, or one that is not running.</summary>
    internal sealed class FakeProcessMemoryScanner(byte[] memory, bool canOpen = true) : IProcessMemoryScanner
    {
        public bool IsSupported => true;

        /// <summary>Gets or sets a value indicating whether the client is running.</summary>
        public bool CanOpen { get; set; } = canOpen;

        /// <summary>Gets or sets how much of the memory from its start is not mapped: reading any of it fails, as in Windows.</summary>
        public int Unmapped { get; set; }

        /// <summary>Gets or sets a range of the memory that is not mapped either.</summary>
        public (int From, int To) Gap { get; set; }

        /// <summary>Gets how many times the client's process was looked for.</summary>
        public int Opens { get; private set; }

        /// <summary>Gets or sets what happens while the client's process is looked for.</summary>
        public Action? Opening { get; set; }

        public ProcessMemorySession? Open(string processName)
        {
            this.Opens++;
            this.Opening?.Invoke();
            return this.CanOpen ? new Session(memory, this.Unmapped, this.Gap) : null;
        }

        private sealed class Session(byte[] memory, int unmapped, (int From, int To) gap) : ProcessMemorySession
        {
            public override int Read(long address, byte[] buffer)
            {
                if (address >= memory.Length || address < unmapped || (address < gap.To && address + buffer.Length > gap.From))
                {
                    return 0;
                }

                var count = (int)Math.Min(buffer.Length, memory.Length - address);
                Array.Copy(memory, address, buffer, 0, count);
                return count;
            }
        }
    }
}
