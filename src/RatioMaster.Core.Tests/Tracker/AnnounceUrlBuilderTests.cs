namespace RatioMaster.Core.Tests.Tracker
{
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Tracker;

    public class AnnounceUrlBuilderTests
    {
        private static readonly ClientProfileCatalog Catalog = ClientProfileCatalog.Load();

        [Fact]
        public void BuildsTheExpectedUTorrentStartedUrl()
        {
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            var url = AnnounceUrlBuilder.Build("http://tracker.test/announce", profile, Values(), TrackerEvent.Started);

            Assert.Equal(
                "http://tracker.test/announce?info_hash=%aa%bb&peer_id=-UT3320-xyz&port=12345&uploaded=16384&downloaded=16&left=100&corrupt=0&key=ABCD1234&event=started&numwant=200&compact=1&no_peer_id=1",
                url);
        }

        [Fact]
        public void UpdateEventOmitsTheEventParameter()
        {
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            var url = AnnounceUrlBuilder.Build("http://tracker.test/announce", profile, Values(), TrackerEvent.None);
            Assert.Contains("&key=ABCD1234&numwant=200", url, StringComparison.Ordinal);
            Assert.DoesNotContain("event=", url, StringComparison.Ordinal);
        }

        [Fact]
        public void BitCometStartedDropsNatmappedAndLocalIp()
        {
            var profile = Catalog.GetByName("BitComet 1.20");
            var started = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(), TrackerEvent.Started);
            Assert.DoesNotContain("natmapped", started, StringComparison.Ordinal);
            Assert.DoesNotContain("localip", started, StringComparison.Ordinal);

            var update = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(), TrackerEvent.None);
            Assert.Contains("natmapped=1&localip=1.2.3.4", update, StringComparison.Ordinal);
        }

        [Fact]
        public void AbcKeepsTrackerIdOnlyWhenStopping()
        {
            var profile = Catalog.GetByName("ABC 3.1");
            var stopped = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(), TrackerEvent.Stopped);
            Assert.Contains("&trackerid=48", stopped, StringComparison.Ordinal);
            Assert.Contains("event=stopped", stopped, StringComparison.Ordinal);

            var update = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(), TrackerEvent.None);
            Assert.DoesNotContain("trackerid", update, StringComparison.Ordinal);
        }

        /// <summary>What the General tab shows is what the request says.</summary>
        [Theory]
        [InlineData("uTorrent 3.6.0", "0", "200")]
        [InlineData("uTorrent 3.6.0", "50", "50")]
        [InlineData("BitLord 1.1", "50", "200")]
        [InlineData("rTorrent 0.16.25", "50", "")]
        public void TheNumberOfPeersIsTheOneInTheRequest(string client, string wanted, string expected)
        {
            var profile = Catalog.GetByName(client);
            Assert.Equal(client, profile.Name);

            var url = AnnounceUrlBuilder.Build("http://tracker.test/announce", profile, Values(numWant: wanted), TrackerEvent.None);

            Assert.Equal(expected, AnnounceUrlBuilder.NumWantOf(profile, wanted));
            Assert.Equal(expected, string.Concat(url.Split('&').Where(p => p.StartsWith("numwant=", StringComparison.Ordinal)).Select(p => p["numwant=".Length..])));
        }

        /// <summary>The places in the query of an own client can have any order.</summary>
        [Theory]
        [InlineData("numwant={numwant}{event}", "50")]
        [InlineData("numwant=30{event}", "30")]
        [InlineData("numwant=30", "30")]
        public void TheEventCanFollowTheNumberOfPeers(string query, string expected)
        {
            var profile = Catalog.GetByName("uTorrent 3.6.0") with { Query = "info_hash={infohash}&" + query };

            var url = AnnounceUrlBuilder.Build("http://t/announce", profile, Values("50"), TrackerEvent.Started);

            Assert.Equal(expected, AnnounceUrlBuilder.NumWantOf(profile, "50"));
            Assert.EndsWith("&" + query.Replace("{numwant}", "50", StringComparison.Ordinal).Replace("{event}", "&event=started", StringComparison.Ordinal), url, StringComparison.Ordinal);
        }

        [Fact]
        public void ZeroNumWantBecomes200ExceptWhenStopping()
        {
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            var update = AnnounceUrlBuilder.Build("http://t/announce", profile, Values("0"), TrackerEvent.None);
            Assert.Contains("numwant=200", update, StringComparison.Ordinal);

            var stopped = AnnounceUrlBuilder.Build("http://t/announce", profile, Values("0"), TrackerEvent.Stopped);
            Assert.Contains("numwant=0", stopped, StringComparison.Ordinal);
        }

        /// <summary>The clients ask for no peers when they leave, whatever they ask for while running; BitComet is the exception.</summary>
        [Theory]
        [InlineData("200")]
        [InlineData("80")]
        [InlineData("175")]
        public void StoppingAlwaysAsksForNoPeers(string numWant)
        {
            var profile = Catalog.GetByName("uTorrent 3.6.0");

            var running = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(numWant), TrackerEvent.None);
            Assert.Contains("numwant=" + numWant, running, StringComparison.Ordinal);

            var stopped = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(numWant), TrackerEvent.Stopped);
            Assert.Contains("numwant=0", stopped, StringComparison.Ordinal);
            Assert.DoesNotContain("numwant=" + numWant + "&", stopped, StringComparison.Ordinal);
        }

        [Fact]
        public void BitComet222KeepsLocalIpAndNumWantOnEveryAnnounce()
        {
            // Captured: its started announce has natmapped and localip, and its stopped one still asks for 200 peers.
            var profile = Catalog.GetByName("BitComet 2.22");

            var started = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(), TrackerEvent.Started);
            var stopped = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(), TrackerEvent.Stopped);

            Assert.Contains("&natmapped=1&localip=1.2.3.4&port_type=wan&", started, StringComparison.Ordinal);
            Assert.Contains("&numwant=200&", stopped, StringComparison.Ordinal);
            Assert.EndsWith("&key=ABCD1234&event=stopped", stopped, StringComparison.Ordinal);
        }

        /// <summary>A blank after the address used to end up in the middle of the URL, which then named another page.</summary>
        [Fact]
        public void LeavesOutBlanksAroundTheTrackerAddress()
        {
            var profile = ClientProfileCatalog.Load().GetByName("uTorrent 3.6.0");

            var url = AnnounceUrlBuilder.Build(" http://tracker.test/announce \n", profile, Values(), TrackerEvent.None);

            Assert.StartsWith("http://tracker.test/announce?info_hash=", url, StringComparison.Ordinal);
        }

        /// <summary>All that follows a "#" stays in the client, and what was added to the address was a part of that.</summary>
        [Fact]
        public void LeavesOutTheFragmentOfTheTrackerAddress()
        {
            var url = AnnounceUrlBuilder.Build("http://t/announce?passkey=%23x#label?", Catalog.GetByName("uTorrent 3.6.0"), Values(), TrackerEvent.None);

            Assert.StartsWith("http://t/announce?passkey=%23x&info_hash=", url, StringComparison.Ordinal);
        }

        [Fact]
        public void UsesAmpersandWhenTheTrackerAlreadyHasAQuery()
        {
            var profile = Catalog.GetByName("uTorrent 3.6.0");
            var url = AnnounceUrlBuilder.Build("http://t/announce?passkey=secret", profile, Values(), TrackerEvent.None);
            Assert.StartsWith("http://t/announce?passkey=secret&info_hash=", url, StringComparison.Ordinal);
        }

        [Fact]
        public void EveryProfileProducesAWellFormedUrlWithNoLeftoverPlaceholders()
        {
            foreach (var profile in Catalog.Profiles)
            {
                foreach (var evt in Enum.GetValues<TrackerEvent>())
                {
                    var url = AnnounceUrlBuilder.Build("http://t/announce", profile, Values(), evt);
                    Assert.DoesNotContain("{", url, StringComparison.Ordinal);
                    Assert.DoesNotContain("}", url, StringComparison.Ordinal);
                    Assert.Contains("info_hash=%aa%bb", url, StringComparison.Ordinal);
                }
            }
        }

        [Fact]
        public void RoundDownFloorsToTheDenominator()
        {
            Assert.Equal(16384, AnnounceMath.RoundDown(20000, AnnounceMath.UploadedDenominator));
            Assert.Equal(0, AnnounceMath.RoundDown(100, AnnounceMath.UploadedDenominator));
            Assert.Equal(48, AnnounceMath.RoundDown(63, AnnounceMath.DownloadedDenominator));
            Assert.Equal(0, AnnounceMath.RoundDown(0, AnnounceMath.UploadedDenominator));
        }

        private static AnnounceValues Values(string numWant = "200") => new()
        {
            InfoHashEncoded = "%aa%bb",
            PeerId = "-UT3320-xyz",
            Port = "12345",
            Uploaded = 16384,
            Downloaded = 16,
            Left = 100,
            Key = "ABCD1234",
            NumWant = numWant,
            LocalIp = "1.2.3.4",
        };
    }
}
