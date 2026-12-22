namespace RatioMaster.App.Tests.ViewModels
{
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.Core.Sessions;

    /// <summary>What happens to the torrents between two runs of the program, and in session files.</summary>
    public sealed class SessionTests
    {
        [Fact]
        public Task ALastSessionThatCannotBeReadIsKeptAside() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            const string broken = """{ "torrents": [ """;
            File.WriteAllText(app.LastSessionFile, broken);

            await app.ViewModel.InitializeAsync();
            Assert.EndsWith("The file is kept as last-session.json.broken.", Assert.Single(app.Notifications.Warnings), StringComparison.Ordinal);

            await app.AddAsync("one.iso");
            Assert.Equal(broken, File.ReadAllText(app.LastSessionFile + ".broken"));
            Assert.Single(SessionFile.Load(app.LastSessionFile).Torrents);
        });

        [Fact]
        public Task SettingsThatCannotBeReadAreReported() => UiThread.Run(async () =>
        {
            using var app = new TestApp();
            File.WriteAllText(app.Store.FilePath, "{ nonsense");

            await app.Restart().InitializeAsync();

            var warning = Assert.Single(app.Notifications.Warnings);
            Assert.StartsWith("Could not read the settings: ", warning, StringComparison.Ordinal);
            Assert.EndsWith("The file is kept as settings.json.broken.", warning, StringComparison.Ordinal);
        });
    }
}
