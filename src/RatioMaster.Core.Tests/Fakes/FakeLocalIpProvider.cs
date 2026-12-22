namespace RatioMaster.Core.Tests.Fakes
{
    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Networking;

    /// <summary>Returns the local IP the test says.</summary>
    internal sealed class FakeLocalIpProvider : ILocalIpProvider
    {
        public string Ip { get; set; } = "1.2.3.4";

        public ValueTask<string> GetLocalIpAsync(CancellationToken cancellationToken = default) => new(this.Ip);
    }
}
