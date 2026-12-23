namespace RatioMaster.App.Services
{
    using System;
    using System.Runtime.InteropServices;

    /// <summary>Talks to the objects of macOS itself, for what Avalonia does not do or tell. Only from the thread of the interface.</summary>
    internal static class ObjectiveC
    {
        private const string Library = "/usr/lib/libobjc.dylib";

        public static IntPtr Send(IntPtr receiver, string message, IntPtr argument = default) =>
            SendMessage(receiver, RegisterSelector(message), argument);

        /// <summary>Sends a question. The answer is in the lowest byte, and the others can have anything in them.</summary>
        public static bool Ask(IntPtr receiver, string question, IntPtr argument = default) =>
            (Send(receiver, question, argument) & byte.MaxValue) != 0;

        [DllImport(Library, EntryPoint = "objc_getClass")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        public static extern IntPtr GetClass([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(Library, EntryPoint = "objc_msgSend")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr SendMessage(IntPtr receiver, IntPtr selector, IntPtr argument);

        [DllImport(Library, EntryPoint = "sel_registerName")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        private static extern IntPtr RegisterSelector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);
    }
}
