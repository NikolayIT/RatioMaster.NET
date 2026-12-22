namespace RatioMaster.Core.Tests.MemoryScan
{
    using System.Diagnostics;

    using RatioMaster.Core.MemoryScan;

    /// <summary>The scanner of the system the tests run on, with real processes.</summary>
    public class ProcessMemoryScannerTests
    {
        private static readonly IProcessMemoryScanner Scanner = ProcessMemoryScanners.ForCurrentPlatform();

        [Fact]
        public void AProcessThatDoesNotRunIsNotOpened() => Assert.Null(Scanner.Open("no-such-process"));

        [Fact]
        public void TheOwnProcessCanBeOpened()
        {
            using var own = Process.GetCurrentProcess();
            using var session = Scanner.Open(own.ProcessName);
            Assert.Equal(Scanner.IsSupported, session is not null);
        }

        /// <summary>Windows lets nobody read this process of its own, not even an administrator.</summary>
        [Fact]
        public void AProcessThatMayNotBeReadIsNotTakenForOneThatDoesNotRun()
        {
            if (OperatingSystem.IsWindows())
            {
                Assert.NotEmpty(Assert.Throws<UnauthorizedAccessException>(() => Scanner.Open("csrss")).Message);
            }
        }
    }
}
