namespace RatioMaster.App.Tests.Services
{
    using RatioMaster.App.Services;

    public sealed class AvaloniaDispatcherTests
    {
        [Fact]
        public async Task ItKeepsPostingToTheThreadItWasMadeOn()
        {
            AvaloniaDispatcher? dispatcher = null;
            await UiThread.Run(() => dispatcher = new AvaloniaDispatcher());

            // Each run has a UI thread of its own, and until there is one, whoever asks for it becomes it: a torrent of an
            // earlier run that was still stopping used to break the next one that way.
            using var stop = new CancellationTokenSource();
            var posting = Task.Run(
                () =>
                {
                    while (!stop.IsCancellationRequested)
                    {
                        dispatcher!.Post(() => { });
                        Thread.SpinWait(100);
                    }
                },
                TestContext.Current.CancellationToken);
            for (var i = 0; i < 20; i++)
            {
                await UiThread.Run(() => { });
            }

            await stop.CancelAsync();
            await posting;
        }
    }
}
