namespace RatioMaster.Core.Tests.Settings
{
    using System.Text.Json;

    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;

    /// <summary>What becomes of the settings and the session when their files are damaged, locked or edited by hand.</summary>
    public sealed class ConfigFileTests : IDisposable
    {
        private readonly string directory = Directory.CreateTempSubdirectory("rm-config-").FullName;

        public void Dispose() => Directory.Delete(this.directory, recursive: true);

        [Fact]
        public void ANullInTheSettingsLeavesTheDefaultAndKeepsTheRest()
        {
            const string json = """
                {
                  "theme": "Dark", "window": null, "columns": [null, { "name": null }, { "name": "Ratio", "width": 70 }], "clientPorts": null,
                  "defaultTorrentSettings": { "clientName": null, "stop": null, "proxy": { "type": "Socks5", "host": null }, "uploadRateBytes": 2048 }
                }
                """;
            var store = new SettingsStore(this.Write("settings.json", json));

            var settings = store.Load();

            Assert.Null(store.LoadError);
            Assert.Equal(AppTheme.Dark, settings.Theme);
            Assert.Equal(new WindowPlacement(), settings.Window);
            Assert.Equal("Ratio", Assert.Single(settings.Columns).Name);
            Assert.Empty(settings.ClientPorts);
            Assert.Equal(TorrentSettings.DefaultClientName, settings.DefaultTorrentSettings.ClientName);
            Assert.Equal(StopCondition.Never, settings.DefaultTorrentSettings.Stop);
            Assert.Equal(string.Empty, settings.DefaultTorrentSettings.Proxy.Host);
            Assert.Equal(2048, settings.DefaultTorrentSettings.UploadRateBytes);
        }

        [Fact]
        public void AListOfColumnsThatIsNullIsAnEmptyOne()
        {
            var store = new SettingsStore(this.Write("settings.json", """{ "columns": null, "use24HourTime": true }"""));
            Assert.Empty(store.Load().Columns);
            Assert.True(store.Load().Use24HourTime);
        }

        [Fact]
        public void SettingsThatCannotBeReadAreKeptAside()
        {
            const string broken = """{ "theme": "Dark", "use24HourTime": true """;
            var store = new SettingsStore(this.Write("settings.json", broken));

            Assert.Equal(AppTheme.System, store.Load().Theme);
            Assert.Equal(store.FilePath + ".broken", store.LoadError?.Copy);

            store.Save(new AppSettings());
            Assert.Equal(broken, File.ReadAllText(store.FilePath + ".broken"));
            store.Load();
            Assert.Null(store.LoadError);
        }

        /// <summary>The folder of the copy may be full, or a copy from earlier write-protected.</summary>
        [Fact]
        public void WhatCannotBeReadAndNotCopiedEitherIsNotWrittenOver()
        {
            const string broken = """{ "theme": "Dark", """;
            var store = new SettingsStore(this.Write("settings.json", broken));
            this.Write(AppPaths.LastSessionFileName, broken);
            var inTheWay = Directory.CreateDirectory(store.FilePath + ".broken");
            Directory.CreateDirectory(Path.Combine(this.directory, AppPaths.LastSessionFileName + ".broken"));

            store.Load();
            Assert.NotNull(store.LoadError);
            Assert.Null(store.LoadError.Copy);
            Assert.Null(store.LoadLastSession(out var problem));
            Assert.Null(problem?.Copy);

            // Which of the two it is depends on the system.
            Assert.NotNull(Record.Exception(() => store.Save(new AppSettings())));
            Assert.NotNull(Record.Exception(() => store.SaveLastSession(new SessionDocument())));
            Assert.Equal(broken, File.ReadAllText(store.FilePath));

            inTheWay.Delete();
            store.Save(new AppSettings { Theme = AppTheme.Light });
            Assert.Equal(broken, File.ReadAllText(store.FilePath + ".broken"));
            Assert.Equal(AppTheme.Light, store.Load().Theme);
        }

        /// <summary>
        /// The configuration can be on a USB stick. When the program starts without it, it has the default settings and no
        /// torrents, which must not replace what is on the stick once it is there.
        /// </summary>
        [Fact]
        public void FilesThatAppearWhileTheProgramRunsAreLeftAlone()
        {
            var store = new SettingsStore(Path.Combine(this.directory, "settings.json"));
            store.Load();
            Assert.Null(store.LoadLastSession(out _));
            this.Write("settings.json", """{ "theme": "Dark" }""");
            this.Write(AppPaths.LastSessionFileName, """{ "torrents": [{ "name": "a" }] }""");

            Assert.Throws<IOException>(() => store.Save(new AppSettings()));
            Assert.Throws<IOException>(() => store.SaveLastSession(new SessionDocument()));

            Assert.Equal(AppTheme.Dark, store.Load().Theme);
            Assert.Equal("a", Assert.Single(store.LoadLastSession(out _)!.Torrents).Name);
            store.Save(new AppSettings());
            store.SaveLastSession(new SessionDocument());
            Assert.Equal(AppTheme.System, store.Load().Theme);
        }

