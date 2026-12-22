namespace RatioMaster.App.ViewModels
{
    using System;
    using System.Globalization;
    using System.Threading.Tasks;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using RatioMaster.App.Converters;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;

    /// <summary>
    /// One row in the torrent list. Owns the engine session for that torrent, marshals its events onto the
    /// UI thread and exposes the columns and detail values.
    /// </summary>
    public sealed partial class TorrentItemViewModel : ViewModelBase
    {
        private readonly TorrentSessionFactory factory;
        private readonly IUiDispatcher dispatcher;

        private TorrentSession? session;
        private TorrentSettings settings;

        /// <summary>The resume point this run last wrote into the settings, and whether the session file has it yet.</summary>
        private double? appliedResumePercent;
        private bool resumePointUnsaved;

        [ObservableProperty]
        private int index;

        [ObservableProperty]
        private string displayName;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StatusText))]
        [NotifyPropertyChangedFor(nameof(IsRunning))]
        [NotifyCanExecuteChangedFor(nameof(StartCommand))]
        [NotifyCanExecuteChangedFor(nameof(StopCommand))]
        [NotifyCanExecuteChangedFor(nameof(UpdateNowCommand))]
        private TorrentSessionState state = TorrentSessionState.Idle;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StatusText))]
        private string? stopReason;

        [ObservableProperty]
        private double progress;

        [ObservableProperty]
        private long uploaded;

        [ObservableProperty]
        private long downloaded;

        [ObservableProperty]
        private long left;

        [ObservableProperty]
        private double? ratio;

        [ObservableProperty]
        private long uploadRate;

        [ObservableProperty]
        private long downloadRate;

        [ObservableProperty]
        private int? seeders;

        [ObservableProperty]
        private int? leechers;

        [ObservableProperty]
        private TimeSpan? nextUpdateIn;

        [ObservableProperty]
        private TimeSpan? stopAfterRemaining;

        [ObservableProperty]
        private TimeSpan totalRunningTime;

        [ObservableProperty]
        private string trackerUrl;

        [ObservableProperty]
        private string peerIdInUse = string.Empty;

        [ObservableProperty]
        private string keyInUse = string.Empty;

        [ObservableProperty]
        private string portInUse = string.Empty;

        [ObservableProperty]
        private string numWantInUse = string.Empty;

        public TorrentItemViewModel(
            TorrentDescriptor descriptor,
            TorrentSettings settings,
            string displayName,
            TorrentSessionFactory factory,
            IUiDispatcher dispatcher,
            IClipboardService clipboard,
            IFileDialogService files,
            INotificationService notifications)
        {
            this.Descriptor = descriptor;

            // The version a torrent was saved with may not be there any more, and the list is to say what is announced.
            this.settings = settings with { ClientName = factory.Catalog.GetByName(settings.ClientName).Name };
            this.displayName = displayName;
            this.factory = factory;
            this.dispatcher = dispatcher;
            this.trackerUrl = descriptor.TrackerUrl;
            this.progress = Math.Clamp(settings.FinishedPercent, 0, 100);

            this.Log = new LogViewModel(displayName, files, clipboard, notifications) { IsEnabled = settings.EnableLog };
            this.Log.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(LogViewModel.IsEnabled))
                {
                    this.KeepLog(this.Log.IsEnabled);
                }
            };
            this.Tracker = new TrackerHistoryViewModel();
            this.Settings = new TorrentSettingsViewModel(factory.Catalog, factory, settings);
            this.Settings.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(TorrentSettingsViewModel.IsValid))
                {
                    this.StartCommand.NotifyCanExecuteChanged();
                    this.ApplySettingsCommand.NotifyCanExecuteChanged();
                }
            };
        }

        /// <summary>Raised when the row wants to be removed from the list.</summary>
        public event EventHandler? RemoveRequested;

        /// <summary>Raised when the settings in effect changed, so the session autosave can pick them up.</summary>
        public event EventHandler? SettingsChanged;

        public TorrentDescriptor Descriptor { get; }

        public LogViewModel Log { get; }

        public TrackerHistoryViewModel Tracker { get; }

        public TorrentSettingsViewModel Settings { get; }

        public string InfoHashHex => Convert.ToHexString(this.Descriptor.InfoHash);

        public string TorrentPath => this.Descriptor.FilePath ?? Formatting.Unknown;

        public long TotalSize => this.Descriptor.TotalLength;

        public string ClientName => this.settings.ClientName;

        public string TrackerHost => Formatting.Host(this.TrackerUrl);

        public bool IsRunning => this.State is TorrentSessionState.Starting or TorrentSessionState.Downloading
            or TorrentSessionState.Seeding or TorrentSessionState.Updating;

        /// <summary>Gets a value indicating whether an update can be asked for: not while an announce is on its way.</summary>
        public bool CanUpdate => this.State is TorrentSessionState.Downloading or TorrentSessionState.Seeding;

        public bool CanStart => !this.IsRunning && this.State != TorrentSessionState.Stopping && this.Settings.IsValid;

        public bool CanApplySettings => this.Settings.IsValid;

        public string StatusText => (this.State, this.StopReason) switch
        {
            (TorrentSessionState.Error, { Length: > 0 } reason) => string.Format(CultureInfo.CurrentCulture, Strings.StateErrorWithReason, reason),
            (TorrentSessionState.Stopped, { Length: > 0 } reason) => string.Format(CultureInfo.CurrentCulture, Strings.StateStoppedWithReason, reason),
            _ => DisplayNames.Of(this.State),
        };

        public string StopConditionText
        {
            get
            {
                var value = this.settings.Stop.Value.ToString("0.######", CultureInfo.CurrentCulture);
                return this.settings.Stop.Type switch
                {
                    StopConditionType.Never => Strings.StopSummaryNever,
                    StopConditionType.AfterSeconds => string.Format(CultureInfo.CurrentCulture, Strings.StopSummaryAfterSeconds, value),
                    StopConditionType.SeedersBelow => string.Format(CultureInfo.CurrentCulture, Strings.StopSummarySeedersBelow, value),
                    StopConditionType.LeechersBelow => string.Format(CultureInfo.CurrentCulture, Strings.StopSummaryLeechersBelow, value),
                    StopConditionType.UploadedAboveMb => string.Format(CultureInfo.CurrentCulture, Strings.StopSummaryUploadedAbove, value),
                    StopConditionType.DownloadedAboveMb => string.Format(CultureInfo.CurrentCulture, Strings.StopSummaryDownloadedAbove, value),
                    StopConditionType.UploadDownloadRatioAtLeast => string.Format(CultureInfo.CurrentCulture, Strings.StopSummaryUploadDownloadRatioAtLeast, value),
                    _ => string.Format(CultureInfo.CurrentCulture, Strings.StopSummaryRatioBelow, value),
                };
            }
        }

        public string ProxyText => this.settings.Proxy.Type == Core.Networking.ProxyType.None
            ? DisplayNames.Of(this.settings.Proxy.Type)
            : $"{DisplayNames.Of(this.settings.Proxy.Type)} {this.settings.Proxy.Host}:{this.settings.Proxy.Port}";

        /// <summary>Gets the settings currently in effect (what a Start would use).</summary>
        public TorrentSettings CurrentSettings => this.settings;

        /// <summary>Called every second on the UI thread by the main view model.</summary>
        public void Refresh()
        {
            this.Log.Drain();
            this.Tracker.Drain();

            if (this.session is null)
            {
                return;
            }

            var stats = this.session.Snapshot;
            this.KeepResumePoint(stats);
            this.State = stats.State;
            this.StopReason = stats.StopReason;
            this.Progress = stats.IsRunning ? stats.FinishedPercent : Math.Clamp(this.settings.FinishedPercent, 0, 100);
            this.Uploaded = stats.Uploaded;
            this.Downloaded = stats.Downloaded;
            this.Left = stats.Left;
            this.Ratio = stats.Ratio;
            this.UploadRate = stats.UploadRateBytes;
            this.DownloadRate = stats.DownloadRateBytes;
            this.Seeders = stats.Seeders;
            this.Leechers = stats.Leechers;
            this.NextUpdateIn = stats.NextUpdateIn;
            this.StopAfterRemaining = stats.StopAfterRemaining;
            this.TotalRunningTime = stats.TotalRunningTime;
            this.KeyInUse = stats.Key;
            this.NumWantInUse = stats.NumWant;
        }

        [RelayCommand(CanExecute = nameof(CanStart))]
        public void Start()
        {
            if (!this.CanStart)
            {
                return;
            }

            // A session that stopped on its own (a stop condition, a tracker error) since the last refresh may have got
            // further than that refresh saw, up to complete: carry on from where it really got to.
            if (this.session is { } previous)
            {
                this.KeepResumePoint(previous.Snapshot);
            }

            this.ApplySettings();
            this.appliedResumePercent = null;
            this.session = this.CreateSession();
            this.session.Start();
            this.Refresh();
        }

        [RelayCommand(CanExecute = nameof(IsRunning))]
        public async Task StopAsync()
        {
            if (this.session is not null)
            {
                await this.session.StopAsync();
                this.Refresh();
            }
        }

        [RelayCommand(CanExecute = nameof(CanUpdate))]
        public void UpdateNow() => this.session?.RequestUpdate();

        [RelayCommand]
        public void Remove() => this.RemoveRequested?.Invoke(this, EventArgs.Empty);

        /// <summary>Pushes the editor's values into the settings, and into a running session where allowed.</summary>
        [RelayCommand(CanExecute = nameof(CanApplySettings))]
        public void ApplySettings()
        {
            this.settings = this.Settings.ToSettings();
            if (!this.IsRunning)
            {
                // Where it goes on from with the next start.
                this.Progress = this.settings.FinishedPercent;
            }

            this.Log.IsEnabled = this.settings.EnableLog;
            this.session?.UpdateLiveSettings(this.settings);
            this.OnPropertyChanged(nameof(this.ClientName));
            this.OnPropertyChanged(nameof(this.StopConditionText));
            this.OnPropertyChanged(nameof(this.ProxyText));
            this.SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        /// <summary>Discards editor changes and reloads from the settings in effect.</summary>
        [RelayCommand]
        public void RevertSettings() => this.Settings.LoadFrom(this.settings);

        public SessionEntry ToSessionEntry() => new()
        {
            Name = this.DisplayName,
            TorrentPath = this.Descriptor.FilePath,
            TrackerUrl = this.TrackerUrl,
            InfoHash = this.InfoHashHex,
            TotalLength = this.TotalSize,
            Settings = this.settings,
        };

        public async ValueTask DisposeSessionAsync()
        {
            if (this.session is not null)
            {
                await this.session.DisposeAsync();
                this.session = null;
            }
        }

        /// <summary>Used by the "set upload/download speed for all" prompts.</summary>
        public void SetSpeeds(decimal? uploadKb, decimal? downloadKb)
        {
            var settings = this.settings;
            if (uploadKb is { } up)
            {
                settings = settings with { UploadRateBytes = TorrentSettingsViewModel.ToBytes(up) };
                this.Settings.UploadKb = up;
            }

            if (downloadKb is { } down)
            {
                settings = settings with { DownloadRateBytes = TorrentSettingsViewModel.ToBytes(down) };
                this.Settings.DownloadKb = down;
            }

            this.settings = settings;
            this.session?.UpdateLiveSettings(settings, setsUpload: uploadKb is not null, setsDownload: downloadKb is not null);
        }

        /// <summary>Stops the torrent without the UI thread, which waits for this while the system ends the program.</summary>
        internal Task StopInBackgroundAsync() => this.session is { } running ? Task.Run(running.StopAsync) : Task.CompletedTask;

        /// <summary>Stops a torrent that has left the list, and lets go of its port, without the UI thread.</summary>
        internal Task DisposeInBackgroundAsync()
        {
            var running = this.session;
            this.session = null;
            return running is null ? Task.CompletedTask : Task.Run(async () => await running.DisposeAsync());
        }

        /// <summary>The switch in the Log tab is the one in the settings, only that it works at once.</summary>
        private void KeepLog(bool enabled)
        {
            if (this.settings.EnableLog != enabled)
            {
                this.settings = this.settings with { EnableLog = enabled };
                this.Settings.EnableLog = enabled;
                this.session?.UpdateLiveSettings(this.settings);
                this.SettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private TorrentSession CreateSession()
        {
            var descriptor = this.Descriptor with { TrackerUrl = this.TrackerUrl };
            var session = this.factory.Create(descriptor, this.settings, message =>
            {
                if (this.settings.EnableLog)
                {
                    this.Log.Enqueue(new Core.Logging.LogEntry(DateTimeOffset.Now, Core.Logging.LogLevel.Info, message));
                }
            });

            session.LogEmitted += (_, entry) => this.Log.Enqueue(entry);
            session.TrackerExchangeCompleted += (_, exchange) => this.Tracker.Enqueue(exchange);

            // What an earlier run still had to say must not pass for the state of the one started since.
            session.StateChanged += (_, state) => this.dispatcher.Post(() =>
            {
                if (ReferenceEquals(this.session, session))
                {
                    // First how far it has got, as the state unlocks Finished (%), and what is typed in there then has to stay.
                    var stats = session.Snapshot;
                    this.KeepResumePoint(stats);
                    this.State = state;
                    this.StopReason = stats.StopReason;
                }
            });
            session.Adjusted += (_, adjustment) => this.dispatcher.Post(() =>
            {
                if (ReferenceEquals(this.session, session))
                {
                    this.ApplyEngineAdjustment(adjustment);
                }
            });

            this.PeerIdInUse = session.Identity.PeerId;
            this.KeyInUse = session.Identity.Key;
            this.PortInUse = session.Identity.Port;
            return session;
        }

        /// <summary>
        /// Moves Finished (%) along with the download, so the next start carries on from the progress reached, as a
        /// real client does and 0.43 did: a completed torrent comes back as a seed instead of downloading it all again.
        /// Only a change this run made is written, so a value typed in after it stopped is kept. The session file gets
        /// it when the download completes or the torrent stops; until then it is saved every few minutes.
        /// </summary>
        private void KeepResumePoint(TorrentStats stats)
        {
            if (stats.ResumeFinishedPercent is { } reached && reached != this.appliedResumePercent)
            {
                this.appliedResumePercent = reached;
                this.settings = this.settings with { FinishedPercent = reached };
                this.Settings.FinishedPercent = (decimal)reached;
                this.resumePointUnsaved = true;
            }

            if (this.resumePointUnsaved && (this.settings.FinishedPercent >= 100 || !stats.IsRunning))
            {
                this.resumePointUnsaved = false;
                this.SettingsChanged?.Invoke(this, EventArgs.Empty);
            }
        }

        private void ApplyEngineAdjustment(EngineAdjustment adjustment)
        {
            if (adjustment.IntervalSeconds is { } interval)
            {
                this.settings = this.settings with { IntervalSeconds = interval };
                this.Settings.IntervalSeconds = interval;
            }

            this.SettingsChanged?.Invoke(this, EventArgs.Empty);
        }

        partial void OnStateChanged(TorrentSessionState value) => Settings.IsRunning = IsRunning;

        partial void OnDisplayNameChanged(string value) => Log.TorrentName = value;

        partial void OnTrackerUrlChanged(string value) => OnPropertyChanged(nameof(TrackerHost));
    }
}
