namespace RatioMaster.App.Services
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Runtime.Versioning;
    using System.Threading;

    /// <summary>
    /// Lets one program run on a configuration folder, as two would write over each other's settings and session. Starting
    /// it again, which is how many people look for a window that is in the tray, brings up the window of the one that runs
    /// and hands it the files to open.
    /// </summary>
    internal sealed class SingleInstance : IDisposable
    {
        private const string RequestExtension = ".request";
        private const string FolderLock = "folder";

        private readonly string directory;
        private readonly string name;

        /// <summary>The window asks for the lock when it saves, and the look for requests in the background.</summary>
        private readonly Lock gate = new();

        /// <summary>The requests that were taken but could not be deleted yet, so that they are not served a second time.</summary>
        private readonly HashSet<string> taken = new(StringComparer.Ordinal);

        /// <summary>Held by the program that starts on this desktop turn to.</summary>
        private FileStream? desktop;

        /// <summary>Held by the program that may write into the folder.</summary>
        private FileStream? folder;

        private SingleInstance(string directory)
        {
            this.directory = directory;

            // A folder can be shared by computers, and by the desktops of a Windows server. Only one program may write into it,
            // but each desktop has its own that answers: nobody would see a window that comes up on another one.
            this.name = "instance-" + string.Concat(Environment.MachineName.Split(Path.GetInvalidFileNameChars()))
                + (OperatingSystem.IsWindows() ? "-" + Process.GetCurrentProcess().SessionId : string.Empty);
        }

        /// <summary>
        /// Gets a value indicating whether the folder is another program's. Without its lock file it is nobody's: it cannot be
        /// written to, or the drive it is on is not there.
        /// </summary>
        public bool IsFolderTaken
        {
            get
            {
                lock (this.gate)
                {
                    return this.folder is null && File.Exists(this.LockPath(FolderLock));
                }
            }
        }

        /// <summary>Gets a value indicating whether this is the program that answers on this desktop.</summary>
        private bool IsOfDesktop
        {
            get
            {
                lock (this.gate)
                {
                    return this.desktop is not null;
                }
            }
        }

        /// <summary>
        /// Gets the instance that may run, or null when another one runs and has taken over <paramref name="files"/>. One that
        /// is just quitting is waited for. When the other one does not react within <paramref name="patience"/>, runs on
        /// another computer, or the folder cannot be written to, this one runs as well, but saves nothing until it can
        /// <see cref="Hold"/> the folder.
        /// </summary>
        public static SingleInstance? Start(string directory, IReadOnlyList<string> files, TimeSpan patience)
        {
            var instance = new SingleInstance(directory);
            string request;
            try
            {
                Directory.CreateDirectory(directory);
                if (instance.TryHold() || instance.IsOfDesktop)
                {
                    instance.WaitForFolder();
                    instance.ForgetRequests(olderThan: patience);
                    return instance;
                }

                if (OperatingSystem.IsWindows())
                {
                    LetOthersComeToFront();
                }

                request = Path.Combine(directory, instance.name + "-" + Guid.NewGuid().ToString("N") + RequestExtension);
                File.WriteAllLines(request + ".tmp", files);
                File.Move(request + ".tmp", request);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return instance;
            }

            for (var waited = Stopwatch.StartNew(); waited.Elapsed < patience; Thread.Sleep(50))
            {
                if (!File.Exists(request))
                {
                    return null;
                }

                if (instance.TryHold() || instance.IsOfDesktop)
                {
                    instance.WaitForFolder();
                    break;
                }
            }

            TryDelete(request);
            return instance;
        }

        /// <summary>
        /// Makes sure that the folder is this program's, which it has to be before anything in it is written. Throws while it is
        /// another one's, or cannot be written to.
        /// </summary>
        public void Hold()
        {
            lock (this.gate)
            {
                if (this.folder is null)
                {
                    // In this order: of two that start together, the second must not find the folder taken and the desktop free.
                    Directory.CreateDirectory(this.directory);
                    this.desktop ??= this.OpenLock(this.name);
                    this.folder = this.OpenLock(FolderLock);
                }
            }
        }

        /// <summary>
        /// Gets what other starts of the program ask for. They wait until it is <see cref="Take">taken</see>, and go on by
        /// themselves when this program ends before that.
        /// </summary>
        public IReadOnlyList<InstanceRequest> FindRequests()
        {
            // The program that did not react may have ended by now. Until then the requests are for that one.
            var requests = new List<InstanceRequest>();
            if (!this.TryHold() && !this.IsOfDesktop)
            {
                return requests;
            }

            foreach (var path in this.RequestFiles())
            {
                if (this.taken.Contains(path))
                {
                    if (TryDelete(path))
                    {
                        this.taken.Remove(path);
                    }

                    continue;
                }

                try
                {
                    requests.Add(new InstanceRequest(path, [.. File.ReadAllLines(path).Where(line => line.Length > 0)]));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // It is still there the next time.
                }
            }

            return requests;
        }

        /// <summary>Lets the other starts know that this program does what they ask for, so that they can end.</summary>
        public void Take(IEnumerable<InstanceRequest> requests)
        {
            foreach (var request in requests)
            {
                if (!TryDelete(request.Path))
                {
                    this.taken.Add(request.Path);
                }
            }
        }

        public void Dispose()
        {
            lock (this.gate)
            {
                this.folder?.Dispose();
                this.folder = null;
                this.desktop?.Dispose();
                this.desktop = null;
            }
        }

        private static bool TryDelete(string path)
        {
            try
            {
                File.Delete(path);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The next start of the program that runs clears it at the latest.
                return false;
            }
        }

        /// <summary>Windows lets only the program the user just used bring a window to the front, unless it passes that on.</summary>
        [SupportedOSPlatform("windows")]
        private static void LetOthersComeToFront() => _ = AllowSetForegroundWindow(-1);

        [DllImport("user32.dll")]
        [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
        [return: MarshalAs(UnmanagedType.Bool)]
        private static extern bool AllowSetForegroundWindow(int processId);

        /// <summary>Gets the requests there are; the length of the id keeps out those of a computer whose name begins alike.</summary>
        private string[] RequestFiles()
        {
            try
            {
                return Directory.GetFiles(this.directory, this.name + "-" + new string('?', 32) + RequestExtension);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // The drive the folder is on is gone, or the folder.
                return [];
            }
        }

        /// <summary>Clears the requests that nobody waits for any more, left by a program that hung and never got to them.</summary>
        private void ForgetRequests(TimeSpan olderThan)
        {
            foreach (var request in this.RequestFiles().Where(r => DateTime.UtcNow - File.GetLastWriteTimeUtc(r) > olderThan))
            {
                TryDelete(request);
            }
        }

        private string LockPath(string name) => Path.Combine(this.directory, name + ".lock");

        private FileStream OpenLock(string name)
        {
            var path = this.LockPath(name);
            if (OperatingSystem.IsWindows())
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
            }

            // Here the file stays: deleting it could take the lock from a program that has just got it.
            try
            {
                return new FileStream(path, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None, 1);
            }
            catch (UnauthorizedAccessException) when (File.Exists(path))
            {
                // It belongs to root when the program once ran with sudo, which it takes to read the memory of a client. A
                // file that can only be read can be locked as well.
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None, 1);
            }
        }

        /// <summary>Waits a moment for the folder: a virus scanner can still have the lock file open of a program that has just ended.</summary>
        private void WaitForFolder()
        {
            for (var waited = Stopwatch.StartNew(); !this.TryHold() && waited.ElapsedMilliseconds < 1000; Thread.Sleep(50))
            {
            }
        }

        private bool TryHold()
        {
            try
            {
                this.Hold();
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Windows says "access denied" for a file that is just being deleted. In a folder that cannot be written to,
                // the request fails next, and the program runs without this.
                return false;
            }
        }
    }
}
