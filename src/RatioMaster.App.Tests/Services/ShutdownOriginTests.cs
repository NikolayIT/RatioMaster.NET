namespace RatioMaster.App.Tests.Services
{
    using Avalonia.Controls.ApplicationLifetimes;

    using RatioMaster.App.Services;

    /// <summary>What Avalonia knows about the end of the program.</summary>
    public sealed class ShutdownOriginTests
    {
        /// <summary>It is not public there, so an update can take it away.</summary>
        [Fact]
        public void AvaloniaTellsWhetherTheSystemEndsTheProgram() => Assert.False(ShutdownOrigin.IsSystem(new ShutdownRequestedEventArgs()));
    }
}
