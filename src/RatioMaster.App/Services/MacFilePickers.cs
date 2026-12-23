namespace RatioMaster.App.Services
{
    using System;

    /// <summary>
    /// Avalonia keeps the last file picker of macOS until it opens the next one. macOS 26 and 27 go on arranging the list of file
    /// types in it all that time, which takes up to a quarter of a processor core (issue #74, and 23325 of Avalonia).
    /// </summary>
    internal static class MacFilePickers
    {
        /// <summary>Takes the list of file types out of the pickers that are closed.</summary>
        public static void CleanUp()
        {
            if (!OperatingSystem.IsMacOS())
            {
                return;
            }

            var application = ObjectiveC.Send(ObjectiveC.GetClass("NSApplication"), "sharedApplication");
            var windows = ObjectiveC.Send(application, "windows");
            var count = ObjectiveC.Send(windows, "count");
            for (IntPtr index = 0; index < count; index++)
            {
                // One to open files is a special one to save them.
                var window = ObjectiveC.Send(windows, "objectAtIndex:", index);
                if (ObjectiveC.Ask(window, "isKindOfClass:", ObjectiveC.GetClass("NSSavePanel")) && !ObjectiveC.Ask(window, "isVisible"))
                {
                    _ = ObjectiveC.Send(window, "setAccessoryView:");
                }
            }
        }
    }
}
