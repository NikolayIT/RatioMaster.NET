namespace RatioMaster.App.Tests.Fakes
{
    using RatioMaster.App.Services.Abstractions;

    internal sealed class FakeClipboardService : IClipboardService
    {
        public string? Text { get; private set; }

        public Exception? Error { get; set; }

        public Task SetTextAsync(string text)
        {
            if (this.Error is not null)
            {
                return Task.FromException(this.Error);
            }

            this.Text = text;
            return Task.CompletedTask;
        }
    }
}
