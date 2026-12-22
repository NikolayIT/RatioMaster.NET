namespace RatioMaster.App.Tests.ViewModels
{
    using RatioMaster.App.Tests.Fakes;
    using RatioMaster.App.ViewModels;
    using RatioMaster.Core.Logging;

    public sealed class LogViewModelTests : IDisposable
    {
        private readonly string directory = Directory.CreateTempSubdirectory("rm-log-").FullName;
        private readonly FakeFileDialogService files = new();
        private readonly FakeNotificationService notifications = new();
        private readonly LogViewModel log;

        public LogViewModelTests() => this.log = new LogViewModel("one.iso", this.files, new FakeClipboardService(), this.notifications);

        public void Dispose() => Directory.Delete(this.directory, recursive: true);

        [Fact]
        public async Task ALogThatCannotBeSavedSaysSo()
        {
            this.Add(1);
            this.files.LogTarget = this.directory;
            await this.log.SaveCommand.ExecuteAsync(null);
            Assert.StartsWith("Could not save: ", Assert.Single(this.notifications.Warnings), StringComparison.Ordinal);

            this.files.LogTarget = Path.Combine(this.directory, "one.log");
            await this.log.SaveCommand.ExecuteAsync(null);
            Assert.Equal("[1970-01-01 00:00:00] line 1", File.ReadAllText(this.files.LogTarget).TrimEnd());
            Assert.Single(this.notifications.Warnings);
        }

        [Fact]
        public async Task ASavedLogIsNamedAfterTheTorrent()
        {
            await this.log.SaveCommand.ExecuteAsync(null);
            Assert.Equal("one.iso.log", this.files.SuggestedName);

            this.log.TorrentName = "a/b";
            await this.log.SaveCommand.ExecuteAsync(null);
            Assert.Equal("a_b.log", this.files.SuggestedName);
        }

        [Fact]
        public void TheNewestLineIsAskedForWhileTheLogFollows()
        {
            var requests = 0;
            this.log.ScrollToEndRequested += (_, _) => requests++;
            this.Add(3);
            Assert.Equal(1, requests);

            this.log.AutoScroll = false;
            this.Add(1);
            this.log.FilterText = "line";
            Assert.Equal(1, requests);

            this.log.AutoScroll = true;
            Assert.Equal(2, requests);
            this.log.FilterText = "1";
            Assert.Equal(3, requests);
        }

        [Fact]
        public void ALogWithoutAMatchIsNotAnEmptyOne()
        {
            Assert.True(this.log.IsEmpty);
            this.Add(1);
            this.log.FilterText = "something else";
            Assert.Empty(this.log.Entries);
            Assert.False(this.log.IsEmpty);

            this.log.ClearCommand.Execute(null);
            Assert.True(this.log.IsEmpty);
        }

        [Fact]
        public void OnlyTheLatestLinesAreKept()
        {
            this.Add(2_500);
            Assert.Equal(2_000, this.log.Entries.Count);
            Assert.Equal("line 2500", this.log.Entries[^1].Text);
        }

        [Fact]
        public void ClearingTheLogTakesTheLinesThatAreOnTheirWayToo()
        {
            this.Add(1);
            this.log.Enqueue(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Info, "not shown yet"));
            this.log.ClearCommand.Execute(null);
            this.log.Drain();
            Assert.Empty(this.log.Entries);

            this.Add(1);
            Assert.Single(this.log.Entries);
        }

        /// <summary>They stayed on the screen, but Copy and Save left them out.</summary>
        [Fact]
        public void ALineThatIsTooOldLeavesAFilteredLogToo()
        {
            this.log.FilterText = "line 2";
            this.Add(20);
            Assert.Equal(["line 2", "line 20"], this.log.Entries.Select(e => e.Text));

            this.log.FilterText = "line 20";
            this.Add(1_985);
            Assert.Equal("line 20", this.log.Entries[0].Text);
            this.log.Enqueue(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Info, "line 20"));
            this.Add(18);

            Assert.Equal(this.log.Entries.Count, this.CountAgain());
        }

        private int CountAgain()
        {
            this.log.Rebuild();
            return this.log.Entries.Count;
        }

        private void Add(int count)
        {
            for (var i = 1; i <= count; i++)
            {
                this.log.Enqueue(new LogEntry(DateTimeOffset.UnixEpoch, LogLevel.Info, $"line {i}"));
            }

            this.log.Drain();
        }
    }
}
