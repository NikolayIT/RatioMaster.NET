namespace RatioMaster.App.ViewModels
{
    using System.Collections.Concurrent;
    using System.Collections.ObjectModel;
    using System.Linq;

    using CommunityToolkit.Mvvm.ComponentModel;
    using RatioMaster.Core.Tracker;

    /// <summary>The Tracker tab: the recent announce and scrape round-trips with their request and response.</summary>
    public sealed partial class TrackerHistoryViewModel : ViewModelBase
    {
        /// <summary>
        /// Two days of announces every half an hour. Each takes a few kilobytes, which counts for those who run a thousand
        /// torrents for weeks.
        /// </summary>
        private const int MaxExchanges = 100;

        private readonly ConcurrentQueue<TrackerExchange> pending = new();

        [ObservableProperty]
        private TrackerExchange? selected;

        /// <summary>Gets the newest first.</summary>
        public ObservableCollection<TrackerExchange> Exchanges { get; } = [];

        /// <summary>Called from the engine's thread.</summary>
        public void Enqueue(TrackerExchange exchange) => this.pending.Enqueue(exchange);

        /// <summary>Shows the exchanges again, for a change in how their time is written.</summary>
        public void Rebuild()
        {
            var selected = this.Selected;
            var exchanges = this.Exchanges.ToList();
            this.Exchanges.Clear();
            foreach (var exchange in exchanges)
            {
                this.Exchanges.Add(exchange);
            }

            this.Selected = selected;
        }

        /// <summary>Called on the UI thread by the refresh timer.</summary>
        public void Drain()
        {
            while (this.pending.TryDequeue(out var exchange))
            {
                this.Exchanges.Insert(0, exchange);
                this.Selected ??= exchange;
            }

            while (this.Exchanges.Count > MaxExchanges)
            {
                this.Exchanges.RemoveAt(this.Exchanges.Count - 1);
            }
        }
    }
}
