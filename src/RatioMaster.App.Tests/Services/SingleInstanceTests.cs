namespace RatioMaster.App.Tests.Services
{
    using System.Diagnostics;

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
            Assert.Null(first.TakeRequests());

            var second = Task.Run(() => this.Start(["/a b.torrent", "/\u0431.torrent"]), TestContext.Current.CancellationToken);
            var third = Task.Run(() => this.Start([]), TestContext.Current.CancellationToken);
            var files = new List<string>();
            await WaitUntilAsync(() =>
            {
                files.AddRange(first.TakeRequests() ?? []);
                return second.IsCompleted && third.IsCompleted;
            });

            Assert.Null(await second);
            Assert.Null(await third);
            Assert.Equal(["/a b.torrent", "/\u0431.torrent"], files);
            Assert.Null(first.TakeRequests());
        }

        [Fact]
        public async Task AStartWhileTheProgramQuitsWaitsForItAndGoesOn()
        {
            var first = this.Start([]);
            var second = Task.Run(() => this.Start(["/a.torrent"]), TestContext.Current.CancellationToken);
            await Task.Delay(200, TestContext.Current.CancellationToken);
            Assert.False(second.IsCompleted);

            first!.Dispose();
            using var running = await second;
            Assert.NotNull(running);
            Assert.Null(running.TakeRequests());

            // It holds the folder now.
            Assert.True(await this.IsHeldAsync(running));
        }

        [Fact]
        public void AProgramThatHangsDoesNotKeepAnotherFromStarting()
        {
            using var first = this.Start([]);
            var time = Stopwatch.StartNew();
            using var second = SingleInstance.Start(this.directory, ["/a.torrent"], TimeSpan.FromMilliseconds(300));
            Assert.NotNull(second);
            Assert.True(time.ElapsedMilliseconds >= 250);
            Assert.Null(first!.TakeRequests());
        }

        /// <summary>The first one comes to again, and both would write over each other's settings and torrents.</summary>
        [Fact]
        public void TheSecondProgramSavesNothingUntilTheFirstHasEnded()
        {
            var first = this.Start([]);
            using var second = SingleInstance.Start(this.directory, [], TimeSpan.Zero);
            var store = new SettingsStore(Path.Combine(this.directory, "settings.json")) { BeforeWriting = second!.Hold };

            Assert.Throws<IOException>(() => store.Save(new AppSettings()));
            Assert.Throws<IOException>(() => store.SaveLastSession(new SessionDocument()));
            Assert.Empty(Directory.GetFiles(this.directory, "*.json"));

            first!.Dispose();
            store.Save(new AppSettings());
            store.SaveLastSession(new SessionDocument());
            Assert.Equal(2, Directory.GetFiles(this.directory, "*.json").Length);
            Assert.Throws<IOException>(first.Hold);
        }

        [Fact]
        public async Task TheSecondProgramTakesTheFolderOverWhenTheFirstHasEnded()
        {
            var first = this.Start([]);
            using var second = SingleInstance.Start(this.directory, [], TimeSpan.Zero);
            Assert.Null(second!.TakeRequests());

            first!.Dispose();
            Assert.Null(second.TakeRequests());
            Assert.True(await this.IsHeldAsync(second));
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
            File.SetUnixFileMode(Directory.GetFiles(this.directory, "*.lock").Single(), UnixFileMode.UserRead | UnixFileMode.GroupRead | UnixFileMode.OtherRead);

            using var running = this.Start([]);
            Assert.True(await this.IsHeldAsync(running!));
        }

        [Fact]
        public void OnlyRequestsSomebodyStillWaitsForAreServed()
        {
            var first = this.Start([]);
            var name = Path.GetFileNameWithoutExtension(Directory.GetFiles(this.directory, "*.lock").Single());
            first!.Dispose();
            var old = Path.Combine(this.directory, $"{name}-{Guid.NewGuid():N}.request");
            File.WriteAllText(old, "/old.torrent");
            File.SetLastWriteTimeUtc(old, DateTime.UtcNow.AddMinutes(-1));
            File.WriteAllText(Path.Combine(this.directory, $"{name}-{Guid.NewGuid():N}.request"), "/new.torrent");

            // One of a computer that shares the folder.
            var other = Path.Combine(this.directory, $"{name}-2-{Guid.NewGuid():N}.request");
            File.WriteAllText(other, "/other.torrent");

            using var second = this.Start([]);
            Assert.Equal(["/new.torrent"], second!.TakeRequests());
            Assert.Null(second.TakeRequests());
            Assert.Equal([other], Directory.GetFiles(this.directory, "*.request"));
        }

        [Fact]
        public void AFolderThatCannotBeWrittenToDoesNotKeepTheProgramFromStarting()
        {
            File.WriteAllText(this.directory, "a file where the folder should be");
            using var instance = this.Start([]);
            Assert.NotNull(instance);
        }

        [Fact]
        public void TheCommandLineGivesFullPaths()
        {
            var full = Path.GetFullPath("some.torrent");
            Assert.Equal([full, full], Program.FilesIn(["some.torrent", "--option", string.Empty, full]));
            Assert.Equal(2, Program.FilesIn(["file://", "file:"]).Count);
            Assert.Equal(full.Replace("some", "so me", StringComparison.Ordinal), Assert.Single(Program.FilesIn([new Uri(full).AbsoluteUri.Replace("some", "so%20me", StringComparison.Ordinal)])));
        }

        private static async Task WaitUntilAsync(Func<bool> condition)
        {
            for (var i = 0; !condition(); i++)
            {
                Assert.True(i < 500, "It did not happen in time.");
                await Task.Delay(10, TestContext.Current.CancellationToken);
            }
        }

        private async Task<bool> IsHeldAsync(SingleInstance running)
        {
            var other = Task.Run(() => this.Start([]), TestContext.Current.CancellationToken);
            await WaitUntilAsync(() => running.TakeRequests() is not null);
            return await other is null;
        }

        private SingleInstance? Start(string[] files) => SingleInstance.Start(this.directory, files, TimeSpan.FromMinutes(1));
    }
}
