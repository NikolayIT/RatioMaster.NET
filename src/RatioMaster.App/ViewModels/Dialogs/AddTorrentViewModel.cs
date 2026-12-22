namespace RatioMaster.App.ViewModels.Dialogs
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using RatioMaster.App.Converters;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services;
    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Torrents;

    /// <summary>The Add torrent dialog: pick files, review what they are, adjust settings, add.</summary>
    public sealed partial class AddTorrentViewModel : DialogViewModel<IReadOnlyList<AddTorrentRequest>>
    {
        private readonly IFileDialogService files;
        private readonly TorrentSettings defaults;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsSingle))]
        [NotifyPropertyChangedFor(nameof(HasTorrents))]
        [NotifyPropertyChangedFor(nameof(Summary))]
        [NotifyCanExecuteChangedFor(nameof(AddCommand))]
        private ParsedTorrentViewModel? selected;

        [ObservableProperty]
        private string displayName = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(TrackerWarning))]
        private string trackerUrl = string.Empty;

        [ObservableProperty]
        private bool startImmediately = true;

        [ObservableProperty]
        private string? error;

        /// <summary>Whether files that were picked are still being read, and would be left out.</summary>
        [ObservableProperty]
        [NotifyCanExecuteChangedFor(nameof(AddCommand))]
        private bool isReading;

        public AddTorrentViewModel(
            TorrentSettingsViewModel settings,
            IFileDialogService files,
            TorrentSettings defaults,
            bool startImmediately)
        {
            this.Title = Strings.AddTorrent;
            this.Settings = settings;
            this.files = files;
            this.defaults = defaults;
            this.startImmediately = startImmediately;
            this.Settings.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(TorrentSettingsViewModel.IsValid))
                {
                    this.AddCommand.NotifyCanExecuteChanged();
                }
            };
        }

        public TorrentSettingsViewModel Settings { get; }

        public ObservableCollection<ParsedTorrentViewModel> Torrents { get; } = [];

        public ObservableCollection<string> TrackerUrls { get; } = [];

        public bool HasTorrents => this.Torrents.Count > 0;

        public bool IsSingle => this.Torrents.Count == 1;

        public string Summary => this.Torrents.Count switch
        {
            0 => Strings.AddNoTorrent,
            1 => this.Selected?.Name ?? string.Empty,
            _ => string.Format(CultureInfo.CurrentCulture, Strings.AddManyTorrents, this.Torrents.Count),
        };

        public bool CanAdd => this.Torrents.Count > 0 && !this.IsReading && this.Settings.IsValid;

        /// <summary>
        /// Gets the reason the chosen tracker cannot be announced to (no tracker, udp://, malformed), or null when it is fine.
        /// The torrent can still be added; it just needs another tracker before it can start.
        /// </summary>
        public string? TrackerWarning
        {
            get
            {
                if (this.IsSingle)
                {
                    return Core.Tracker.TrackerUrl.Validate(this.TrackerFor(this.Torrents[0]));
                }

                var unsupported = this.Torrents.Count(t => !Core.Tracker.TrackerUrl.IsValid(t.TrackerUrl));
                return unsupported switch
                {
                    0 => null,
                    1 => Strings.AddOneWithoutHttpTracker,
                    _ => string.Format(CultureInfo.CurrentCulture, Strings.AddManyWithoutHttpTracker, unsupported),
                };
            }
        }

        /// <summary>Reads the given .torrent files and adds them to the dialog.</summary>
        public async Task AddFilesAsync(IReadOnlyList<string> paths)
        {
            List<TorrentFile> files;
            List<string> problems;
            this.IsReading = true;
            try
            {
                (files, problems) = await TorrentReader.ReadAsync(paths, file => file);
            }
            finally
            {
                this.IsReading = false;
            }

            // With a second one, the boxes for the name and the tracker of the first are gone.
            this.KeepEdits();
            var isFirst = !this.HasTorrents;
            foreach (var file in files)
            {
                // As in the list: the same torrent on two trackers is two torrents. One whose tracker the user has changed is
                // still the one in its file, for when that is picked again.
                if (!this.Torrents.Any(t => t.InfoHash == file.InfoHashHex
                    && (IsSame(t.TrackerUrl, file.PreferredAnnounce) || IsSame(t.File.PreferredAnnounce, file.PreferredAnnounce))))
                {
                    this.Torrents.Add(new ParsedTorrentViewModel(file));
                }
            }

            this.Error = problems.Count > 0 ? Formatting.FirstLines(problems) : null;

            this.Selected ??= this.Torrents.FirstOrDefault();
            if (isFirst && this.IsSingle && this.Selected is not null)
            {
                this.DisplayName = this.Selected.Name;
                this.TrackerUrls.Clear();
                foreach (var url in this.Selected.File.AnnounceList)
                {
                    this.TrackerUrls.Add(url);
                }

                this.TrackerUrl = this.Selected.File.PreferredAnnounce;
            }

            this.OnPropertyChanged(nameof(this.HasTorrents));
            this.OnPropertyChanged(nameof(this.IsSingle));
            this.OnPropertyChanged(nameof(this.Summary));
            this.OnPropertyChanged(nameof(this.TrackerWarning));
            this.AddCommand.NotifyCanExecuteChanged();
        }

        private static bool IsSame(string tracker, string other) => Core.Tracker.TrackerUrl.ForRequest(tracker) == Core.Tracker.TrackerUrl.ForRequest(other);

        /// <summary>Gets the tracker the only torrent is added with: the one in the box, or its own when that was emptied.</summary>
        private string TrackerFor(ParsedTorrentViewModel torrent) =>
            string.IsNullOrWhiteSpace(this.TrackerUrl) ? torrent.File.PreferredAnnounce : this.TrackerUrl.Trim();

        /// <summary>Gives the only torrent the name and the tracker in the boxes; one that was emptied means the torrent's own.</summary>
        private void KeepEdits()
        {
            if (this.IsSingle)
            {
                var torrent = this.Torrents[0];
                torrent.Name = string.IsNullOrWhiteSpace(this.DisplayName) ? torrent.File.Name : this.DisplayName;
                torrent.TrackerUrl = this.TrackerFor(torrent);
            }
        }

        [RelayCommand]
        private async Task BrowseAsync()
        {
            var paths = await this.files.PickTorrentFilesAsync(System.IO.Path.GetDirectoryName(this.Torrents.LastOrDefault()?.File.Path));
            if (paths.Count > 0)
            {
                await this.AddFilesAsync(paths);
            }
        }

        [RelayCommand(CanExecute = nameof(CanAdd))]
        private void Add()
        {
            this.KeepEdits();
            var settings = this.Settings.ToSettings();
            this.Close([.. this.Torrents.Select(t => new AddTorrentRequest(TorrentDescriptor.FromFile(t.File, t.TrackerUrl), t.Name, settings, this.StartImmediately))]);
        }

        [RelayCommand]
        private void Cancel() => this.Close(null);
    }
}
