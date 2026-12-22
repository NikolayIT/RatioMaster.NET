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
            Assert.EndsWith("line 1", File.ReadAllText(this.files.LogTarget).TrimEnd(), StringComparison.Ordinal);
            Assert.Single(this.notifications.Warnings);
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
