namespace RatioMaster.App.Tests.ViewModels
{
    using System.Collections.Specialized;

    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tracker;

    /// <summary>The commands on the list of torrents, and what the list shows.</summary>
    public sealed class TorrentListTests
    {
        [Fact]
        public Task ATorrentWithAUdpTrackerFirstGetsItsHttpTracker() => UiThread.Run(async () =>
        {
            const string http = "https://tracker.example.org/announce";
            using var app = new TestApp();
            var path = app.WriteTorrent("one.iso", 1000, "udp://tracker.example.org:80/announce", "udp://other.example.org:80", http);

            var dialog = new AddTorrentViewModel(new TorrentSettingsViewModel(ClientProfileCatalog.Load()), app.Files, new TorrentSettings(), startImmediately: false);
            dialog.AddFiles([path]);
            Assert.Equal(http, dialog.TrackerUrl);
            Assert.Null(dialog.TrackerWarning);
            dialog.AddFiles([app.WriteTorrent("two.iso")]);
            Assert.Null(dialog.TrackerWarning);
            dialog.AddCommand.Execute(null);
            Assert.Equal(http, (await dialog.Result)![0].Descriptor.TrackerUrl);

            app.ViewModel.ApplySettings(app.ViewModel.Settings with { AddTorrentsWithoutDialog = true, StartTorrentsImmediately = false });
            await app.ViewModel.AddTorrentsAsync([path], forceDialog: false);
            Assert.Equal(http, Assert.Single(app.ViewModel.Torrents).TrackerUrl);
        });
    }
}
