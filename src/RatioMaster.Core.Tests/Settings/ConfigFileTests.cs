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
            Assert.NotNull(store.LoadError);

            store.Save(new AppSettings());
            Assert.Equal(broken, File.ReadAllText(store.FilePath + ".broken"));
            store.Load();
            Assert.Null(store.LoadError);
        }

        [Fact]
        public async Task AFileAnotherProgramReadsForAMomentIsWaitedFor()
        {
            var store = new SettingsStore(this.Write("settings.json", """{ "theme": "Dark" }"""));
            var lockFile = new FileStream(store.FilePath, FileMode.Open, FileAccess.ReadWrite, FileShare.None);
            var release = Task.Run(
                async () =>
                {
                    await Task.Delay(300);
                    await lockFile.DisposeAsync();
                },
                TestContext.Current.CancellationToken);

            Assert.Equal(AppTheme.Dark, store.Load().Theme);
            Assert.Null(store.LoadError);
            await release;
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

        private string Write(string name, string content)
        {
            var path = Path.Combine(this.directory, name);
            File.WriteAllText(path, content);
            return path;
        }
    }
}
