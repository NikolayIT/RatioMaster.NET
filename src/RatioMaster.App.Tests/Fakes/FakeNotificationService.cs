namespace RatioMaster.App.Tests.Fakes
{
    using RatioMaster.App.Services.Abstractions;

    /// <summary>Remembers the toasts, as "title: text".</summary>
    internal sealed class FakeNotificationService : INotificationService
    {
        public List<string> Information { get; } = [];

        public List<string> Warnings { get; } = [];

        public void ShowInformation(string title, string message) => this.Information.Add($"{title}: {message}");

        public void ShowWarning(string title, string message) => this.Warnings.Add($"{title}: {message}");
    }
}
