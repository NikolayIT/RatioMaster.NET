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
    }
}
