namespace RatioMaster.App.Services
{
    using System.Runtime.CompilerServices;

    using Avalonia.Controls.ApplicationLifetimes;

    /// <summary>Tells who ends the program: the user, or the system, which waits only a few seconds for that.</summary>
    internal static class ShutdownOrigin
    {
        /// <summary>Asks Avalonia, which knows it from what macOS sends along when it shuts down, but keeps it to itself.</summary>
        /// <returns>True when the computer shuts down or the user signs out.</returns>
        [UnsafeAccessor(UnsafeAccessorKind.Method, Name = "get_IsOSShutdown")]
        public static extern bool IsSystem(ShutdownRequestedEventArgs request);
    }
}
