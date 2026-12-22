namespace RatioMaster.App.ViewModels
{
    using System;
    using System.Collections.Concurrent;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Text;
    using System.Threading.Tasks;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using RatioMaster.App.Converters;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.Core.Logging;

    /// <summary>
    /// The Log tab. Producers enqueue from any thread; the UI drains in batches so thousands of lines stay cheap.
    /// </summary>
    public sealed partial class LogViewModel : ViewModelBase
    {
        /// <summary>
        /// The lines of about a week with an announce every half an hour. A log takes a few hundred kilobytes with that many,
        /// which counts for those who run a thousand torrents for weeks.
        /// </summary>
        private const int MaxLines = 2_000;

        private readonly ConcurrentQueue<LogEntry> pending = new();
        private readonly List<LogEntry> all = new(1024);
        private readonly IFileDialogService files;
        private readonly IClipboardService clipboard;
        private readonly INotificationService notifications;

        /// <summary>Whether the torrent keeps a log: the same as <see cref="Core.Sessions.TorrentSettings.EnableLog"/>.</summary>
        [ObservableProperty]
        private bool isEnabled = true;

        [ObservableProperty]
        private bool autoScroll = true;

        [ObservableProperty]
        private string filterText = string.Empty;

        /// <summary>Whether nothing is logged, and not only no line that matches the filter.</summary>
        [ObservableProperty]
        private bool isEmpty = true;

        public LogViewModel(string torrentName, IFileDialogService files, IClipboardService clipboard, INotificationService notifications)
        {
            this.TorrentName = torrentName;
            this.files = files;
            this.clipboard = clipboard;
            this.notifications = notifications;
        }

        /// <summary>Raised when the newest line should come into view: after a batch of lines, and when the lines shown change.</summary>
        public event EventHandler? ScrollToEndRequested;

        /// <summary>Gets or sets the name of the torrent, which is the name offered for a saved log.</summary>
        public string TorrentName { get; set; }

        /// <summary>Gets the lines currently shown (all of them, or those matching the filter).</summary>
        public ObservableCollection<LogEntry> Entries { get; } = [];

        /// <summary>Called from the engine's thread, which logs only errors while the log is switched off.</summary>
        public void Enqueue(LogEntry entry) => this.pending.Enqueue(entry);

        /// <summary>Called on the UI thread by the refresh timer.</summary>
        public void Drain()
        {
            var appended = false;
            while (this.pending.TryDequeue(out var entry))
            {
                this.all.Add(entry);
                if (this.Matches(entry))
                {
                    this.Entries.Add(entry);
                    appended = true;
                }
            }

            // The lines shown are some of all of them in the same order, so those that go are the first ones there as well.
            var expired = Math.Max(0, this.all.Count - MaxLines);
            for (var shown = this.all.Take(expired).Count(this.Matches); shown > 0; shown--)
            {
                this.Entries.RemoveAt(0);
            }

            this.all.RemoveRange(0, expired);
            this.IsEmpty = this.all.Count == 0;

            if (appended)
            {
                this.ScrollToEnd();
            }
        }

        /// <summary>Shows the lines again, for a change in how their time is written: another format, or a new day.</summary>
        public void Rebuild()
        {
            this.Entries.Clear();
            foreach (var entry in this.all.Where(this.Matches))
            {
                this.Entries.Add(entry);
            }

            this.ScrollToEnd();
        }

        /// <summary>Copies some of the lines.</summary>
        public async Task CopyAsync(IEnumerable<LogEntry> lines) => await this.clipboard.SetTextAsync(TextOf(lines));

        private static string TextOf(IEnumerable<LogEntry> lines)
        {
            var builder = new StringBuilder();
            foreach (var line in lines)
            {
                builder.Append(CultureInfo.InvariantCulture, $"[{line.Time:yyyy-MM-dd HH:mm:ss}] ").AppendLine(line.Text);
            }

            return builder.ToString();
        }

        private static string Sanitize(string name)
        {
            foreach (var invalid in Path.GetInvalidFileNameChars())
            {
                name = name.Replace(invalid, '_');
            }

            return string.IsNullOrWhiteSpace(name) ? "torrent" : name;
        }

        partial void OnFilterTextChanged(string value) => Rebuild();

        partial void OnAutoScrollChanged(bool value) => ScrollToEnd();

        private void ScrollToEnd()
        {
            if (this.AutoScroll)
            {
                this.ScrollToEndRequested?.Invoke(this, EventArgs.Empty);
            }
        }

        private bool Matches(LogEntry entry) =>
            this.FilterText.Length == 0 || entry.Text.Contains(this.FilterText, StringComparison.OrdinalIgnoreCase);

        [RelayCommand]
        private void Clear()
        {
            // What came in since the last refresh is from before this as well.
            this.pending.Clear();
            this.all.Clear();
            this.Entries.Clear();
            this.IsEmpty = true;
        }

        [RelayCommand]
        private async Task CopyAllAsync() => await this.CopyAsync(this.all);

        [RelayCommand]
        private async Task SaveAsync()
        {
            var path = await this.files.SaveLogFileAsync($"{Sanitize(this.TorrentName)}.log");
            if (path is null)
            {
                return;
            }

            try
            {
                await File.WriteAllTextAsync(path, TextOf(this.all));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.notifications.ShowWarning(Strings.CouldNotSave, ex.Message);
            }
        }
    }
}
