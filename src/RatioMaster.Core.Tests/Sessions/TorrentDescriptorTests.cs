namespace RatioMaster.Core.Tests.Sessions
{
    using RatioMaster.Core.Bencode;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Torrents;
    using RatioMaster.Core.Torrents;

    public class TorrentDescriptorTests
    {
        private const string Hash = "0123456789ABCDEF0123456789ABCDEF01234567";

        [Fact]
        public void ASessionHasAllThatAnAnnounceNeedsOfTheTorrentFile()
        {
            var entry = new SessionEntry { Name = "ubuntu", TorrentPath = "/gone/ubuntu.torrent", TrackerUrl = "https://t.example/announce", InfoHash = Hash, TotalLength = 1234 };

            var torrent = TorrentDescriptor.FromSession(entry);

            Assert.NotNull(torrent);
            Assert.Equal(Hash, Convert.ToHexString(torrent.InfoHash));
            Assert.Equal(1234, torrent.TotalLength);
            Assert.Equal("https://t.example/announce", torrent.TrackerUrl);
            Assert.Equal("/gone/ubuntu.torrent", torrent.FilePath);
            Assert.Equal("ubuntu", torrent.Name);
        }

        [Theory]
        [InlineData(null, 1234L)] // saved before 1.4
        [InlineData(Hash, null)]
        [InlineData(Hash, -1L)]
        [InlineData("0123", 1234L)]
        [InlineData("0123456789ABCDEF0123456789ABCDEF0123456X", 1234L)]
        public void ASessionWithoutThemNeedsTheFile(string? hash, long? length) =>
            Assert.Null(TorrentDescriptor.FromSession(new SessionEntry { TorrentPath = "a.torrent", InfoHash = hash, TotalLength = length }));

        [Theory]
        [InlineData("udp://a.example:80/announce", "udp://b.example:80 https://c.example/announce http://d.example/announce", "https://c.example/announce")]
        [InlineData("https://a.example/announce", "http://b.example/announce", "https://a.example/announce")]
        [InlineData("udp://a.example:80/announce", "udp://b.example:80", "udp://a.example:80/announce")]
        [InlineData(null, "udp://b.example:80 http://c.example/announce", "http://c.example/announce")]
        [InlineData(null, "", "")]
        public void TheFirstTrackerThatCanBeAnnouncedToIsPicked(string? announce, string others, string expected)
        {
            var root = TorrentBuilder.Root(TorrentBuilder.SingleFileInfo(), announce);
            root.Set("announce-list", new BencodeList(others.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(url => new BencodeList([new BencodeString(url)]))));
            var file = TorrentFile.Parse(root.ToBytes());

            Assert.Equal(expected, file.PreferredAnnounce);
            Assert.Equal(expected, TorrentDescriptor.FromFile(file).TrackerUrl);
            Assert.Equal("https://other.example/announce", TorrentDescriptor.FromFile(file, "https://other.example/announce").TrackerUrl);
        }
    }
}
