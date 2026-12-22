namespace RatioMaster.App.Views
{
    using System;
    using System.Runtime.InteropServices;

    using Avalonia.Controls;

    /// <summary>
    /// Takes a window out of the full screen on macOS as its green button does. When <see cref="Window.WindowState"/> is set
    /// for that it changes at once, and nothing tells when the window is really out of it. This way it changes at the end.
    /// </summary>
    internal static class MacFullScreen
    {
        /// <summary>Begins to leave the full screen.</summary>
        /// <returns>False when the window is not one of macOS.</returns>
        public static bool Leave(Window window)
        {
            if (!OperatingSystem.IsMacOS() || window.TryGetPlatformHandle() is not { HandleDescriptor: "NSWindow" } handle)
            {
                return false;
            }

            _ = SendMessage(handle.Handle, RegisterSelector("toggleFullScreen:"), IntPtr.Zero);
            return true;
        }

        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "objc_msgSend")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SendMessage(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport("/usr/lib/libobjc.dylib", EntryPoint = "sel_registerName")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr RegisterSelector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    }
}
