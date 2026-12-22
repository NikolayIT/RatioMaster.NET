namespace RatioMaster.App.Services
{
    using Avalonia.Controls;
    using RatioMaster.App.Services.Abstractions;

    /// <summary>Holds the main window so services can reach the current TopLevel.</summary>
    public sealed class MainWindowProvider : IMainWindowProvider
    {
        public Window? Window { get; set; }
    }
}
