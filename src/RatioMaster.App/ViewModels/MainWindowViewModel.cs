namespace RatioMaster.App.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.Collections.Specialized;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Linq;
    using System.Threading;
    using System.Threading.Tasks;

    using Avalonia.Collections;
    using Avalonia.Threading;
    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using RatioMaster.App.Converters;
    using RatioMaster.App.Resources;
    using RatioMaster.App.Services;
    using RatioMaster.App.Services.Abstractions;
    using RatioMaster.App.ViewModels.Dialogs;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Settings;
    using RatioMaster.Core.Torrents;
    using RatioMaster.Core.Tracker;
    using RatioMaster.Core.Updates;

    /// <summary>How the torrent list is filtered.</summary>
    public enum TorrentFilter
    {
        All,
        Running,
        Stopped,
        Downloading,
        Seeding,
        Error,
    }

    /// <summary>The main window: the torrent list, all commands, the 1 Hz refresh and the status bar.</summary>
    public sealed partial class MainWindowViewModel : ViewModelBase
    {
        /// <summary>How long a session that could not be saved waits for the next try, which can hold up the window for a second.</summary>
        private const int SaveRetrySeconds = 60;

        /// <summary>How often the session is saved only for how far its downloads have got.</summary>
        private const int SaveProgressSeconds = 300;

        /// <summary>How often the local IP is looked up.</summary>
        private const int LocalIpSeconds = 10;

        private readonly TorrentSessionFactory factory;
        private readonly ISettingsStore settingsStore;
        private readonly IDialogService dialogs;
        private readonly IFileDialogService files;
        private readonly IClipboardService clipboard;
        private readonly IUrlLauncher launcher;
        private readonly INotificationService notifications;
        private readonly IUiDispatcher dispatcher;
        private readonly ILocalIpProvider localIp;
        private readonly UpdateChecker updateChecker;
        private readonly DispatcherTimer timer;

        /// <summary>
        /// The torrents of the last session that cannot be shown now but may be next time, because their .torrent files are on
        /// a drive that is not connected, or in use. They are saved with the others, or they would be gone for good.
        /// </summary>
        private readonly List<SessionEntry> outOfReach = [];

        /// <summary>The stops of removed torrents that are still announcing; quitting waits for them.</summary>
        private readonly List<Task> removals = [];

        private AppSettings settings;

        /// <summary>
        /// While rows are added in bulk, the numbering, the view refresh and the session save wait for the end of the
        /// batch instead of running once a row: adding a thousand torrents used to rewrite the session file a thousand
        /// times, each time with every row in it.
        /// </summary>
        private int deferredListChanges;

        /// <summary>
        /// Set when a torrent's settings changed, so the next tick saves the last session once for all of them: a
        /// thousand torrents completing, or stopping together, would otherwise each write the whole session.
        /// </summary>
        private bool sessionSaveDue;
        private bool sessionSaveFailed;
        private int secondsSinceSessionSave;
        private int secondsSinceLocalIp;

        /// <summary>The torrents the filter and the search let through when the list was last filtered.</summary>
        private HashSet<TorrentItemViewModel> listed = [];

        /// <summary>Set when the program is quitting. Its tray menu is there until the last torrent has said goodbye.</summary>
        private bool ending;

        private bool settingsSaveFailed;
        private bool stateChangeQueued;

        /// <summary>The day the times in the Log and Tracker tabs were written on; those of other days have their date.</summary>
        private DateTime today = DateTime.Today;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(HasSelection))]
        [NotifyCanExecuteChangedFor(nameof(RemoveSelectedCommand))]
        [NotifyCanExecuteChangedFor(nameof(RenameSelectedCommand))]
        [NotifyCanExecuteChangedFor(nameof(CopyInfoHashCommand))]
        [NotifyCanExecuteChangedFor(nameof(UseSelectedAsDefaultsCommand))]
        private TorrentItemViewModel? selectedTorrent;

        [ObservableProperty]
        private TorrentFilter filter = TorrentFilter.All;

        [ObservableProperty]
        private string searchText = string.Empty;

        [ObservableProperty]
        private bool isDetailsPaneVisible = true;

        [ObservableProperty]
        private string localIpText = "…";

        [ObservableProperty]
        private string statusSummary = string.Empty;

        /// <summary>What a screen reader calls the list: how many torrents are in it, which the filter and the search have a say in.</summary>
        [ObservableProperty]
        private string listSummary = string.Empty;

        [ObservableProperty]
        private string aggregateSpeeds = string.Empty;

        [ObservableProperty]
        private string? updateMessage;

        [ObservableProperty]
        private string trayToolTip = "RatioMaster.NET";

        public MainWindowViewModel(
            TorrentSessionFactory factory,
            ISettingsStore settingsStore,
            IDialogService dialogs,
            IFileDialogService files,
            IClipboardService clipboard,
            IUrlLauncher launcher,
            INotificationService notifications,
            IUiDispatcher dispatcher,
            ILocalIpProvider localIp,
            UpdateChecker updateChecker)
        {
            this.factory = factory;
            this.settingsStore = settingsStore;
            this.dialogs = dialogs;
            this.files = files;
            this.clipboard = clipboard;
            this.launcher = launcher;
            this.notifications = notifications;
            this.dispatcher = dispatcher;
            this.localIp = localIp;
            this.updateChecker = updateChecker;
            this.settings = settingsStore.Load();
            factory.Ports.Load(this.settings.ClientPorts);
            factory.Ports.Changed += (_, _) => dispatcher.Post(this.SaveClientPorts);

            this.TorrentsView = new DataGridCollectionView(this.Torrents) { Filter = this.FilterTorrent };
            this.Torrents.CollectionChanged += this.OnTorrentsChanged;

            this.timer = new DispatcherTimer(TimeSpan.FromSeconds(1), DispatcherPriority.Background, (_, _) => this.Tick());
            this.UpdateStatusSummary();
            this.UpdateListSummary();
        }

        /// <summary>Raised when the application should quit.</summary>
        public event EventHandler? ExitRequested;

        /// <summary>Raised when the window should be restored from the tray.</summary>
        public event EventHandler? RestoreRequested;

        public static IReadOnlyList<TorrentFilter> Filters { get; } = Enum.GetValues<TorrentFilter>();

        public ObservableCollection<TorrentItemViewModel> Torrents { get; } = [];

        public DataGridCollectionView TorrentsView { get; }

        /// <summary>Gets the rows selected in the grid; kept in step by the view.</summary>
        public List<TorrentItemViewModel> SelectedTorrents { get; } = [];

        public bool HasSelection => this.SelectedTorrent is not null;

        public bool HasTorrents => this.Torrents.Count > 0;

        /// <summary>Gets a value indicating whether any of the selected torrents is not running.</summary>
        public bool CanStartSelected { get; private set; }

        /// <summary>Gets a value indicating whether any of the selected torrents is running, so it can be stopped.</summary>
        public bool CanStopSelected { get; private set; }

        /// <summary>Gets a value indicating whether an update can be asked for any of the selected torrents.</summary>
        public bool CanUpdateSelected { get; private set; }

        public bool CanStartAny { get; private set; }

        public bool CanStopAny { get; private set; }

        public bool CanUpdateAny { get; private set; }

        public string VersionText => "v" + AppVersion.Public;

        public AppSettings Settings => this.settings;

        /// <summary>Gets the torrents the filter lets through. Only one of them may be selected, as that is what the commands work on.</summary>
        private IEnumerable<TorrentItemViewModel> Shown => this.TorrentsView.OfType<TorrentItemViewModel>();

        private bool CanShowAbout => !this.ending;

        private IReadOnlyList<TorrentItemViewModel> Targets =>
            this.SelectedTorrents.Count > 0 ? this.SelectedTorrents : this.SelectedTorrent is { } one ? [one] : [];

        /// <summary>Loads settings, restores the last session and checks for updates.</summary>
        public async Task InitializeAsync()
        {
            LogTimeConverter.Use24HourTime = this.settings.Use24HourTime;
            this.IsDetailsPaneVisible = this.settings.ShowDetailsPane;

            // Before anything that waits: until the torrents are back, quitting would save a session without them.
            if (this.settingsStore.LoadError is { } error)
            {
                this.notifications.ShowWarning(Strings.CouldNotReadSettings, Describe(error));
            }

            if (this.settings.RestoreLastSessionOnStartup)
            {
                if (this.settingsStore.LoadLastSession(out var problem) is { } session)
                {
                    this.RestoreSession(FindTorrents(session), startImmediately: false, isLastSession: true);
                }
                else if (problem is not null)
                {
                    this.notifications.ShowWarning(Strings.CouldNotLoadSession, Describe(problem));
                }
            }

            this.timer.Start();
            await this.UpdateLocalIpAsync();
            if (this.settings.CheckForUpdatesOnStartup)
            {
                await this.CheckForUpdatesAsync(quiet: true);
            }
        }

        /// <summary>Called by the view when the grid selection changes.</summary>
        public void SetSelection(IEnumerable<TorrentItemViewModel> selection)
        {
            this.SelectedTorrents.Clear();
            this.SelectedTorrents.AddRange(selection);
            this.OnPropertyChanged(nameof(this.HasSelection));
            this.UpdateCommands();
        }

        /// <summary>Adds torrents from paths, showing the Add dialog unless the user turned it off.</summary>
        public Task AddTorrentsAsync(IReadOnlyList<string> paths, bool forceDialog) => this.AddTorrentsAsync(paths, forceDialog, this.settings);

        /// <summary>
        /// Adds torrents with the settings from when the user chose them. Looking through a folder and reading the files can take
        /// a while, and what is changed meanwhile is meant for the next ones.
        /// </summary>
        public async Task AddTorrentsAsync(IReadOnlyList<string> paths, bool forceDialog, AppSettings chosenWith)
        {
            if (paths.Count == 0)
            {
                return;
            }

            this.RememberTorrentDirectory(paths[0]);

            var defaults = chosenWith.DefaultTorrentSettings;
            var startImmediately = chosenWith.StartTorrentsImmediately;
            if (chosenWith.AddTorrentsWithoutDialog && !forceDialog)
            {
                await this.AddDirectlyAsync(paths, defaults, startImmediately);
                return;
            }

            var editor = new TorrentSettingsViewModel(this.factory.Catalog, this.factory, defaults);
            var dialog = new AddTorrentViewModel(editor, this.files, defaults, startImmediately);
            await dialog.AddFilesAsync(paths);
            if (this.ending)
            {
                // Reading them took until after the user chose Exit, and a dialog would bring the window back.
                return;
            }

            var requests = await this.dialogs.ShowAsync(dialog);
            if (requests is null)
            {
                return;
            }

            var inList = this.ListKeys();
            var skipped = 0;
            var toStart = new List<TorrentItemViewModel>();
            this.deferredListChanges++;
            try
            {
                foreach (var request in requests)
                {
                    if (!inList.Add(ListKey(request.Descriptor.InfoHash, request.Descriptor.TrackerUrl)))
                    {
                        skipped++;
                        continue;
                    }

                    var item = this.CreateItem(request.Descriptor, request.Settings, request.DisplayName);
                    this.AddByHand(item);
                    if (request.StartImmediately)
                    {
                        toStart.Add(item);
                    }
                }

                this.StartTorrents(toStart);
            }
            finally
            {
                this.EndListChanges();
            }

            this.ReportAlreadyInList(skipped);
            this.SelectedTorrent ??= this.Shown.LastOrDefault();
        }

        /// <summary>
        /// Handles files dropped on the window or given to the program when it is started: torrents, and folders of them, are
        /// added, sessions are offered for loading.
        /// </summary>
        public async Task OpenFilesAsync(IReadOnlyList<string> paths)
        {
            var chosenWith = this.settings;
            var folders = await Task.Run(() => paths.Where(Directory.Exists).ToList());
            var torrents = paths.Where(p => p.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase)).Except(folders).ToList();
            var sessions = paths.Where(p => p.EndsWith(".session", StringComparison.OrdinalIgnoreCase)).Except(folders).ToList();
            if (folders.Count + torrents.Count + sessions.Count == 0 && paths.Count > 0)
            {
                this.notifications.ShowWarning(Strings.CouldNotAddTorrent, Strings.EmptyHint);
                return;
            }

            foreach (var folder in folders)
            {
                torrents.AddRange(await this.FindTorrentsAsync(folder));
            }

            if (torrents.Count > 0)
            {
                await this.AddTorrentsAsync(torrents, forceDialog: false, chosenWith);
            }

            foreach (var session in sessions)
            {
                if (this.ending)
                {
                    return;
                }

                var choice = await this.dialogs.ChooseAsync(
                    Strings.LoadSession,
                    string.Format(CultureInfo.CurrentCulture, Strings.LoadSessionQuestion, Path.GetFileName(session)),
                    [
                        new DialogButton(Strings.ButtonLoad, "load", IsDefault: true),
                        new DialogButton(Strings.ButtonLoadAndStart, "start"),
                        new DialogButton(Strings.ButtonCancel, "cancel", IsCancel: true),
                    ]);

                if (choice is "load" or "start")
                {
                    await this.OpenSessionAsync(session, startImmediately: choice == "start");
                }
            }
        }

        /// <summary>Stops every torrent (sending the stopped announce) and persists state. Called when quitting.</summary>
        public async Task ShutdownAsync(TimeSpan timeout)
        {
            this.BeginEnding();

            // Before the files, as in ShutdownNow.
            using var cts = new CancellationTokenSource(timeout);
            var stops = this.Torrents.Select(async t =>
            {
                try
                {
                    await t.StopAsync();
                    await t.DisposeSessionAsync();
                }
                catch (Exception)
                {
                    // Never block quitting on a stubborn tracker.
                }
            }).ToList();

            this.SaveLastSession();
            this.SaveSettings();

            try
            {
                await Task.WhenAll([.. stops, .. this.removals]).WaitAsync(cts.Token);
            }
            finally
            {
                // Once more with where each torrent got to, as the timer that saves changes is off by now, and also when
                // a tracker that does not answer kept a stop waiting past the timeout.
                foreach (var torrent in this.Torrents)
                {
                    torrent.Refresh();
                }

                this.SaveLastSession();
            }
        }

        /// <summary>
        /// The same as <see cref="ShutdownAsync"/> for when the system ends the program: holds up the calling (UI) thread
        /// until every torrent has said goodbye to its tracker, or the time is up.
        /// </summary>
        public void ShutdownNow(TimeSpan timeout)
        {
            this.BeginEnding();

            // The trackers first: the system waits only a few seconds, and when it ends all programs at once the disk can be
            // so busy that writing the files takes as long.
            var started = Stopwatch.GetTimestamp();
            Task[] stops = [.. this.Torrents.Select(t => t.StopInBackgroundAsync()), .. this.removals];
            this.SaveLastSession();
            this.SaveSettings();
            try
            {
                var left = timeout - Stopwatch.GetElapsedTime(started);
                Task.WaitAll(stops, left > TimeSpan.Zero ? left : TimeSpan.Zero);
            }
            catch (AggregateException)
            {
                // A stop that failed is as good as one that worked: the program ends either way.
            }

            foreach (var torrent in this.Torrents)
            {
                torrent.Refresh();
            }

            this.SaveLastSession();
        }

        /// <summary>Replaces the settings (used after the settings dialog and by the window for placement).</summary>
        public void ApplySettings(AppSettings settings)
        {
            this.settings = settings;
            this.SaveSettings();
        }

        /// <summary>Refreshes the rows, the status bar and the tray once a second, and saves the session when it changed.</summary>
        internal void Tick()
        {
            long up = 0, down = 0;
            var running = 0;
            var downloading = false;
            foreach (var torrent in this.Torrents)
            {
                torrent.Refresh();
                if (torrent.IsRunning)
                {
                    running++;
                    up += torrent.UploadRate;
                    down += torrent.DownloadRate;
                    downloading |= torrent.Progress < 100;
                }
            }

            this.AggregateSpeeds = $"↑ {Formatting.Speed(up)}   ↓ {Formatting.Speed(down)}";
            this.StatusSummary = string.Format(CultureInfo.CurrentCulture, Strings.StatusTorrents, this.Torrents.Count, running);
            this.TrayToolTip = this.BuildTrayToolTip(running, up, down);
            this.FollowStateChanges();
            this.UpdateListSummary();

            if (++this.secondsSinceLocalIp >= LocalIpSeconds)
            {
                _ = this.UpdateLocalIpAsync();
            }

            if (this.today != DateTime.Today)
            {
                this.today = DateTime.Today;
                this.WriteTimesAgain();
            }

            this.secondsSinceSessionSave++;
            if (this.sessionSaveDue
                ? !this.sessionSaveFailed || this.secondsSinceSessionSave >= SaveRetrySeconds
                : downloading && this.secondsSinceSessionSave >= SaveProgressSeconds)
            {
                this.SaveLastSession();
            }
        }

        /// <summary>
        /// Stops torrents side by side rather than one after another: each stop waits for its stopped announce,
        /// which can take a minute on a tracker that does not answer.
        /// </summary>
        private static Task StopAllOfAsync(IEnumerable<TorrentItemViewModel> torrents) =>
            Task.WhenAll(torrents.Where(t => t.IsRunning).ToList().Select(t => t.StopAsync()));

        private static string ListKey(byte[] infoHash, string trackerUrl) => Convert.ToHexString(infoHash) + " " + TrackerUrl.ForRequest(trackerUrl);

        /// <summary>Saves torrents as a session. Returns what is in the file then.</summary>
        private static string Save(string path, IEnumerable<TorrentItemViewModel> torrents)
        {
            var content = SessionFile.Serialize(new SessionDocument { Torrents = [.. torrents.Select(t => t.ToSessionEntry())] });
            ConfigFile.Write(path, content);
            return content;
        }

        private static bool CanBeStarted(TorrentItemViewModel torrent) => !torrent.IsRunning && torrent.State != TorrentSessionState.Stopping;

        /// <summary>Says what is wrong with a file, and where the copy of it is when there is one.</summary>
        private static string Describe(FileProblem problem) => problem.Copy is { } copy
            ? string.Format(CultureInfo.CurrentCulture, Strings.UnreadableFileKept, problem.Message, Path.GetFileName(copy))
            : problem.Message;

        private static List<FoundTorrent> FindTorrents(SessionDocument session) =>
            [.. session.Torrents.Select(entry => new FoundTorrent(entry, FindTorrent(entry, out var isOutOfReach), isOutOfReach))];

        /// <summary>
        /// Gets the torrent of a session entry: from the entry itself, or from its .torrent file for a session saved before
        /// 1.4. Null when there is neither; <paramref name="isOutOfReach"/> tells whether the file may be there another time.
        /// </summary>
        private static TorrentDescriptor? FindTorrent(SessionEntry entry, out bool isOutOfReach)
        {
            isOutOfReach = false;
            var torrent = TorrentDescriptor.FromSession(entry);
            if (torrent is null && entry.TorrentPath is { Length: > 0 } path)
            {
                if (!File.Exists(path))
                {
                    isOutOfReach = IsDriveGone(path);
                    return null;
                }

                try
                {
                    torrent = TorrentDescriptor.FromFile(TorrentFile.Load(path), string.IsNullOrWhiteSpace(entry.TrackerUrl) ? null : entry.TrackerUrl);
                }
                catch (TorrentFormatException ex)
                {
                    // Something else has the file open, or the user may not read it, unless it is damaged.
                    isOutOfReach = ex.InnerException is IOException or UnauthorizedAccessException;
                }
            }

            return torrent;
        }

        /// <summary>
        /// Gets whether a file is missing because its drive is not connected, and not because it was deleted: the folder is
        /// missing as well, or it is empty, as a folder is where a drive appears on Linux.
        /// </summary>
        private static bool IsDriveGone(string path)
        {
            try
            {
                return Path.GetDirectoryName(path) is { Length: > 0 } folder && (!Directory.Exists(folder) || !Directory.EnumerateFileSystemEntries(folder).Any());
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }

        /// <summary>Shows the IP the computer has now: it can get into another network, or start the program before it is in one.</summary>
        private async Task UpdateLocalIpAsync()
        {
            this.secondsSinceLocalIp = 0;
            this.LocalIpText = await Task.Run(async () => await this.localIp.GetLocalIpAsync());
        }

        private void BeginEnding()
        {
            this.timer.Stop();
            this.ending = true;
            this.UpdateCommands();
            this.ShowAboutCommand.NotifyCanExecuteChanged();
        }

        private string BuildTrayToolTip(int running, long up, long down)
        {
            var header = string.Format(CultureInfo.CurrentCulture, Strings.TrayTooltip, running, Formatting.Speed(up), Formatting.Speed(down));
            if (!this.settings.ShowTorrentListInTrayTooltip || this.Torrents.Count == 0)
            {
                return header;
            }

            var lines = this.Torrents.Take(10).Select(t => $"{t.DisplayName} — {t.StatusText}");
            return header + Environment.NewLine + string.Join(Environment.NewLine, lines);
        }

        private void UpdateStatusSummary()
        {
            this.StatusSummary = string.Format(CultureInfo.CurrentCulture, Strings.StatusTorrents, this.Torrents.Count, 0);
            this.AggregateSpeeds = $"↑ {Formatting.Speed(0)}   ↓ {Formatting.Speed(0)}";
        }

        private void UpdateListSummary() =>
            this.ListSummary = string.Format(CultureInfo.CurrentCulture, Strings.StatusTorrents, this.listed.Count, this.listed.Count(t => t.IsRunning));

        private void OnTorrentsChanged(object? sender, NotifyCollectionChangedEventArgs e)
        {
            if (this.deferredListChanges == 0)
            {
                this.ApplyListChange();
            }
        }

        private void EndListChanges()
        {
            if (--this.deferredListChanges == 0)
            {
                this.ApplyListChange();
            }
        }

        private void ApplyListChange()
        {
            for (var i = 0; i < this.Torrents.Count; i++)
            {
                this.Torrents[i].Index = i + 1;
            }

            this.OnPropertyChanged(nameof(this.HasTorrents));
            this.SaveSessionCommand.NotifyCanExecuteChanged();
            this.StopAllAndSaveSessionCommand.NotifyCanExecuteChanged();
            this.SetUploadSpeedForAllCommand.NotifyCanExecuteChanged();
            this.SetDownloadSpeedForAllCommand.NotifyCanExecuteChanged();
            this.ClearAllLogsCommand.NotifyCanExecuteChanged();
            this.RefreshView();
            this.UpdateCommands();
            this.SaveLastSession();
        }

        private void RefreshView()
        {
            this.TorrentsView.Refresh();
            this.listed = this.Torrents.Where(this.FilterTorrent).ToHashSet();
            this.UpdateListSummary();
        }

        /// <summary>
        /// Brings the filtered list and the commands in line with the states of the torrents: a list of the running ones must
        /// lose a torrent that stops, and a Stop button must not wait for the next second.
        /// </summary>
        private void FollowStateChanges()
        {
            if ((this.Filter != TorrentFilter.All || this.SearchText.Length > 0)
                && this.Torrents.Any(t => this.FilterTorrent(t) != this.listed.Contains(t)))
            {
                this.RefreshView();
            }

            this.UpdateCommands();
        }

        /// <summary>Writes the times in the open Log and Tracker tabs again; the others get theirs when they are shown.</summary>
        private void WriteTimesAgain()
        {
            this.SelectedTorrent?.Log.Rebuild();
            this.SelectedTorrent?.Tracker.Rebuild();
        }

        /// <summary>Follows a change of state once for all the torrents that change together.</summary>
        private void OnTorrentStateChanged()
        {
            if (!this.stateChangeQueued)
            {
                this.stateChangeQueued = true;
                this.dispatcher.Post(() =>
                {
                    this.stateChangeQueued = false;
                    this.FollowStateChanges();
                });
            }
        }

        private void UpdateCommands()
        {
            var canStart = this.Targets.Any(CanBeStarted);
            if (canStart != this.CanStartSelected)
            {
                this.CanStartSelected = canStart;
                this.StartSelectedCommand.NotifyCanExecuteChanged();
            }

            var canStop = this.Targets.Any(t => t.IsRunning);
            if (canStop != this.CanStopSelected)
            {
                this.CanStopSelected = canStop;
                this.StopSelectedCommand.NotifyCanExecuteChanged();
            }

            var canUpdate = this.Targets.Any(t => t.CanUpdate);
            if (canUpdate != this.CanUpdateSelected)
            {
                this.CanUpdateSelected = canUpdate;
                this.UpdateSelectedCommand.NotifyCanExecuteChanged();
            }

            var canStartAny = !this.ending && this.Torrents.Any(CanBeStarted);
            if (canStartAny != this.CanStartAny)
            {
                this.CanStartAny = canStartAny;
                this.StartAllCommand.NotifyCanExecuteChanged();
            }

            var canStopAny = this.Torrents.Any(t => t.IsRunning);
            if (canStopAny != this.CanStopAny)
            {
                this.CanStopAny = canStopAny;
                this.StopAllCommand.NotifyCanExecuteChanged();
            }

            var canUpdateAny = this.Torrents.Any(t => t.CanUpdate);
            if (canUpdateAny != this.CanUpdateAny)
            {
                this.CanUpdateAny = canUpdateAny;
                this.UpdateAllCommand.NotifyCanExecuteChanged();
            }
        }

        private bool FilterTorrent(object item)
        {
            if (item is not TorrentItemViewModel torrent)
            {
                return false;
            }

            var matchesFilter = this.Filter switch
            {
                TorrentFilter.Running => torrent.IsRunning,
                TorrentFilter.Stopped => !torrent.IsRunning,

                // Not by the state itself, which is Updating for a moment with every announce.
                TorrentFilter.Downloading => torrent.IsRunning && torrent.Progress < 100,
                TorrentFilter.Seeding => torrent.IsRunning && torrent.Progress >= 100,
                TorrentFilter.Error => torrent.State == TorrentSessionState.Error,
                _ => true,
            };

            if (!matchesFilter)
            {
                return false;
            }

            return this.SearchText.Length == 0
                || torrent.DisplayName.Contains(this.SearchText, StringComparison.OrdinalIgnoreCase)
                || torrent.TrackerUrl.Contains(this.SearchText, StringComparison.OrdinalIgnoreCase);
        }

        partial void OnSelectedTorrentChanged(TorrentItemViewModel? value) => UpdateCommands();

        partial void OnFilterChanged(TorrentFilter value) => RefreshView();

        partial void OnIsDetailsPaneVisibleChanged(bool value) => ApplySettings(settings with { ShowDetailsPane = value });

        partial void OnSearchTextChanged(string value) => RefreshView();

        // ---- Adding torrents -------------------------------------------------

        [RelayCommand]
        private async Task AddTorrentAsync()
        {
            var paths = await this.files.PickTorrentFilesAsync(this.settings.LastTorrentDirectory);
            if (paths.Count > 0)
            {
                await this.AddTorrentsAsync(paths, forceDialog: false);
            }
        }

        /// <summary>
        /// Adds every torrent in a folder: the way to add hundreds at once on a desktop whose file picker cannot pass
        /// that many back (issue #57).
        /// </summary>
        [RelayCommand]
        private async Task AddFolderAsync()
        {
            var folder = await this.files.PickFolderAsync(this.settings.LastTorrentDirectory);
            if (folder is null)
            {
                return;
            }

            var chosenWith = this.settings;
            await this.AddTorrentsAsync(await this.FindTorrentsAsync(folder), forceDialog: false, chosenWith);
        }

        /// <summary>Finds the torrents in a folder, and says so when there are none or it cannot be read.</summary>
        private async Task<IReadOnlyList<string>> FindTorrentsAsync(string folder)
        {
            try
            {
                var paths = await Task.Run(() => TorrentFolder.FindTorrentFiles(folder));
                if (paths.Count == 0)
                {
                    this.notifications.ShowWarning(Strings.CouldNotAddTorrent, string.Format(CultureInfo.CurrentCulture, Strings.NoTorrentsInFolder, folder));
                }

                return paths;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.notifications.ShowWarning(Strings.CouldNotAddTorrent, ex.Message);
                return [];
            }
        }

        private async Task AddDirectlyAsync(IReadOnlyList<string> paths, TorrentSettings defaults, bool startImmediately)
        {
            var (descriptors, problems) = await TorrentReader.ReadAsync(paths, file => TorrentDescriptor.FromFile(file));
            var inList = this.ListKeys();
            var skipped = 0;
            var added = new List<TorrentItemViewModel>();
            this.deferredListChanges++;
            try
            {
                foreach (var descriptor in descriptors)
                {
                    if (!inList.Add(ListKey(descriptor.InfoHash, descriptor.TrackerUrl)))
                    {
                        skipped++;
                        continue;
                    }

                    var item = this.CreateItem(descriptor, defaults, descriptor.Name);
                    this.AddByHand(item);
                    added.Add(item);
                }

                if (startImmediately)
                {
                    this.StartTorrents(added);
                }
            }
            finally
            {
                this.EndListChanges();
            }

            this.ReportProblems(Strings.CouldNotAddTorrent, problems);
            this.ReportAlreadyInList(skipped);
            this.SelectedTorrent ??= this.Shown.LastOrDefault();
        }

        /// <summary>
        /// Adds a torrent the user has chosen. It takes the place of the one out of reach that was made from the same file,
        /// which would come back as well with the next start. There can be several, each with a tracker of its own.
        /// </summary>
        private void AddByHand(TorrentItemViewModel item)
        {
            // A path in other letters can be another file, on macOS as well, and one torrent too many does less harm than a lost one.
            var sameFile = this.outOfReach.FindAll(entry => entry.TorrentPath == item.Descriptor.FilePath);
            var same = sameFile.Count == 1
                ? sameFile[0]
                : sameFile.Find(entry => entry.TrackerUrl is { } url && TrackerUrl.ForRequest(url) == TrackerUrl.ForRequest(item.TrackerUrl));
            if (same is not null)
            {
                this.outOfReach.Remove(same);
            }

            this.Torrents.Add(item);
        }

        /// <summary>
        /// Gets the torrents in the list, each by its info hash and tracker. A real client holds a torrent only once, and
        /// two rows announcing one torrent to one tracker look like two peers of the same user: adding a folder again,
        /// or loading a session twice, used to put every torrent in it into the list a second time.
        /// </summary>
        private HashSet<string> ListKeys() => this.Torrents.Select(t => ListKey(t.Descriptor.InfoHash, t.TrackerUrl)).ToHashSet(StringComparer.Ordinal);

        private void ReportAlreadyInList(int skipped)
        {
            if (skipped > 0)
            {
                this.notifications.ShowInformation(Strings.PickAddTorrents, string.Format(CultureInfo.CurrentCulture, Strings.AlreadyInList, skipped));
            }
        }

        /// <summary>Shows problems with several torrents in one toast, as only a few fit on the window.</summary>
        private void ReportProblems(string title, List<string> problems)
        {
            if (problems.Count > 0)
            {
                this.notifications.ShowWarning(title, Formatting.FirstLines(problems));
            }
        }

        private TorrentItemViewModel CreateItem(TorrentDescriptor descriptor, TorrentSettings settings, string displayName)
        {
            var item = new TorrentItemViewModel(descriptor, settings, displayName, this.factory, this.dispatcher, this.clipboard, this.files, this.notifications);
            item.RemoveRequested += async (s, _) => await this.RemoveAsync([(TorrentItemViewModel)s!]);
            item.SettingsChanged += (_, _) => this.sessionSaveDue = true;
            item.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(TorrentItemViewModel.State))
                {
                    this.OnTorrentStateChanged();
                }
            };
            return item;
        }

        /// <summary>Saves the settings; a folder that cannot be written to is reported once, not with every change.</summary>
        private void SaveSettings()
        {
            try
            {
                this.settingsStore.Save(this.settings);
                this.settingsSaveFailed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                if (!this.settingsSaveFailed)
                {
                    this.settingsSaveFailed = true;
                    this.notifications.ShowWarning(Strings.CouldNotSave, ex.Message);
                }
            }
        }

        /// <summary>Saves the port a client just got, so that its torrents announce the same one after a restart.</summary>
        private void SaveClientPorts()
        {
            this.settings = this.settings with { ClientPorts = this.factory.Ports.Snapshot() };
            this.SaveSettings();
        }

        private void RememberTorrentDirectory(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && directory != this.settings.LastTorrentDirectory)
            {
                this.settings = this.settings with { LastTorrentDirectory = directory };
                this.SaveSettings();
            }
        }

        // ---- Per-torrent commands -------------------------------------------

        /// <summary>Starts torrents; those whose settings are not complete are named instead of being left out in silence.</summary>
        private void StartTorrents(IEnumerable<TorrentItemViewModel> torrents)
        {
            if (this.ending)
            {
                return;
            }

            var problems = new List<string>();
            foreach (var torrent in torrents.Where(CanBeStarted).ToList())
            {
                if (torrent.CanStart)
                {
                    torrent.Start();
                }
                else
                {
                    problems.Add($"{torrent.DisplayName}: {torrent.Settings.ValidationMessage}");
                }
            }

            this.ReportProblems(Strings.CouldNotStartTorrent, problems);
        }

        [RelayCommand(CanExecute = nameof(CanStartSelected))]
        private void StartSelected() => this.StartTorrents(this.Targets);

        // A torrent whose tracker does not answer takes a while to stop, and the others can be stopped meanwhile.
        [RelayCommand(CanExecute = nameof(CanStopSelected), AllowConcurrentExecutions = true)]
        private async Task StopSelectedAsync() => await StopAllOfAsync(this.Targets);

        [RelayCommand(CanExecute = nameof(CanUpdateSelected))]
        private void UpdateSelected()
        {
            foreach (var torrent in this.Targets.Where(t => t.CanUpdate))
            {
                torrent.UpdateNow();
            }
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task RemoveSelectedAsync() => await this.RemoveAsync(this.Targets.ToList());

        /// <summary>
        /// Removes torrents after asking. They leave the list at once, as in a real client; their trackers are told in the
        /// background, which can take a while with one that does not answer.
        /// </summary>
        private async Task RemoveAsync(IReadOnlyList<TorrentItemViewModel> targets)
        {
            if (targets.Count == 0 || !await this.ConfirmRemovalAsync(targets))
            {
                return;
            }

            this.removals.RemoveAll(stop => stop.IsCompleted);
            this.deferredListChanges++;
            try
            {
                foreach (var torrent in targets)
                {
                    this.removals.Add(torrent.DisposeInBackgroundAsync());
                    this.Torrents.Remove(torrent);
                    this.SelectedTorrents.Remove(torrent);
                }

                // The list selects the row after a removed one by itself.
                if (this.SelectedTorrent is { } selected && targets.Contains(selected))
                {
                    this.SelectedTorrent = this.Shown.FirstOrDefault();
                }
            }
            finally
            {
                this.EndListChanges();
            }
        }

        /// <summary>One question for the whole selection, mentioning how many torrents will be stopped first.</summary>
        private Task<bool> ConfirmRemovalAsync(IReadOnlyList<TorrentItemViewModel> targets)
        {
            var running = targets.Count(t => t.IsRunning);
            string message;
            if (targets.Count == 1)
            {
                message = string.Format(CultureInfo.CurrentCulture, Strings.RemoveOneQuestion, targets[0].DisplayName);
                if (running > 0)
                {
                    message += " " + Strings.RemoveOneRunning;
                }
            }
            else
            {
                message = string.Format(CultureInfo.CurrentCulture, Strings.RemoveManyQuestion, targets.Count);
                message += running switch
                {
                    0 => string.Empty,
                    1 => " " + Strings.RemoveManyOneRunning,
                    _ => " " + string.Format(CultureInfo.CurrentCulture, Strings.RemoveManySomeRunning, running),
                };
            }

            return this.dialogs.ConfirmAsync(
                targets.Count == 1 ? Strings.RemoveTorrentTitle : Strings.RemoveTorrentsTitle,
                message,
                Strings.CommandRemove);
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task RenameSelectedAsync()
        {
            if (this.SelectedTorrent is not { } torrent)
            {
                return;
            }

            var name = await this.dialogs.PromptAsync(Strings.RenameTitle, Strings.RenameLabel, torrent.DisplayName);
            if (!string.IsNullOrWhiteSpace(name))
            {
                torrent.DisplayName = name;
                this.SaveLastSession();
            }
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private async Task CopyInfoHashAsync()
        {
            if (this.SelectedTorrent is { } torrent)
            {
                await this.clipboard.SetTextAsync(torrent.InfoHashHex);
            }
        }

        [RelayCommand(CanExecute = nameof(HasSelection))]
        private void UseSelectedAsDefaults()
        {
            if (this.SelectedTorrent is not { } torrent)
            {
                return;
            }

            // A torrent's Finished (%) follows its download, so it is not a setting to pass on to new torrents: a
            // completed one would make every new torrent start as a seed that never downloaded anything.
            var defaults = torrent.CurrentSettings with { FinishedPercent = this.settings.DefaultTorrentSettings.FinishedPercent };
            this.settings = this.settings with { DefaultTorrentSettings = defaults };
            this.SaveSettings();
            this.notifications.ShowInformation(Strings.DefaultsUpdatedTitle, Strings.DefaultsUpdatedMessage);
        }

        // ---- Bulk commands ---------------------------------------------------

        [RelayCommand(CanExecute = nameof(CanStartAny))]
        private void StartAll() => this.StartTorrents(this.Torrents);

        [RelayCommand(CanExecute = nameof(CanStopAny), AllowConcurrentExecutions = true)]
        private async Task StopAllAsync() => await StopAllOfAsync(this.Torrents);

        [RelayCommand(CanExecute = nameof(CanUpdateAny))]
        private void UpdateAll()
        {
            foreach (var torrent in this.Torrents.Where(t => t.CanUpdate))
            {
                torrent.UpdateNow();
            }
        }

        [RelayCommand(CanExecute = nameof(HasTorrents))]
        private void ClearAllLogs()
        {
            foreach (var torrent in this.Torrents)
            {
                torrent.Log.ClearCommand.Execute(null);
            }
        }

        [RelayCommand(CanExecute = nameof(HasTorrents))]
        private async Task SetUploadSpeedForAllAsync() => await this.SetSpeedForAllAsync(upload: true);

        [RelayCommand(CanExecute = nameof(HasTorrents))]
        private async Task SetDownloadSpeedForAllAsync() => await this.SetSpeedForAllAsync(upload: false);

        private async Task SetSpeedForAllAsync(bool upload)
        {
            var current = (this.SelectedTorrent ?? this.Torrents.FirstOrDefault())?.CurrentSettings ?? this.settings.DefaultTorrentSettings;
            var answer = await this.dialogs.PromptNumberAsync(
                upload ? Strings.SetUploadSpeedTitle : Strings.SetDownloadSpeedTitle,
                upload ? Strings.SetUploadSpeedLabel : Strings.SetDownloadSpeedLabel,
                (upload ? current.UploadRateBytes : current.DownloadRateBytes) / 1024m);
            if (answer is not { } kb)
            {
                return;
            }

            foreach (var torrent in this.Torrents)
            {
                torrent.SetSpeeds(upload ? kb : null, upload ? null : kb);
            }

            this.SaveLastSession();
        }

        // ---- Sessions --------------------------------------------------------

        [RelayCommand]
        private async Task LoadSessionAsync() => await this.LoadSessionAsync(startImmediately: false);

        [RelayCommand]
        private async Task LoadSessionAndStartAsync() => await this.LoadSessionAsync(startImmediately: true);

        private async Task LoadSessionAsync(bool startImmediately)
        {
            var path = await this.files.PickSessionFileAsync(this.settings.LastSessionDirectory);
            if (path is not null)
            {
                this.RememberSessionDirectory(path);
                await this.OpenSessionAsync(path, startImmediately);
            }
        }

        private async Task OpenSessionAsync(string path, bool startImmediately)
        {
            List<FoundTorrent> torrents;
            try
            {
                // For one from before 1.4, the .torrent files are read as well.
                torrents = await Task.Run(() => FindTorrents(SessionFile.Load(path)));
            }
            catch (Exception ex)
            {
                this.notifications.ShowWarning(Strings.CouldNotLoadSession, ex.Message);
                return;
            }

            this.RestoreSession(torrents, startImmediately, isLastSession: false);
        }

        [RelayCommand(CanExecute = nameof(HasTorrents))]
        private async Task SaveSessionAsync() => await this.SaveSessionAsync(stopFirst: false);

        [RelayCommand(CanExecute = nameof(HasTorrents))]
        private async Task StopAllAndSaveSessionAsync() => await this.SaveSessionAsync(stopFirst: true);

        private async Task SaveSessionAsync(bool stopFirst)
        {
            var path = await this.files.SaveSessionFileAsync("ratiomaster.session", this.settings.LastSessionDirectory);
            if (path is null)
            {
                return;
            }

            this.RememberSessionDirectory(path);

            // The torrents that are in the list now. Saying goodbye to a tracker that does not answer takes a minute, in which
            // the user can remove them or close the program; that is why they are saved before it, too.
            var torrents = this.Torrents.ToList();
            string? saved = null;
            if (stopFirst)
            {
                var stops = StopAllOfAsync(torrents);
                try
                {
                    saved = Save(path, torrents);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // It is tried again when they have stopped, and told when that does not work either.
                }

                await stops;
            }

            try
            {
                if (saved is not null && File.Exists(path) && ConfigFile.Read(path) != saved)
                {
                    // Another list was saved there meanwhile, in this window or on another computer.
                    return;
                }

                Save(path, torrents);
                this.notifications.ShowInformation(Strings.SessionSaved, Path.GetFileName(path));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.notifications.ShowWarning(Strings.CouldNotSave, ex.Message);
            }
        }

        private void RememberSessionDirectory(string path)
        {
            var directory = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(directory) && directory != this.settings.LastSessionDirectory)
            {
                this.settings = this.settings with { LastSessionDirectory = directory };
                this.SaveSettings();
            }
        }

        private void RestoreSession(List<FoundTorrent> torrents, bool startImmediately, bool isLastSession)
        {
            var inList = this.ListKeys();
            var loaded = new List<TorrentItemViewModel>();
            var skipped = 0;
            var missing = 0;
            this.deferredListChanges++;
            try
            {
                foreach (var (entry, descriptor, isOutOfReach) in torrents)
                {
                    if (descriptor is null)
                    {
                        // Told once and not with every start: the drive may never come back.
                        missing += isLastSession && isOutOfReach && entry.ReportedMissing == true ? 0 : 1;
                        if (isLastSession && isOutOfReach)
                        {
                            this.outOfReach.Add(entry with { ReportedMissing = true });
                        }

                        continue;
                    }

                    if (!inList.Add(ListKey(descriptor.InfoHash, descriptor.TrackerUrl)))
                    {
                        skipped++;
                        continue;
                    }

                    var item = this.CreateItem(descriptor, entry.Settings, string.IsNullOrWhiteSpace(entry.Name) ? descriptor.Name : entry.Name);
                    this.Torrents.Add(item);
                    loaded.Add(item);
                }

                if (startImmediately)
                {
                    this.StartTorrents(loaded);
                }
            }
            finally
            {
                this.EndListChanges();
            }

            this.ReportAlreadyInList(skipped);
            this.SelectedTorrent ??= this.Shown.FirstOrDefault();

            if (missing > 0)
            {
                this.notifications.ShowWarning(
                    Strings.SessionLoaded,
                    string.Format(CultureInfo.CurrentCulture, Strings.SessionLoadedWithMissingMessage, loaded.Count, missing));
            }
            else if (!isLastSession)
            {
                this.notifications.ShowInformation(
                    Strings.SessionLoaded,
                    string.Format(CultureInfo.CurrentCulture, Strings.SessionLoadedMessage, loaded.Count));
            }
        }

        private void SaveLastSession()
        {
            if (this.deferredListChanges > 0)
            {
                return;
            }

            this.sessionSaveDue = false;
            this.secondsSinceSessionSave = 0;
            try
            {
                this.settingsStore.SaveLastSession(new SessionDocument { Torrents = [.. this.Torrents.Select(t => t.ToSessionEntry()), .. this.outOfReach] });
                this.sessionSaveFailed = false;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                this.sessionSaveDue = true;
                if (!this.sessionSaveFailed)
                {
                    this.sessionSaveFailed = true;
                    this.notifications.ShowWarning(Strings.CouldNotSave, ex.Message);
                }
            }
        }

        // ---- Settings, help, updates ----------------------------------------

        [RelayCommand]
        private async Task OpenSettingsAsync()
        {
            var editor = new TorrentSettingsViewModel(this.factory.Catalog, this.factory, this.settings.DefaultTorrentSettings);
            var dialog = new SettingsViewModel(this.settings, editor, this.factory.Catalog);
            if (await this.dialogs.ShowAsync(dialog) is not null)
            {
                // Other settings may have changed while the dialog was open, such as the port of a client that just started.
                this.settings = dialog.ApplyTo(this.settings);
                this.SaveSettings();
                ThemeApplier.Apply(this.settings.Theme);
                if (LogTimeConverter.Use24HourTime != this.settings.Use24HourTime)
                {
                    LogTimeConverter.Use24HourTime = this.settings.Use24HourTime;
                    this.WriteTimesAgain();
                }
            }
        }

        [RelayCommand(CanExecute = nameof(CanShowAbout))]
        private async Task ShowAboutAsync() => await this.dialogs.ShowAsync(new AboutViewModel(this.launcher) { Title = Strings.AboutRatioMaster });

        [RelayCommand]
        private async Task OpenUrlAsync(string? url)
        {
            if (!string.IsNullOrWhiteSpace(url))
            {
                await this.launcher.OpenUrlAsync(url);
            }
        }

        [RelayCommand]
        private async Task CheckForUpdatesAsync() => await this.CheckForUpdatesAsync(quiet: false);

        private async Task CheckForUpdatesAsync(bool quiet)
        {
            var result = await this.updateChecker.CheckAsync();
            if (this.ending)
            {
                return;
            }

            if (!result.Succeeded)
            {
                this.UpdateMessage = null;
                if (!quiet)
                {
                    await this.dialogs.ShowMessageAsync(Strings.CheckForUpdates, string.Format(CultureInfo.CurrentCulture, Strings.UpdateCheckFailed, result.Error));
                }

                return;
            }

            if (!result.UpdateAvailable)
            {
                this.UpdateMessage = null;
                if (!quiet)
                {
                    await this.dialogs.ShowMessageAsync(Strings.CheckForUpdates, Strings.UpdateCheckLatest);
                }

                return;
            }

            if (quiet && result.RemoteVersion == this.settings.SkippedVersion)
            {
                return;
            }

            this.UpdateMessage = Strings.StatusUpdateAvailable;
            if (quiet && !this.dialogs.CanInterrupt)
            {
                // Started in the tray, or busy with another dialog: the link in the status bar is enough.
                return;
            }

            var choice = await this.dialogs.ShowAsync(new NewVersionViewModel(result.RemoteVersion!, this.launcher));
            if (choice == NewVersionChoice.Skip)
            {
                this.UpdateMessage = null;
                this.settings = this.settings with { SkippedVersion = result.RemoteVersion };
                this.SaveSettings();
            }
        }

        [RelayCommand]
        private void ToggleDetailsPane() => this.IsDetailsPaneVisible = !this.IsDetailsPaneVisible;

        [RelayCommand]
        private void Restore() => this.RestoreRequested?.Invoke(this, EventArgs.Empty);

        [RelayCommand]
        private void Exit() => this.ExitRequested?.Invoke(this, EventArgs.Empty);

        /// <summary>An entry of a session with its torrent, or without one, and then whether that may be there another time.</summary>
        private sealed record FoundTorrent(SessionEntry Entry, TorrentDescriptor? Torrent, bool IsOutOfReach);
    }
}
