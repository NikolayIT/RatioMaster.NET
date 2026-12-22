namespace RatioMaster.App.Tests.Services
{
    using System.Diagnostics;
    using System.Runtime.Versioning;

    using RatioMaster.App.Services;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;

    public sealed class SingleInstanceTests : IDisposable
    {
        private readonly string directory = Path.Combine(Directory.CreateTempSubdirectory("rm-instance-").FullName, "config");

        public void Dispose() => Directory.Delete(Path.GetDirectoryName(this.directory)!, recursive: true);

        [Fact]
        public async Task ASecondStartHandsItsFilesOverAndEnds()
        {
            using var first = this.Start([]);
            Assert.NotNull(first);
            Assert.Null(TakeRequests(first));

            var second = Task.Run(() => this.Start(["/a b.torrent", "/\u0431.torrent"]), TestContext.Current.CancellationToken);
            var third = Task.Run(() => this.Start([]), TestContext.Current.CancellationToken);
            var files = new List<string>();
            await WaitUntilAsync(() =>
            {
                files.AddRange(TakeRequests(first) ?? []);
                return second.IsCompleted && third.IsCompleted;
            });

            Assert.Null(await second);
            Assert.Null(await third);
            Assert.Equal(["/a b.torrent", "/\u0431.torrent"], files);
            Assert.Null(TakeRequests(first));
        }

        /// <summary>Deleting a file can fail for a while, when a virus scanner has it open.</summary>
        [Fact]
        public async Task ARequestThatCannotBeDeletedIsServedOnce()
        {
            using var first = this.Start([]);
            var second = Task.Run(() => this.Start(["/a.torrent"]), TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => first!.FindRequests().Count > 0);
            var request = Assert.Single(first!.FindRequests());
            using (this.KeepFromBeingDeleted(request.Path))
            {
                Assert.Equal(["/a.torrent"], TakeRequests(first));
                Assert.Null(TakeRequests(first));
                Assert.True(File.Exists(request.Path));
            }

            Assert.Null(TakeRequests(first));
            Assert.False(File.Exists(request.Path));
            Assert.Null(await second);
        }

        [Fact]
        public async Task AStartWhileTheProgramQuitsWaitsForItAndGoesOn()
        {
            var first = this.Start([]);
            var second = Task.Run(() => this.Start(["/a.torrent"]), TestContext.Current.CancellationToken);

            // It has seen the request, but the user has just chosen Exit.
            await WaitUntilAsync(() => first!.FindRequests().Count > 0);
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.False(second.IsCompleted);

            first!.Dispose();
            using var running = await second;
            Assert.NotNull(running);
            Assert.Null(TakeRequests(running));

            // It holds the folder now.
            Assert.True(await this.IsHeldAsync(running));
            running.Hold();
        }

        [Fact]
        public void AProgramThatHangsDoesNotKeepAnotherFromStarting()
        {
            using var first = this.Start([]);
            var time = Stopwatch.StartNew();
            using var second = SingleInstance.Start(this.directory, ["/a.torrent"], TimeSpan.FromMilliseconds(300));
            Assert.NotNull(second);
            Assert.True(time.ElapsedMilliseconds >= 250);
            Assert.Null(TakeRequests(first!));
        }

        /// <summary>The first one comes to again, and both would write over each other's settings and torrents.</summary>
        [Fact]
        public void TheSecondProgramSavesNothingUntilTheFirstHasEnded()
        {
            var first = this.Start([]);
            using var second = SingleInstance.Start(this.directory, [], TimeSpan.Zero);
            var path = Path.Combine(this.directory, "settings.json");
            var store = new SettingsStore(path) { BeforeWriting = second!.Hold, IsFolderTaken = second.IsFolderTaken };
            store.Load();
            Assert.Null(store.LoadLastSession(out _));

            Assert.Throws<IOException>(() => store.Save(new AppSettings()));
            Assert.Throws<IOException>(() => store.SaveLastSession(new SessionDocument()));
            Assert.Empty(Directory.GetFiles(this.directory, "*.json"));

            // It has the folder from the start, and saves its first torrent now.
            Assert.False(first!.IsFolderTaken);
            var firstStore = new SettingsStore(path) { BeforeWriting = first.Hold };
            firstStore.Load();
            firstStore.LoadLastSession(out _);
            firstStore.SaveLastSession(new SessionDocument { Torrents = [new SessionEntry { Name = "a" }] });
            first.Dispose();
            store.Save(new AppSettings());
            store.SaveLastSession(new SessionDocument());
            Assert.Equal(["last-session.json", "last-session.json.other", "settings.json"], Directory.GetFiles(this.directory, "*.json*").Select(file => Path.GetFileName(file)).Order(StringComparer.Ordinal));
            Assert.Throws<IOException>(first.Hold);
        }

        [Fact]
        public async Task TheSecondProgramTakesTheFolderOverWhenTheFirstHasEnded()
        {
            var first = this.Start([]);
            using var second = SingleInstance.Start(this.directory, [], TimeSpan.Zero);
            Assert.Null(TakeRequests(second!));

            first!.Dispose();
            Assert.Null(TakeRequests(second!));
            Assert.True(await this.IsHeldAsync(second!));
        }

        /// <summary>What a third start asks for would be done by both, or by the one that cannot save it.</summary>
        [Fact]
        public void TheSecondProgramLeavesRequestsToTheFirst()
        {
            using var first = this.Start([]);
            using var second = SingleInstance.Start(this.directory, [], TimeSpan.Zero);
            var name = Path.GetFileNameWithoutExtension(Directory.GetFiles(this.directory, "instance-*.lock").Single());
            File.WriteAllText(Path.Combine(this.directory, $"{name}-{Guid.NewGuid():N}.request"), "/a.torrent");

            Assert.Empty(second!.FindRequests());
            Assert.Equal(["/a.torrent"], TakeRequests(first!));
        }

        /// <summary>The two would write over each other's settings and torrents.</summary>
        [Fact]
        public void AFolderThatAnotherComputerUsesIsNotWrittenTo()
        {
            Directory.CreateDirectory(this.directory);
            using (new FileStream(Path.Combine(this.directory, "folder.lock"), FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None))
            {
                // There is nobody on this one to wait for.
                using var alone = this.Start([]);
                Assert.Throws<IOException>(alone!.Hold);

                using var second = SingleInstance.Start(this.directory, [], TimeSpan.Zero);
                Assert.Empty(second!.FindRequests());
            }

            using var next = this.Start([]);
            next!.Hold();
        }

        /// <summary>The program was started with sudo once, and the file belongs to root since.</summary>
        [Fact]
        public async Task ALockFileThatCanOnlyBeReadIsLockedAllTheSame()
        {
            if (OperatingSystem.IsWindows())
            {
                // The file is gone there when the program ends.
                return;
            }

            this.Start([])!.Dispose();
            var locks = Directory.GetFiles(this.directory, "*.lock");
            Assert.Equal(2, locks.Length);
            foreach (var path in locks)
            {
                File.SetUnixFileMode(path, UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);
            }

            using var running = this.Start([]);
            Assert.True(await this.IsHeldAsync(running!));
            running!.Hold();
        }

        [Fact]
        public void OnlyRequestsSomebodyStillWaitsForAreServed()
        {
            var first = this.Start([]);
            var name = Path.GetFileNameWithoutExtension(Directory.GetFiles(this.directory, "instance-*.lock").Single());
            first!.Dispose();
            var old = Path.Combine(this.directory, $"{name}-{Guid.NewGuid():N}.request");
            File.WriteAllText(old, "/old.torrent");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-1));
            File.WriteAllText(Path.Combine(this.directory, $"{name}-{Guid.NewGuid():N}.request"), "/new.torrent");

            // One of a computer that shares the folder.
            var other = Path.Combine(this.directory, $"{name}-2-{Guid.NewGuid():N}.request");
            File.WriteAllText(other, "/other.torrent");

            using var second = this.Start([]);
            Assert.Equal(["/new.torrent"], TakeRequests(second!));
            Assert.Null(TakeRequests(second!));
            Assert.Equal([other], Directory.GetFiles(this.directory, "*.request"));
        }

        [Fact]
        public void AFolderThatCannotBeWrittenToDoesNotKeepTheProgramFromStarting()
        {
            File.WriteAllText(this.directory, "a file where the folder should be");
            using var instance = this.Start([]);
            Assert.NotNull(instance);
            Assert.False(instance.IsFolderTaken);
        }

        /// <summary>The notice said that a lock file could not be found, which is not what the matter was.</summary>
        [Fact]
        public void AFolderThatCannotBeWrittenToIsReportedAsSuch()
        {
            if (OperatingSystem.IsWindows())
            {
                // What may be done in a folder is set in another way there.
                return;
            }

            Directory.CreateDirectory(this.directory);
            using var protection = new WriteProtection(this.directory);
            using var instance = this.Start([]);
            Assert.Throws<UnauthorizedAccessException>(instance!.Hold);
        }

        [Fact]
        public void TheCommandLineGivesFullPaths()
        {
            var full = Path.GetFullPath("some.torrent");
            Assert.Equal([full, full], Program.FilesIn(["some.torrent", "--option", string.Empty, full]));
            Assert.Equal(2, Program.FilesIn(["file://", "file:"]).Count);
            Assert.Equal(full.Replace("some", "so me", StringComparison.Ordinal), Assert.Single(Program.FilesIn([new Uri(full).AbsoluteUri.Replace("some", "so%20me", StringComparison.Ordinal)])));
        }

        /// <summary>Takes what there is as the application does; null when there is nothing.</summary>
        private static List<string>? TakeRequests(SingleInstance instance)
        {
            var requests = instance.FindRequests();
            instance.Take(requests);
            return requests.Count == 0 ? null : [.. requests.SelectMany(request => request.Files)];
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (var i = 0; !condition(); i++)
            {
                Assert.True(i < 6000, "It did not happen in time.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }

        private async Task<bool> IsHeldAsync(SingleInstance running)
        {
            var other = Task.Run(() => this.Start([]), TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => TakeRequests(running) is not null);
            return await other is null;
        }

        private IDisposable KeepFromBeingDeleted(string path)
        {
            if (OperatingSystem.IsWindows())
            {
                return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            }

            // There an open file can be deleted, but not one in a folder that cannot be written to.
            return new WriteProtection(this.directory);
        }

        private SingleInstance? Start(string[] files) => SingleInstance.Start(this.directory, files, TimeSpan.FromMinutes(1));

        [UnsupportedOSPlatform("windows")]
        private sealed class WriteProtection : IDisposable
        {
            private readonly string folder;
            private readonly UnixFileMode mode;

            public WriteProtection(string folder)
            {
                this.folder = folder;
                this.mode = File.GetUnixFileMode(folder);
                File.SetUnixFileMode(folder, UnixFileMode.UserRead | UnixFileMode.UserExecute);
            }

            public void Dispose() => File.SetUnixFileMode(this.folder, this.mode);
        }
    }
}
