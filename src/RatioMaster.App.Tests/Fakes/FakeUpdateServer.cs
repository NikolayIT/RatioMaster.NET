namespace RatioMaster.App.Tests.Fakes
{
    using System.Net;

    /// <summary>Answers the update check with a version, or fails when there is none.</summary>
    internal sealed class FakeUpdateServer : HttpMessageHandler
    {
        public string? Version { get; set; }

        public int Requests { get; private set; }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            this.Requests++;
            return this.Version is null
                ? Task.FromException<HttpResponseMessage>(new HttpRequestException("No answer."))
                : Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(this.Version) });
        }
    }
}
