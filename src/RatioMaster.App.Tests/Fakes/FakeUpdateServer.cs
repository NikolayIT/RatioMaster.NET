namespace RatioMaster.App.Tests.Fakes
{
    using System.Net;

    /// <summary>Answers the update check with a version, or fails when there is none.</summary>
    internal sealed class FakeUpdateServer : HttpMessageHandler
    {
        public string? Version { get; set; }

        public int Requests { get; private set; }

        /// <summary>Gets or sets what the answer waits for.</summary>
        public Task Delay { get; set; } = Task.CompletedTask;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests++;
            await this.Delay;
            return this.Version is null
                ? throw new HttpRequestException("No answer.")
                : new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(this.Version) };
        }
    }
}
