namespace RatioMaster.App.Tests.ViewModels
{
    using System.Globalization;

    using RatioMaster.App.Converters;
    using RatioMaster.App.ViewModels;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.MemoryScan;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Fakes;

    public sealed class TorrentSettingsViewModelTests
    {
        [Fact]
        public void ClearingABaseSpeedPreventsSavingUntilCorrected()
        {
            var editor = CreateEditor();
            Assert.True(editor.IsValid);

            editor.UploadKb = null;
            Assert.False(editor.IsValid);
            Assert.Equal("Upload (kB/s): enter a value.", editor.ValidationMessage);

            editor.UploadKb = 0m;
            Assert.True(editor.IsValid);
            Assert.Null(editor.ValidationMessage);
        }

        [Fact]
        public void ClearingAnEnabledRandomRangePreventsSaving()
        {
            var editor = CreateEditor();
            editor.NextUpdateRandomUpload = true;
            editor.NextUpdateUploadMinKb = null;

            Assert.False(editor.IsValid);

            editor.NextUpdateUploadMinKb = 10m;
            Assert.True(editor.IsValid);
        }

        [Fact]
        public void ReversedRangeIsRejectedButIgnoredWhenDisabled()
        {
            var editor = CreateEditor();
            editor.NextUpdateRandomDownload = true;
            editor.NextUpdateDownloadMinKb = 70m;
            editor.NextUpdateDownloadMaxKb = 60m;

            Assert.False(editor.IsValid);
            Assert.Equal("Download: the minimum is higher than the maximum.", editor.ValidationMessage);

            editor.NextUpdateRandomDownload = false;
            Assert.True(editor.IsValid);
        }

        [Fact]
        public void ChangedValuesAreSerializedWithoutLosingPrecision()
        {
            var editor = CreateEditor();
            editor.UploadKb = 12.5m;
            editor.DownloadKb = 3.25m;
            editor.NextUpdateRandomUpload = true;
            editor.NextUpdateUploadMinKb = 15m;
            editor.NextUpdateUploadMaxKb = 30m;

            var settings = editor.ToSettings();

            Assert.Equal(12800, settings.UploadRateBytes);
            Assert.Equal(3328, settings.DownloadRateBytes);
            Assert.Equal(15, settings.NextUpdateUploadMinKb);
            Assert.Equal(30, settings.NextUpdateUploadMaxKb);
        }

        [Fact]
        public void ModelDoesNotOverflowWhenADisabledRangeContainsAnOutOfRangeValue()
        {
            var editor = CreateEditor();
            editor.UploadRandomEnabled = false;
            editor.UploadRandomMaxKb = decimal.MaxValue;

            Assert.True(editor.IsValid);
            Assert.Equal(int.MaxValue, editor.ToSettings().UploadRandomMaxKb);
        }

        [Fact]
        public void RangeValidationRaisesPropertyChangeNotifications()
        {
            var editor = CreateEditor();
            var raised = 0;
            editor.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(TorrentSettingsViewModel.IsValid))
                {
                    raised++;
                }
            };

            editor.UploadRandomMaxKb = 0m;
            Assert.False(editor.IsValid);

