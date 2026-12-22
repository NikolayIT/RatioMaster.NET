namespace RatioMaster.App.Services
{
    using System;

    using Avalonia.Threading;
    using RatioMaster.App.Services.Abstractions;

    /// <summary>Marshals onto the UI thread, which is the one this is created on.</summary>
    public sealed class AvaloniaDispatcher : IUiDispatcher
    {
        /// <summary>
        /// Kept, because Avalonia makes the first thread that asks for it the UI thread. In the tests, where every run has
        /// one of its own, that could be a torrent of the run before that was still stopping.
        /// </summary>
        private readonly Dispatcher dispatcher = Dispatcher.UIThread;

        public void Post(Action action) => this.dispatcher.Post(action);
    }
}