        [Fact]
        public void AFileThatCouldNotBeCopiedAndWasMovedAwayIsWrittenAnew()
        {
            var store = new SettingsStore(this.Write("settings.json", "{"));
            Directory.CreateDirectory(store.FilePath + ".broken");
            store.Load();
            Assert.NotNull(store.LoadError);

            File.Delete(store.FilePath);
            store.Save(new AppSettings { Theme = AppTheme.Dark });

            Assert.Equal(AppTheme.Dark, store.Load().Theme);
        }

        /// <summary>
        /// A copy of the program that does not react lets another one start. When it comes to again, it saves what it has, and
        /// the other one writes over that as soon as it is alone.
        /// </summary>
        [Fact]
        public void WhatAnotherCopyHasWrittenMeanwhileIsKept()
        {
            var first = new SettingsStore(this.Write("settings.json", "{}"));
            first.Load();
            first.SaveLastSession(new SessionDocument { Torrents = [new SessionEntry { Name = "a" }] });
            var second = new SettingsStore(first.FilePath);
            second.Load();
            second.LoadLastSession(out _);

            first.Save(new AppSettings { Theme = AppTheme.Dark });
            first.SaveLastSession(new SessionDocument { Torrents = [new SessionEntry { Name = "a" }, new SessionEntry { Name = "b" }] });
            for (var i = 0; i < 2; i++)
            {
                second.Save(new AppSettings { Use24HourTime = true });
                second.SaveLastSession(new SessionDocument());
            }

            var session = Path.Combine(this.directory, AppPaths.LastSessionFileName);
            Assert.Empty(SessionFile.Load(session).Torrents);
            Assert.Equal(["a", "b"], SessionFile.Load(session + ".other").Torrents.Select(t => t.Name));
            Assert.Equal(AppTheme.Dark, new SettingsStore(first.FilePath + ".other").Load().Theme);
            Assert.True(second.Load().Use24HourTime);
        }

        /// <summary>Two computers begin with an empty folder, and the first one to save ends before the other.</summary>
        [Fact]
        public void FilesOfTheCopyThatHadTheFolderAreTakenOver()
        {
            var path = Path.Combine(this.directory, "settings.json");
            var second = new SettingsStore(path) { IsFolderTaken = true };
            second.Load();
            Assert.Null(second.LoadLastSession(out var problem));
            Assert.Null(problem);

            var first = new SettingsStore(path);
            first.Load();
            first.Save(new AppSettings { Theme = AppTheme.Dark });
            first.SaveLastSession(new SessionDocument { Torrents = [new SessionEntry { Name = "a" }] });
            second.Save(new AppSettings { Use24HourTime = true });
            second.SaveLastSession(new SessionDocument { Torrents = [new SessionEntry { Name = "b" }] });

            var session = Path.Combine(this.directory, AppPaths.LastSessionFileName);
            Assert.Equal("b", Assert.Single(SessionFile.Load(session).Torrents).Name);
            Assert.Equal("a", Assert.Single(SessionFile.Load(session + ".other").Torrents).Name);
            Assert.True(second.Load().Use24HourTime);
            Assert.Equal(AppTheme.Dark, new SettingsStore(path + ".other").Load().Theme);
        }

        /// <summary>A program that has a file open for writing lets Windows copy it, but not this program read it.</summary>
        [Fact]
        public void WhatIsWrittenAfterAFileCouldOnlyBeCopiedIsKept()
        {
            var store = new SettingsStore(this.Write("settings.json", """{ "theme": "Dark" }"""));
            using (new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite))
            {
                store.Load();
                Assert.Equal(OperatingSystem.IsWindows() ? store.FilePath + ".broken" : null, store.LoadError?.Copy);
            }

            this.Write("settings.json", """{ "theme": "Light" }""");
            store.Save(new AppSettings { Use24HourTime = true });

            Assert.True(store.Load().Use24HourTime);
            Assert.Equal(AppTheme.Light, new SettingsStore(store.FilePath + ".other").Load().Theme);
        }

        [Fact]
        public void ACopyWithSomethingElseInItIsNotReplaced()
        {
            var path = this.Write("settings.json", "one");
            Assert.Equal(path + ".broken", ConfigFile.SetAside(path));
            Assert.Equal(path + ".broken", ConfigFile.SetAside(path));

            this.Write("settings.json", "two");
            Assert.Equal(path + ".broken2", ConfigFile.SetAside(path));
            Assert.Equal(["one", "two"], new[] { ".broken", ".broken2" }.Select(extension => File.ReadAllText(path + extension)));
        }

