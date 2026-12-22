namespace RatioMaster.Core.MemoryScan
{
    /// <summary>An open handle to another process's memory.</summary>
    public abstract class ProcessMemorySession : IDisposable
    {
        /// <summary>The unit memory is mapped in; every platform the scanners run on uses it or a multiple.</summary>
        private const int PageSize = 4 * 1024;

        private readonly byte[] page = new byte[PageSize];

        /// <summary>Reads up to <paramref name="buffer"/>.Length bytes at <paramref name="address"/>. Returns 0 when unreadable.</summary>
        public abstract int Read(long address, byte[] buffer);

        /// <summary>
        /// Fills the buffer like <see cref="Read"/>, and also with what can be read of a block with gaps in it: one page that
        /// is not mapped fails the read of the whole block, and a program's memory often ends in the middle of one. The gaps
        /// read as zeros, at the end of the block too, so that nothing before a gap seems to go on after it. Returns false when
        /// nothing in the block can be read.
        /// </summary>
        public bool ReadAroundGaps(long address, byte[] buffer)
        {
            ArgumentNullException.ThrowIfNull(buffer);
            if (this.Read(address, buffer) == buffer.Length)
            {
                return true;
            }

            Array.Clear(buffer);
            var hasRead = false;
            for (var offset = 0; offset < buffer.Length; offset += PageSize)
            {
                var count = Math.Min(this.Read(address + offset, this.page), buffer.Length - offset);
                if (count > 0)
                {
                    this.page.AsSpan(0, count).CopyTo(buffer.AsSpan(offset));
                    hasRead = true;
                }
            }

            return hasRead;
        }

        public virtual void Dispose() => GC.SuppressFinalize(this);
    }
}
