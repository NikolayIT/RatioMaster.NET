namespace RatioMaster.App.Views
{
    using System;
    using System.Runtime.InteropServices;

    using Avalonia.Controls;

    /// <summary>What <see cref="Window.WindowState"/> cannot do or tell about the full screen of macOS.</summary>
    internal static class MacFullScreen
    {
        /// <summary>NSWindowStyleMaskFullScreen.</summary>
        private const nint FullScreenStyle = 1 << 14;

        /// <summary>
        /// Gets a value indicating whether a window has the full screen or is on its way there. Its state changes at the end of
        /// that only, and the window has the size of the screen before. It is marked before it gets that size.
        /// </summary>
        public static bool HasOrEnters(Window window) =>
            HandleOf(window) is { } handle && (SendMessage(handle, RegisterSelector("styleMask"), IntPtr.Zero) & FullScreenStyle) != 0;

        /// <summary>
        /// Begins to leave the full screen as the green button does. When <see cref="Window.WindowState"/> is set for that it
        /// changes at once, and nothing tells when the window is really out of it. This way it changes at the end.
        /// </summary>
        /// <returns>False when the window is not one of macOS.</returns>
        public static bool Leave(Window window)
        {
            if (HandleOf(window) is not { } handle)
            {
                return false;
            }

            _ = SendMessage(handle, RegisterSelector("toggleFullScreen:"), IntPtr.Zero);
            return true;
        }

        private static IntPtr? HandleOf(Window window) =>
            OperatingSystem.IsMacOS() && window.TryGetPlatformHandle() is { HandleDescriptor: "NSWindow" } handle ? handle.Handle : null;

        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SendMessage(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "sel_registerName")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr RegisterSelector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    }
}
