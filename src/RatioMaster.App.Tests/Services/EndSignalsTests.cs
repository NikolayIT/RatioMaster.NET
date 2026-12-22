namespace RatioMaster.App.Tests.Services
{
    using System.Diagnostics;
    using System.Globalization;

    using RatioMaster.App.Services;

    public sealed class EndSignalsTests
    {
        /// <summary>The test sends the signal to itself, so it ends the tests when it is not held.</summary>
        [Fact]
        public async Task TheProgramIsAskedToEndInsteadOfBeingEnded()
        {
            Assert.SkipWhen(OperatingSystem.IsWindows(), "Windows has no such signals.");
            var asked = new TaskCompletionSource();
            using (new EndSignals(asked.SetResult))
            {
                using var kill = Process.Start("kill", ["-TERM", Environment.ProcessId.ToString(CultureInfo.InvariantCulture)]);
                await asked.Task.WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
            }
        }
    }
}