            editor.UploadRandomMaxKb = 10m;
            Assert.True(editor.IsValid);
            Assert.Equal(2, raised);
        }

        [Fact]
        public void EveryEmptyBoxThatMattersIsNamed()
        {
            AssertMissing("Download (kB/s)", e => e.DownloadKb = null);
            AssertMissing("Upload (kB/s) + random", e => e.UploadRandomMinKb = null);
            AssertMissing("Download (kB/s) + random", e => e.DownloadRandomMaxKb = null);
            AssertMissing("Finished (%)", e => e.FinishedPercent = null);
            AssertMissing("Update interval (s)", e => e.IntervalSeconds = null);
            AssertMissing("Stop", e =>
            {
                e.StopType = StopConditionType.AfterSeconds;
                e.StopValue = null;
            });
            AssertMissing("Proxy – Host", e => e.ProxyType = ProxyType.Socks5);
            AssertMissing("Proxy – Port", e =>
            {
                e.ProxyType = ProxyType.Socks5;
                e.ProxyHost = "proxy.example.com";
            });

            static void AssertMissing(string label, Action<TorrentSettingsViewModel> change)
            {
                var editor = CreateEditor();
                change(editor);
                Assert.Equal($"{label}: enter a value.", editor.ValidationMessage);
                Assert.False(editor.IsValid);
            }
        }

        [Theory]
        [InlineData(StopConditionType.Never, true)]
        [InlineData(StopConditionType.AfterSeconds, false)]
        [InlineData(StopConditionType.SeedersBelow, true)]
        [InlineData(StopConditionType.LeechersBelow, true)]
        [InlineData(StopConditionType.UploadedAboveMb, false)]
        [InlineData(StopConditionType.DownloadedAboveMb, false)]
        [InlineData(StopConditionType.UploadDownloadRatioAtLeast, false)]
        [InlineData(StopConditionType.LeecherSeederRatioBelow, true)]
        public void ATargetOfZeroIsNoTarget(StopConditionType type, bool isValid)
        {
            var editor = CreateEditor();
            editor.StopType = type;
            Assert.True(editor.IsValid);

            editor.StopValue = 0;
            Assert.Equal(isValid ? null : "Stop: enter a value.", editor.ValidationMessage);
        }

        [Fact]
        public void WhatIsSwitchedOffMayBeEmpty()
        {
            var editor = CreateEditor();
            editor.UploadRandomEnabled = false;
            editor.UploadRandomMinKb = null;
            editor.DownloadRandomEnabled = false;
            editor.DownloadRandomMaxKb = null;
            editor.NextUpdateUploadMinKb = null;
            editor.NextUpdateDownloadMaxKb = null;
            editor.StopValue = null;
            editor.ProxyPort = null;
            editor.Port = null;
            editor.NumWant = null;

            Assert.True(editor.IsValid);
            var settings = editor.ToSettings();
            Assert.Equal(0, settings.UploadRandomMinKb);
            Assert.Null(settings.CustomPort);
            Assert.Null(settings.CustomNumWant);
        }

        [Fact]
        public void SettingsComeBackAsTheyWere()
        {
            var settings = new TorrentSettings
            {
                ClientName = "Deluge 2.2.0",
                IdentityMode = IdentityMode.Custom,
                CustomPeerId = "-DE2200-abcdefghijkl",
                CustomKey = "1A2B3C4D",
                CustomPort = "51413",
                CustomNumWant = "80",
                UploadRateBytes = 1537,
                DownloadRateBytes = 0,
                UploadRandomEnabled = false,
                UploadRandomMinKb = -5,
                UploadRandomMaxKb = 5,
                DownloadRandomEnabled = false,
                DownloadRandomMinKb = 2,
                DownloadRandomMaxKb = 3,
                NextUpdateRandomUpload = true,
                NextUpdateUploadMinKb = 0,
                NextUpdateUploadMaxKb = 1000,
                NextUpdateRandomDownload = true,
                NextUpdateDownloadMinKb = 7,
                NextUpdateDownloadMaxKb = 7,
                FinishedPercent = 33.33,
                IntervalSeconds = 900,
                Stop = new StopCondition { Type = StopConditionType.UploadDownloadRatioAtLeast, Value = 1.75 },
                IgnoreFailureReason = true,
                StopUploadWhenNoLeechers = false,
                RequestScrape = false,
                UseTcpListener = false,
                EnableLog = false,
                IgnoreCertificateErrors = true,
                Proxy = new ProxySettings { Type = ProxyType.Socks5, Host = "proxy.example.com", Port = 1080, Username = "user", Password = "secret" },
            };

            var editor = CreateEditor();
            editor.LoadFrom(settings);

            Assert.True(editor.IsValid);
            Assert.Equal(settings, editor.ToSettings());
            Assert.Equal(new TorrentSettings(), CreateEditor(new TorrentSettings()).ToSettings());
        }

        /// <summary>In a user's clients.json the name can be anything; an unknown one would announce as the default client.</summary>
        [Fact]
        public void AClientKeepsItsNameWhateverItsFamilyAndVersionAre()
        {
            var catalog = ClientProfileCatalog.Parse("""
                {
                  "clients": [
                    {
                      "name": "uTorrent 3.6.0", "family": "uTorrent", "version": "mine", "httpProtocol": "HTTP/1.1", "key": { "type": "hex", "length": 8 },
                      "peerId": { "prefix": "-XX0000-", "type": "random", "length": 12 }, "headers": ["Host: {host}"], "query": "info_hash={infohash}"
                    }
                  ]
                }
                """);

            var editor = new TorrentSettingsViewModel(catalog, settings: new TorrentSettings { ClientName = "uTorrent 3.6.0" });

            Assert.Equal("mine", editor.ClientVersion);
            Assert.Equal("uTorrent 3.6.0", editor.ClientName);
            Assert.Equal("uTorrent 3.6.0", editor.ToSettings().ClientName);
        }

        [Theory]
        [InlineData(99.99)]
        [InlineData(99.99999999999999)]
        [InlineData(0.29)]
        [InlineData(1e-9)]
        [InlineData(100)]
        public void FinishedIsNotRounded(double percent)
        {
            var editor = CreateEditor(new TorrentSettings { FinishedPercent = percent });
            Assert.Equal(percent, editor.ToSettings().FinishedPercent);
        }

        [Fact]
        public void WhatAnOldSessionMayHaveIsPutRight()
        {
            var editor = CreateEditor(new TorrentSettings
            {
                UploadRateBytes = -1024,
                DownloadRateBytes = long.MaxValue,
                UploadRandomMinKb = 10,
                UploadRandomMaxKb = -10,
                NextUpdateRandomUpload = true,
                NextUpdateUploadMinKb = 50,
                NextUpdateUploadMaxKb = -3,
                FinishedPercent = double.NaN,
                IntervalSeconds = 5,
                Stop = new StopCondition { Type = StopConditionType.UploadedAboveMb, Value = double.PositiveInfinity },
                IdentityMode = IdentityMode.Custom,
                CustomPort = "99999",
                CustomNumWant = "many",
                Proxy = new ProxySettings { Type = ProxyType.None, Port = -1 },
            });

            Assert.True(editor.IsValid, editor.ValidationMessage);
            Assert.Equal(0, editor.UploadKb);
            Assert.Equal(TorrentSettingsViewModel.MaxNumber, editor.DownloadKb);
            Assert.Equal((-10m, 10m), (editor.UploadRandomMinKb, editor.UploadRandomMaxKb));
            Assert.Equal((0m, 50m), (editor.NextUpdateUploadMinKb, editor.NextUpdateUploadMaxKb));
            Assert.Equal(0, editor.FinishedPercent);
            Assert.Equal(60, editor.IntervalSeconds);
            Assert.Equal(TorrentSettingsViewModel.MaxNumber, editor.StopValue);
            Assert.Null(editor.Port);
            Assert.Null(editor.NumWant);
            Assert.Null(editor.ProxyPort);
        }

        [Fact]
        public void TheEmptyPeersWantedBoxShowsTheClientsOwnNumber()
        {
            var editor = CreateEditor(new TorrentSettings { ClientName = "qBittorrent 5.2.4" });
            Assert.Null(editor.NumWant);
            var first = editor.DefaultNumWant;

            var catalog = ClientProfileCatalog.Load();
            var other = catalog.Profiles.First(p => p.Query.Contains("{numwant}", StringComparison.Ordinal) && p.DefaultNumWant.ToString(CultureInfo.InvariantCulture) != first && p.Family != editor.ClientFamily);
            var raised = false;
            editor.PropertyChanged += (_, args) => raised |= args.PropertyName == nameof(TorrentSettingsViewModel.DefaultNumWant);
            editor.ClientFamily = other.Family;
            editor.ClientVersion = other.Version;

            Assert.True(raised);
            Assert.Equal(other.DefaultNumWant.ToString(CultureInfo.InvariantCulture), editor.DefaultNumWant);

            // Vuze asks for fewer once it seeds.
            editor.LoadFrom(new TorrentSettings { ClientName = "Vuze 5.7.6.0" });
            Assert.Equal("75", editor.DefaultNumWant);
            raised = false;
            editor.FinishedPercent = 100;
            Assert.True(raised);
            Assert.Equal("37", editor.DefaultNumWant);

            // rTorrent does not say how many it wants.
            editor.ClientFamily = "rTorrent";
            Assert.Equal(string.Empty, editor.DefaultNumWant);
            editor.LoadFrom(new TorrentSettings { ClientName = other.Name });
            Assert.Null(editor.NumWant);
        }

        [Fact]
        public void APeerIdOfTheWrongLengthIsWarnedAbout()
        {
            var editor = CreateEditor();
            editor.PeerId = "-qB5240-";
            Assert.Null(editor.PeerIdWarning);

            editor.UseAutomaticIdentity = false;
            Assert.Equal("A peer ID is 20 bytes long; this one is 8. Trackers refuse it.", editor.PeerIdWarning);
            Assert.True(editor.IsValid);

            editor.PeerId = "%2dqB5240%2dabcdefghijkl";
            Assert.Null(editor.PeerIdWarning);

            editor.PeerId = string.Empty;
            Assert.Null(editor.PeerIdWarning);
        }

        [Theory]
        [InlineData(1)]
        [InlineData(1023)]
        [InlineData(1025)]
        [InlineData(123_456_789)]
        public void ASpeedIsTheSameAfterItsTextWasTypedInAgain(long bytes)
        {
            var editor = CreateEditor(new TorrentSettings { UploadRateBytes = bytes, DownloadRateBytes = bytes });
            Assert.True(NumberText.TryParse(NumberText.Format(editor.UploadKb!.Value), out var typed));

            editor.UploadKb = editor.DownloadKb = typed;

            Assert.Equal(bytes, editor.ToSettings().UploadRateBytes);
            Assert.Equal(bytes, editor.ToSettings().DownloadRateBytes);
        }

        [Fact]
        public void TheIdentityCannotBeChangedWhileTheTorrentRuns()
        {
            var editor = CreateEditor(new TorrentSettings { IdentityMode = IdentityMode.Custom });
            Assert.True(editor.CanEditIdentity);
            Assert.True(editor.CanRegenerateIdentity);

            editor.IsRunning = true;
            Assert.False(editor.CanEditIdentity);
            Assert.False(editor.CanRegenerateIdentity);
        }

        [Fact]
        public async Task RegenerateGivesTheValuesOfTheClientThatIsShown()
        {
            var scanner = new FakeProcessMemoryScanner([], canOpen: false);
            var catalog = ClientProfileCatalog.Load();
            var factory = new TorrentSessionFactory(catalog, new FakeTrackerClient(), new ClientValueScanner(scanner), new FakeLocalIpProvider(), new DeterministicRandomSource(1));
            var editor = new TorrentSettingsViewModel(catalog, factory) { ClientFamily = "uTorrent" };
            await editor.RegenerateIdentityCommand.ExecuteAsync(null);
            Assert.StartsWith("-UT", editor.PeerId, StringComparison.Ordinal);

            // Another client is picked while the memory of the first one is searched, which can take seconds.
            scanner.Opening = () => editor.ClientFamily = "qBittorrent";
            await editor.RegenerateIdentityCommand.ExecuteAsync(null);
            Assert.StartsWith("-qB", editor.PeerId, StringComparison.Ordinal);
        }

        [Fact]
        public async Task AClientThatIsNotThereIsKeptUntilAnotherOneIsPicked()
        {
            var catalog = ClientProfileCatalog.Load();
            var scanner = new ClientValueScanner(new FakeProcessMemoryScanner([], canOpen: false));
            var factory = new TorrentSessionFactory(catalog, new FakeTrackerClient(), scanner, new FakeLocalIpProvider(), new DeterministicRandomSource(1));
            var editor = new TorrentSettingsViewModel(catalog, factory, new TorrentSettings { ClientName = "My client 1.0" });

            Assert.Equal(("qBittorrent", "5.2.4", "qBittorrent 5.2.4"), (editor.ClientFamily, editor.ClientVersion, editor.ClientName));
            Assert.Equal("My client 1.0", editor.ToSettings().ClientName);

            // The values are those of the client in its place.
            await editor.RegenerateIdentityCommand.ExecuteAsync(null).WaitAsync(TimeSpan.FromMinutes(1), TestContext.Current.CancellationToken);
            Assert.StartsWith("-qB5240-", editor.PeerId, StringComparison.Ordinal);
            Assert.Equal("My client 1.0", editor.ToSettings().ClientName);

            editor.ClientVersion = editor.Versions[^1];
            Assert.Equal(editor.ClientName, editor.ToSettings().ClientName);

            editor.LoadFrom(new TorrentSettings { ClientName = "My client 1.0" });
            Assert.Equal("My client 1.0", editor.ToSettings().ClientName);
            editor.ClientFamily = "Transmission";
            Assert.Equal("Transmission 3.00", editor.ToSettings().ClientName);

            editor.LoadFrom(new TorrentSettings { ClientName = "Vuze 5.7.6.0" });
            Assert.Equal("Vuze 5.7.6.0", editor.ToSettings().ClientName);
        }

        [Fact]
        public async Task RegenerateSaysWhyNothingWasCopied()
        {
            Assert.Equal(
                "Generated random values. No uTorrent process found. Make sure the torrent client is running.",
                await RegenerateAsync(new FakeProcessMemoryScanner([], canOpen: false)));
            Assert.Equal(
                "Generated random values. Search failed. Make sure uTorrent 3.6.0 is running with at least one active torrent.",
                await RegenerateAsync(new FakeProcessMemoryScanner(new byte[100])));

            // Whether it runs is not known on macOS, and is of no use for most clients.
            Assert.Equal("Generated random values.", await RegenerateAsync(NullProcessMemoryScanner.Instance));
            Assert.Equal("Generated random values.", await RegenerateAsync(new FakeProcessMemoryScanner([], canOpen: false), "qBittorrent 5.2.4"));

            static async Task<string> RegenerateAsync(IProcessMemoryScanner memory, string client = "uTorrent 3.6.0")
            {
                var catalog = ClientProfileCatalog.Load();
                var factory = new TorrentSessionFactory(catalog, new FakeTrackerClient(), new ClientValueScanner(memory), new FakeLocalIpProvider(), new DeterministicRandomSource(1));
                var editor = new TorrentSettingsViewModel(catalog, factory, new TorrentSettings { ClientName = client });
                await editor.RegenerateIdentityCommand.ExecuteAsync(null);
                return editor.IdentityStatus;
            }
        }

        [Fact]
        public async Task AnIdentityThatComesTooLateIsDropped()
        {
            var scanner = new FakeProcessMemoryScanner([], canOpen: false);
            var catalog = ClientProfileCatalog.Load();
            var factory = new TorrentSessionFactory(catalog, new FakeTrackerClient(), new ClientValueScanner(scanner), new FakeLocalIpProvider(), new DeterministicRandomSource(1));
            var settings = new TorrentSettings { ClientName = "uTorrent 3.6.0", IdentityMode = IdentityMode.Custom, CustomKey = "MINE" };
            var editor = new TorrentSettingsViewModel(catalog, factory, settings);

            await AssertDroppedAsync(() => editor.LoadFrom(settings));
            await AssertDroppedAsync(() => editor.IsRunning = true);
            editor.IsRunning = false;
            await AssertDroppedAsync(() => editor.PeerId = "typed");
            Assert.Equal("typed", editor.PeerId);

            scanner.Opening = null;
            await editor.RegenerateIdentityCommand.ExecuteAsync(null);
            Assert.NotEqual("MINE", editor.Key);

            async Task AssertDroppedAsync(Action meanwhile)
            {
                scanner.Opening = meanwhile;
                await editor.RegenerateIdentityCommand.ExecuteAsync(null);
                Assert.Equal("MINE", editor.Key);
                Assert.Empty(editor.IdentityStatus);
                Assert.False(editor.IsGeneratingIdentity);
            }
        }

        private static TorrentSettingsViewModel CreateEditor(TorrentSettings? settings = null) => new(ClientProfileCatalog.Load(), settings: settings);
    }
}