        [Fact]
        public void TheTenNewestCopiesAreKept()
        {
            var path = Path.Combine(this.directory, "settings.json");
            for (var i = 10; i < 35; i++)
            {
                this.Write("settings.json", $"{i}");
                File.SetLastWriteTimeUtc(path, new DateTime(2026, 12, i - 9, 0, 0, 0, DateTimeKind.Utc));
                Assert.Equal($"{i}", File.ReadAllText(ConfigFile.SetAside(path)));
            }

            var copies = Directory.GetFiles(this.directory, "settings.json.broken*").Select(File.ReadAllText).Order(StringComparer.Ordinal);
            Assert.Equal(Enumerable.Range(25, 10).Select(i => $"{i}"), copies);
        }

        [Fact]
        public async Task AFileAnotherProgramReadsForAMomentIsWaitedFor()
        {
            var store = new SettingsStore(this.Write("settings.json", """{ "theme": "Dark" }"""));
            var release = CloseSoonAsync(new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None));

            Assert.Equal(AppTheme.Dark, store.Load().Theme);
            Assert.Null(store.LoadError);
            await release;
        }

        [Fact]
        public async Task AFileAnotherProgramReadsForAMomentIsStillWritten()
        {
            var store = new SettingsStore(this.Write("settings.json", "{}"));
            var release = CloseSoonAsync(new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.Read));

            store.Save(new AppSettings { Theme = AppTheme.Dark });

            await release;
            Assert.Equal(AppTheme.Dark, store.Load().Theme);
            Assert.Equal([store.FilePath], Directory.GetFiles(this.directory));
        }

        /// <summary>First a virus scanner reads the file, and then a synchronization client puts another one there.</summary>
        [Fact]
        public async Task WhatIsWrittenWhileTheFileCannotBeReplacedIsKept()
        {
            Assert.SkipUnless(OperatingSystem.IsWindows(), "Elsewhere a file that is open can be replaced.");

            // On a busy computer all attempts can be over before the other program gets to write.
            for (var round = 1; !await this.IsKeptAsync($"settings{round}.json"); round++)
            {
                Assert.True(round < 20, "No attempt has looked at the file again.");
            }
        }

        [Fact]
        public void ANullInASessionLeavesTheDefaultAndKeepsTheRest()
        {
            var session = SessionFile.Parse("""{ "torrents": [null, { "name": null, "torrentPath": "a.torrent", "settings": null }, { "name": "b", "settings": { "proxy": null } }] }""");

            Assert.Equal(2, session.Torrents.Count);
            Assert.Equal(string.Empty, session.Torrents[0].Name);
            Assert.Equal(new TorrentSettings(), session.Torrents[0].Settings);
            Assert.True(session.Torrents[1].Settings.Proxy.IsDirect);
            Assert.Empty(SessionFile.Parse("""{ "torrents": null }""").Torrents);
            Assert.Throws<JsonException>(() => SessionFile.Parse("""{ "torrents": """));
        }

        private static async Task WaitForAsync(string path)
        {
            for (var time = System.Diagnostics.Stopwatch.StartNew(); !File.Exists(path); await Task.Delay(5).ConfigureAwait(false))
            {
                Assert.True(time.Elapsed < TimeSpan.FromMinutes(1), path);
            }
        }

        private static async Task CloseSoonAsync(FileStream file)
        {
            await Task.Delay(200).ConfigureAwait(false);
            await file.DisposeAsync().ConfigureAwait(false);
        }

        /// <summary>Writes a file while the program tries in vain to replace it, and tells whether that was noticed.</summary>
        private async Task<bool> IsKeptAsync(string name)
        {
            var settings = new AppSettings { Use24HourTime = true };
            var store = new SettingsStore(this.Write(name, "{}"));
            store.Load();
            var copy = store.FilePath + ".other";
            bool isKept;
            await using (new FileStream(store.FilePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                var saving = Task.Run(() => Record.Exception(() => store.Save(settings)), TestContext.Current.CancellationToken);
                await WaitForAsync(store.FilePath + ".tmp");
                using (var file = File.OpenHandle(store.FilePath, FileMode.Open, FileAccess.Write, FileShare.ReadWrite))
                {
                    // At once, so that no attempt sees half of it.
                    RandomAccess.Write(file, """{ "theme": "Dark" }"""u8, 0);
                }

                Assert.NotNull(await saving);
                isKept = File.Exists(copy);
            }

            store.Save(settings);
            Assert.True(store.Load().Use24HourTime);
            Assert.Equal(AppTheme.Dark, new SettingsStore(copy).Load().Theme);
            Assert.False(File.Exists(copy + "2"));
            return isKept;
        }

        private string Write(string name, string content)
        {
            var path = Path.Combine(this.directory, name);
            File.WriteAllText(path, content);
            return path;
        }
    }
}
