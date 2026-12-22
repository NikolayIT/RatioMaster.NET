namespace RatioMaster.Core.Sessions
{
    using System.Globalization;
    using System.Net;
    using System.Text;

    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Logging;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Resources;
    using RatioMaster.Core.Tracker;

    /// <summary>
    /// The ratio-faking engine for one torrent. Ports the behaviour of the old RM control: it announces
    /// started/regular/completed/stopped events, grows the uploaded/downloaded counters each second, honours
    /// the tracker interval, scrapes, and evaluates stop conditions. UI-free and driven by injected time,
    /// randomness and tracker client so it is fully testable.
    /// </summary>
    public sealed class TorrentSession : IAsyncDisposable
    {
        /// <summary>After an announce that got no answer, try again this soon instead of waiting the full interval.</summary>
        internal const int RetryDelaySeconds = 60;

        /// <summary>
        /// How long the stopped announce is waited for. Real clients do not wait long for it either (5 seconds in
        /// libtorrent): the tracker has the request by then, and the user is waiting for the torrent to stop.
        /// </summary>
        private const int StoppedTimeoutSeconds = 20;
        private const int MinIntervalSeconds = 60;
        private const int MaxIntervalSeconds = 24 * 60 * 60;

        /// <summary>How often the wait for a tracker behind an error page doubles; that takes it past the longest interval.</summary>
        private const int MaxDoublings = 11;

        /// <summary>
        /// The longest gap between two ticks that is made up for, as a busy computer can hold them up. After a longer one it
        /// was asleep, and nothing was uploaded.
        /// </summary>
        private const int MaxCatchUpSeconds = 30;

        /// <summary>How far ahead of the seconds counted the clock has to be for them to follow it: the two never quite agree.</summary>
        private const int ClockAheadSeconds = 5;
        private const long RatioMinimumDownloadedBytes = 100 * 1024;

        private readonly TorrentDescriptor descriptor;
        private readonly ClientProfile profile;
        private readonly ITrackerClient tracker;
        private readonly ILocalIpProvider localIpProvider;
        private readonly IRandomSource random;
        private readonly ISystemClock clock;
        private readonly PeerListenerPool listeners;
        private readonly SessionIdentity identity;
        private readonly Lock gate = new();

        private TorrentSettings settings;
        private TorrentSessionState state = TorrentSessionState.Idle;
        private string? stopReason;

        private long uploaded;
        private long downloaded;
        private long left;
        private long totalSize;
        private bool seedMode;
        private bool haveInitialPeers;

        private long currentUploadRate;
        private long currentDownloadRate;

        /// <summary>
        /// The speeds the last counted second ran at, random part included, which are the ones shown (issue #72).
        /// </summary>
        private long uploadSpeed;
        private long downloadSpeed;

        private int currentInterval;
        private int elapsedInInterval;

        /// <summary>When the next update is due by the clock, which goes on while the computer sleeps (<see cref="CatchUpWithClock"/>).</summary>
        private DateTimeOffset updateDueAt;

        /// <summary>How many announces in a row something other than a tracker answered.</summary>
        private int wrongAnswers;
        private int totalRunningSeconds;
        private bool forceUpdate;

        private int? seeders;
        private int? leechers;

        /// <summary>
        /// Whether the tracker counts this torrent among the leechers it reports, as trackers do while it downloads. The
        /// last announce it accepted says what it has the torrent down as (<see cref="knownAsLeecher"/>).
        /// </summary>
        private bool leechersIncludeUs;
        private bool knownAsLeecher;

        /// <summary>
        /// Whether the tracker accepted the started and the completed announce. Until it has, the next update carries
        /// the event again, as libtorrent does (start_sent, complete_sent): one that got no answer, or was refused, is
        /// otherwise lost, and with it the tracker's record that the torrent was started or completed.
        /// </summary>
        private bool startedSent;
        private bool completedSent;

        /// <summary>Whether the download has just completed and is to be announced, which waits for a request on its way.</summary>
        private bool completedDue;

        /// <summary>The key of the last announce, to log when it has changed.</summary>
        private string announcedKey;

        private PeerListenerRegistration? listener;

        /// <summary>Whether incoming peers are to be answered from now on, or no longer: the user has changed that while the torrent runs.</summary>
        private bool listenerSwitched;
        private CancellationTokenSource? loopCts;
        private Task? loop;
        private bool shouldStop;

        public TorrentSession(
            TorrentDescriptor descriptor,
            ClientProfile profile,
            ClientIdentity identity,
            TorrentSettings settings,
            ITrackerClient tracker,
            ILocalIpProvider? localIpProvider = null,
            IRandomSource? random = null,
            ISystemClock? clock = null,
            PeerListenerPool? listeners = null)
            : this(descriptor, profile, new SessionIdentity(identity, (clock ?? SystemClock.Instance).Now), settings, tracker, localIpProvider, random, clock, listeners)
        {
        }

        internal TorrentSession(
            TorrentDescriptor descriptor,
            ClientProfile profile,
            SessionIdentity identity,
            TorrentSettings settings,
            ITrackerClient tracker,
            ILocalIpProvider? localIpProvider,
            IRandomSource? random,
            ISystemClock? clock,
            PeerListenerPool? listeners)
        {
            this.descriptor = descriptor ?? throw new ArgumentNullException(nameof(descriptor));
            this.profile = profile ?? throw new ArgumentNullException(nameof(profile));
            this.identity = identity ?? throw new ArgumentNullException(nameof(identity));
            this.settings = settings ?? throw new ArgumentNullException(nameof(settings));
            this.tracker = tracker ?? throw new ArgumentNullException(nameof(tracker));
            this.localIpProvider = localIpProvider ?? LocalIpProvider.Instance;
            this.random = random ?? SystemRandomSource.Instance;
            this.clock = clock ?? SystemClock.Instance;
            this.listeners = listeners ?? PeerListenerPool.Shared;
            this.announcedKey = identity.Current.Key;
            this.currentUploadRate = settings.UploadRateBytes;
            this.currentDownloadRate = settings.DownloadRateBytes;
            this.currentInterval = ClampInterval(settings.IntervalSeconds);
        }

        public event EventHandler<TorrentSessionState>? StateChanged;

        public event EventHandler<LogEntry>? LogEmitted;

        public event EventHandler<TrackerExchange>? TrackerExchangeCompleted;

        public event EventHandler<EngineAdjustment>? Adjusted;

        public TorrentDescriptor Descriptor => this.descriptor;

        public ClientProfile Profile => this.profile;

        public ClientIdentity Identity => this.identity.Current;

        public TorrentSettings Settings => this.settings;

        public TorrentSessionState State => this.state;

        public bool IsListening => this.listener is not null;

        public TorrentStats Snapshot
        {
            get
            {
                lock (this.gate)
                {
                    var announcing = this.identity.Current;
                    return new TorrentStats
                    {
                        State = this.state,
                        StopReason = this.stopReason,
                        Uploaded = this.uploaded,
                        Downloaded = this.downloaded,
                        Left = this.left,
                        TotalSize = this.totalSize,
                        Ratio = this.ComputeRatio(this.uploaded, this.downloaded),
                        FinishedPercent = this.ComputeFinishedPercent(),
                        ResumeFinishedPercent = this.ComputeResumeFinishedPercent(),
                        Seeders = this.seeders,
                        Leechers = this.leechers,
                        UploadRateBytes = this.Counting && !this.UploadPaused ? this.uploadSpeed : 0,
                        DownloadRateBytes = this.Counting && !this.seedMode ? this.downloadSpeed : 0,
                        TotalRunningTime = TimeSpan.FromSeconds(this.totalRunningSeconds),
                        NextUpdateIn = this.state is TorrentSessionState.Idle or TorrentSessionState.Stopped or TorrentSessionState.Error
                            ? null
                            : TimeSpan.FromSeconds(Math.Max(0, this.currentInterval - this.elapsedInInterval)),
                        StopAfterRemaining = this.ComputeStopAfterRemaining(),
                        Key = announcing.Key,
                        NumWant = AnnounceUrlBuilder.NumWantOf(this.profile, this.NumWantOf(announcing)),
                    };
                }
            }
        }

        /// <summary>Gets what the run loop and the wait for the stopped announce go by.</summary>
        internal TimeProvider Time { get; init; } = TimeProvider.System;

        /// <summary>
        /// Gets the ends of the runs of the same torrent on the same tracker that were not through when this one was made: a
        /// row that was removed a moment ago is still saying goodbye. The tracker is to hear of this one after that.
        /// </summary>
        internal IReadOnlyList<Task> RunsBefore { get; init; } = [];

        /// <summary>Gets the end of the present run, its goodbye to the tracker included.</summary>
        internal Task Ending => this.loop ?? Task.CompletedTask;

        /// <summary>Gets the identity itself, for another row of the same torrent to share.</summary>
        internal SessionIdentity SharedIdentity => this.identity;

        /// <summary>
        /// Gets a value indicating whether the tracker's last swarm figures said nobody else is downloading and the settings
        /// ask to stop uploading then. Read under <see cref="gate"/>. This gates the upload counter itself, so no
        /// other rule (a random speed on the next update, a live edit of the speed) can upload past it.
        /// </summary>
        private bool UploadPaused => this.settings.StopUploadWhenNoLeechers
            && this.leechers is { } reported
            && reported <= (this.leechersIncludeUs ? 1 : 0);

        /// <summary>
        /// Gets a value indicating whether the counters grow each second: from the tracker's first answer until the session
        /// stops. Read under <see cref="gate"/>. The speeds in the snapshot are the ones the counters grow at, so a stopped
        /// torrent, or one whose tracker has not answered yet, shows none.
        /// </summary>
        private bool Counting => this.haveInitialPeers && this.IsUnderWay;

        /// <summary>
        /// Gets a value indicating whether the started announce has ended, with or without an answer, and the stop has not
        /// begun. Read under <see cref="gate"/>.
        /// </summary>
        private bool IsUnderWay => this.state is TorrentSessionState.Downloading or TorrentSessionState.Seeding or TorrentSessionState.Updating;

        /// <summary>Gets a value indicating whether the download has completed and the tracker has not accepted that yet. Read under <see cref="gate"/>.</summary>
        private bool IsCompletedPending => !this.completedSent && this.left == 0;

        /// <summary>
        /// Starts the background run loop (started announce, per-second ticks, stopped announce on cancel).
        /// A session that stopped on its own (stop condition, tracker error) can be started again.
        /// </summary>
        public void Start()
        {
            lock (this.gate)
            {
                if (this.loop is { IsCompleted: false })
                {
                    return;
                }

                // Now and not only when a thread gets to the loop, which can take a while when many torrents are started at
                // once: until then this one would look idle, and complete, as there would be nothing left to download.
                this.BeginRun();
                var cts = new CancellationTokenSource();
                this.loopCts = cts;
                this.loop = Task.Run(() => this.RunAsync(cts.Token));
            }
        }

        /// <summary>
        /// Stops the run loop and sends the stopped announce. Calls can overlap (Stop, then Remove or Exit): each waits
        /// for the run it found, and leaves a run that was started meanwhile alone.
        /// </summary>
        public async Task StopAsync()
        {
            Task? loop;
            CancellationTokenSource? cts;
            lock (this.gate)
            {
                loop = this.loop;
                cts = this.loopCts;
            }

            if (loop is null || cts is null)
            {
                if (this.state is not (TorrentSessionState.Stopped or TorrentSessionState.Idle or TorrentSessionState.Error))
                {
                    await this.StopWithReasonAsync(null, isError: false).ConfigureAwait(false);
                }

                return;
            }

            await cts.CancelAsync().ConfigureAwait(false);
            await loop.ConfigureAwait(false);
        }

        /// <summary>
        /// Requests an immediate announce on the next tick (the old Manual Update button). Nothing to do while one is on
        /// its way: a second one right after it is what trackers refuse as too early.
        /// </summary>
        public void RequestUpdate()
        {
            lock (this.gate)
            {
                this.forceUpdate = this.state is not (TorrentSessionState.Starting or TorrentSessionState.Updating);
            }
        }

        /// <summary>
        /// Applies user edits that are allowed while running (speeds, random ranges, the no-leecher pause,
        /// log, scrape, ignore-failure, listening).
        /// </summary>
        /// <param name="settings">The settings as they are now.</param>
        /// <param name="setsUpload">Whether the user has just given the upload speed, though it may be the one from before.</param>
        /// <param name="setsDownload">The same for the download speed.</param>
        public void UpdateLiveSettings(TorrentSettings settings, bool setsUpload = false, bool setsDownload = false)
        {
            ArgumentNullException.ThrowIfNull(settings);
            bool pausedBefore, pausedNow, running;
            lock (this.gate)
            {
                running = this.state is not (TorrentSessionState.Idle or TorrentSessionState.Stopped or TorrentSessionState.Error);
                pausedBefore = this.UploadPaused;

                // A speed drawn at the last update stays when it was something else that changed.
                if (setsUpload || settings.UploadRateBytes != this.settings.UploadRateBytes || settings.NextUpdateRandomUpload != this.settings.NextUpdateRandomUpload)
                {
                    this.currentUploadRate = settings.UploadRateBytes;
                }

                if (!this.seedMode
                    && (setsDownload || settings.DownloadRateBytes != this.settings.DownloadRateBytes || settings.NextUpdateRandomDownload != this.settings.NextUpdateRandomDownload))
                {
                    this.currentDownloadRate = settings.DownloadRateBytes;
                }

                this.listenerSwitched |= WantsListener(settings) != WantsListener(this.settings);
                this.settings = settings;
                pausedNow = this.UploadPaused;
            }

            if (running)
            {
                this.LogPauseChange(pausedBefore, pausedNow, Strings.ResumeReasonPauseSwitchedOff);
            }
        }

        public async ValueTask DisposeAsync()
        {
            await this.StopAsync().ConfigureAwait(false);
            await this.CloseListenerAsync().ConfigureAwait(false);
        }

        internal async Task StartAsync(CancellationToken cancellationToken)
        {
            lock (this.gate)
            {
                this.BeginRun();
            }

            this.StateChanged?.Invoke(this, TorrentSessionState.Starting);
            if (TrackerUrl.Validate(this.descriptor.TrackerUrl) is { } problem)
            {
                await this.StopWithReasonAsync(problem, isError: true).ConfigureAwait(false);
                return;
            }

            await this.WaitForRunsBeforeAsync(cancellationToken).ConfigureAwait(false);
            await this.AnnounceAsync(TrackerEvent.Started, cancellationToken).ConfigureAwait(false);
        }

        /// <summary>Lets seconds pass, and waits for what follows from them.</summary>
        internal async Task TickAsync(CancellationToken cancellationToken, int seconds = 1)
        {
            using var requests = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            await (this.Advance(seconds, request: null, requests) ?? Task.CompletedTask).ConfigureAwait(false);
        }

        private static int ClampInterval(int seconds) => Math.Clamp(seconds, MinIntervalSeconds, MaxIntervalSeconds);

        /// <summary>Gets whether to listen for incoming peers. Behind a proxy none can come: they are given its address.</summary>
        private static bool WantsListener(TorrentSettings settings) => settings.UseTcpListener && settings.Proxy.IsDirect;

        private static string AnnouncingText(TrackerEvent trackerEvent) => trackerEvent switch
        {
            TrackerEvent.Started => Strings.LogAnnouncingStarted,
            TrackerEvent.Stopped => Strings.LogAnnouncingStopped,
            TrackerEvent.Completed => Strings.LogAnnouncingCompleted,
            _ => Strings.LogAnnouncingUpdate,
        };

        /// <summary>
        /// Gets whether a peer the tracker lists is the torrent itself: the one with its peer ID, or with its port where the
        /// tracker does not give the IDs. Any number of peers can have the same port.
        /// </summary>
        private static bool IsSelf(TrackerPeer peer, AnnounceValues announced) =>
            peer.PeerId is { Length: > 0 } id
                ? id == Encoding.Latin1.GetString(PercentEncoding.Decode(announced.PeerId))
                : peer.Port.ToString(CultureInfo.InvariantCulture) == announced.Port;

        /// <summary>Formats a stop-condition threshold the way the user typed it: whole numbers without decimals.</summary>
        private static string Threshold(double value) => value.ToString("0.######", CultureInfo.CurrentCulture);

        /// <summary>Waits for the runs before to be through, though no longer than their stopped announces can take.</summary>
        private async Task WaitForRunsBeforeAsync(CancellationToken cancellationToken)
        {
            try
            {
                await Task.WhenAll(this.RunsBefore).WaitAsync(TimeSpan.FromSeconds(StoppedTimeoutSeconds), this.Time, cancellationToken).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // It got no answer, and is most likely not to come any more.
            }
        }

        /// <summary>
        /// Counts the seconds and talks to the tracker side by side: a tracker can take a minute to answer, or not answer at
        /// all, and a real client goes on uploading meanwhile.
        /// </summary>
        private async Task RunAsync(CancellationToken cancellationToken)
        {
            using var requests = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            // What is on its way to the tracker, or the stop; nothing else is begun until it is through.
            Task? request = null;
            try
            {
                using var timer = new PeriodicTimer(TimeSpan.FromSeconds(1), this.Time);
                var tick = timer.WaitForNextTickAsync(cancellationToken).AsTask();
                var startedAt = this.Time.GetTimestamp();
                var counted = 0L;
                request = this.StartAsync(requests.Token);
                while (!this.shouldStop)
                {
                    if (request is not null)
                    {
                        await Task.WhenAny(tick, request).ConfigureAwait(false);
                        if (request.IsCompleted)
                        {
                            await request.ConfigureAwait(false);
                            request = null;
                            continue;
                        }
                    }

                    await tick.ConfigureAwait(false);
                    tick = timer.WaitForNextTickAsync(cancellationToken).AsTask();

                    // Counted from the start, not by the ticks: one that comes late is followed by one that comes early.
                    var passed = (long)Math.Round(this.Time.GetElapsedTime(startedAt).TotalSeconds);
                    var seconds = passed - counted;
                    counted = passed;
                    request = this.Advance(seconds > MaxCatchUpSeconds ? 1 : (int)seconds, request, requests) ?? request;
                }

                if (request is not null)
                {
                    await request.ConfigureAwait(false);
                }
            }
            catch (OperationCanceledException)
            {
                // Cancelled by StopAsync; fall through to the stopped announce.
            }
            catch (Exception ex)
            {
                // Nothing may leave the loop dead while the session still looks like it is running: report the
                // failure the way a tracker error is reported, so the user sees it and can start again.
                this.Log(LogLevel.Error, string.Format(CultureInfo.CurrentCulture, Strings.LogUnexpectedError, ex.Message));
                await this.StopWithReasonAsync(string.Format(CultureInfo.CurrentCulture, Strings.StopReasonUnexpectedError, ex.Message), isError: true).ConfigureAwait(false);
            }
            finally
            {
                // Whatever is on its way gives up its place to the goodbye; a stop that has begun already goes on.
                await requests.CancelAsync().ConfigureAwait(false);
                if (request is not null)
                {
                    await request.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }

                if (this.state is not (TorrentSessionState.Stopped or TorrentSessionState.Error))
                {
                    await this.StopWithReasonAsync(null, isError: false).ConfigureAwait(false);
                }

                await this.CloseListenerAsync().ConfigureAwait(false);
            }
        }

        /// <summary>Clears what the run before has left. Called under <see cref="gate"/>.</summary>
        private void BeginRun()
        {
            this.state = TorrentSessionState.Starting;
            this.uploaded = 0;
            this.downloaded = 0;
            this.totalRunningSeconds = 0;
            this.elapsedInInterval = 0;
            this.haveInitialPeers = false;
            this.shouldStop = false;
            this.forceUpdate = false;
            this.listenerSwitched = false;
            this.seeders = null;
            this.leechers = null;
            this.leechersIncludeUs = false;
            this.knownAsLeecher = false;
            this.stopReason = null;
            this.currentUploadRate = this.settings.UploadRateBytes;
            this.currentDownloadRate = this.settings.DownloadRateBytes;
            this.uploadSpeed = 0;
            this.downloadSpeed = 0;
            this.currentInterval = ClampInterval(this.settings.IntervalSeconds);
            this.updateDueAt = DateTimeOffset.MaxValue;
            this.InitializeSizeFromFinishedPercent();

            // A torrent that starts complete was completed before, so it never sends completed, as in libtorrent.
            this.startedSent = false;
            this.completedSent = this.seedMode;
            this.completedDue = false;
        }

        private void InitializeSizeFromFinishedPercent()
        {
            // Below 100% at least a byte is missing, or a small torrent would announce itself complete without a download.
            var length = this.descriptor.TotalLength;
            this.totalSize = this.settings.FinishedPercent switch
            {
                <= 0 => length,
                >= 100 => 0,
                var finished => Math.Clamp((long)(length * (100 - finished) / 100), Math.Min(1, length), length),
            };
            this.left = this.totalSize;
            this.seedMode = this.left == 0;
            if (this.seedMode)
            {
                this.currentDownloadRate = 0;
            }
        }

        /// <summary>
        /// Counts seconds and begins what follows from them: a stop, or the announce that is due. That one waits while
        /// <paramref name="request"/>, what was begun before, is still going on. Returns all that is going on then, or null
        /// when nothing follows.
        /// </summary>
        private Task? Advance(int seconds, Task? request, CancellationTokenSource requests)
        {
            if (this.Count(seconds) is { } reason)
            {
                if (this.state != TorrentSessionState.Updating)
                {
                    // At most a scrape is on its way, and nobody needs what it brings any more.
                    requests.Cancel();
                }

                return this.StopWithReasonAsync(reason, isError: false, request);
            }

            if (this.TakeListenerSwitch())
            {
                // Beside the request, which can take a minute: the tracker has nothing to do with it.
                var switching = this.SwitchListenerAsync();
                return request is null ? switching : Task.WhenAll(request, switching);
            }

            return request is null && this.NextAnnounce() is { } due ? this.AnnounceAsync(due, requests.Token) : null;
        }

        /// <summary>Gets, once, whether the user has switched the listener on or off.</summary>
        private bool TakeListenerSwitch()
        {
            lock (this.gate)
            {
                var switched = this.listenerSwitched && this.IsUnderWay;
                this.listenerSwitched &= !switched;
                return switched;
            }
        }

        /// <summary>
        /// Counts seconds, also those in which the tracker is waited for. Returns the reason to stop when one of them meets
        /// the stop condition, and does not count any further then, nor once the user has stopped the torrent.
        /// </summary>
        private string? Count(int seconds)
        {
            lock (this.gate)
            {
                for (var second = 0; second < seconds && this.IsUnderWay && this.loopCts is not { IsCancellationRequested: true }; second++)
                {
                    this.totalRunningSeconds++;

                    // The interval counts from the answer.
                    this.elapsedInInterval += this.state == TorrentSessionState.Updating ? 0 : 1;
                    if (this.haveInitialPeers && this.ApplyCounterGrowth())
                    {
                        this.completedDue = true;
                    }

                    if (this.EvaluateStopConditions() is { } reason)
                    {
                        return reason;
                    }
                }

                if (this.state != TorrentSessionState.Updating)
                {
                    this.CatchUpWithClock();
                }

                return null;
            }
        }

        /// <summary>Gets the event of the announce that is due, or null, and starts the next interval with it.</summary>
        private TrackerEvent? NextAnnounce()
        {
            lock (this.gate)
            {
                // Past the interval and not just at its end: the first of the seconds counted had begun before the answer came.
                var isCompleted = this.completedDue;
                if (!this.IsUnderWay || !(isCompleted || this.forceUpdate || this.elapsedInInterval > this.currentInterval))
                {
                    return null;
                }

                this.completedDue = false;
                this.forceUpdate = false;
                this.elapsedInInterval = 0;
                if (!isCompleted)
                {
                    this.ApplyNextUpdateRandomSpeeds();
                    return TrackerEvent.None;
                }

                // An update that was due as well does not follow within seconds, which a tracker can refuse as too early:
                // the completed announce takes its place, as in a real client and in 0.43.
                return TrackerEvent.Completed;
            }
        }

        /// <summary>
        /// Moves the time since the last update on to what it is by the clock when that is well ahead of the seconds counted:
        /// the computer was asleep. The tracker drops the torrent when the update is late, and real clients go by the clock
        /// and announce as soon as they wake up. Call it inside the gate.
        /// </summary>
        private void CatchUpWithClock()
        {
            var secondsLeft = (int)Math.Floor((this.updateDueAt - this.clock.Now).TotalSeconds);
            if (this.currentInterval - this.elapsedInInterval - secondsLeft >= ClockAheadSeconds)
            {
                this.elapsedInInterval = this.currentInterval - secondsLeft;
            }
        }

        /// <summary>Grows the counters for one second. Returns true when the download has just completed.</summary>
        private bool ApplyCounterGrowth()
        {
            if (!this.UploadPaused)
            {
                this.uploadSpeed = this.SpeedOfThisSecond(this.currentUploadRate, this.settings.UploadRandomEnabled, this.settings.UploadRandomMinKb, this.settings.UploadRandomMaxKb);
                this.uploaded += this.uploadSpeed + this.Noise(this.uploadSpeed, this.settings.UploadRandomEnabled);
            }

            if (!this.seedMode)
            {
                this.downloadSpeed = this.currentDownloadRate <= 0
                    ? 0
                    : this.SpeedOfThisSecond(this.currentDownloadRate, this.settings.DownloadRandomEnabled, this.settings.DownloadRandomMinKb, this.settings.DownloadRandomMaxKb);
                this.downloaded += this.downloadSpeed + this.Noise(this.downloadSpeed, this.settings.DownloadRandomEnabled);
                this.left = this.totalSize - this.downloaded;
            }

            if (this.left <= 0)
            {
                this.downloaded = this.totalSize;
                this.left = 0;
                this.currentDownloadRate = 0;
                if (!this.seedMode)
                {
                    this.seedMode = true;
                    return true;
                }
            }

            return false;
        }

        private long SpeedOfThisSecond(long rate, bool randomEnabled, int minKb, int maxKb) =>
            Math.Max(0, rate + (randomEnabled ? this.RandomBytes(minKb, maxKb) : 0));

        /// <summary>
        /// Up to nine bytes on top of a speed with no random part, so that the counters are never exact multiples of it. The
        /// speed shown leaves them out, and a speed of 0 gets none.
        /// </summary>
        private long Noise(long speed, bool randomEnabled) => randomEnabled || speed == 0 ? 0 : this.random.Next(10);

        /// <summary>Picks a number of bytes between two limits in kB, both included and in either order.</summary>
        private long RandomBytes(int minKb, int maxKb)
        {
            var lo = Math.Min(minKb, maxKb) * 1024L;
            var hi = Math.Max(minKb, maxKb) * 1024L;
            return lo + (long)(this.random.NextDouble() * (hi - lo + 1));
        }

        private void ApplyNextUpdateRandomSpeeds()
        {
            if (this.settings.NextUpdateRandomUpload)
            {
                this.currentUploadRate = this.RandomBytes(this.settings.NextUpdateUploadMinKb, this.settings.NextUpdateUploadMaxKb);
            }

            if (this.settings.NextUpdateRandomDownload && !this.seedMode)
            {
                this.currentDownloadRate = this.RandomBytes(this.settings.NextUpdateDownloadMinKb, this.settings.NextUpdateDownloadMaxKb);
            }
        }

        /// <summary>
        /// Gets the numwant for an announce now: the identity's, unless that is still the client's own default and
        /// the client asks for fewer peers once it seeds (<see cref="ClientProfile.SeedingNumWant"/>). Call it inside the gate.
        /// </summary>
        private string NumWantOf(ClientIdentity announcing) =>
            this.left == 0
            && this.profile.SeedingNumWant is { } seeding
            && announcing.NumWant == this.profile.DefaultNumWant.ToString(CultureInfo.InvariantCulture)
                ? seeding.ToString(CultureInfo.InvariantCulture)
                : announcing.NumWant;

        /// <summary>
        /// Gets the amounts as an announce carries them, in whole units. What is over stays in the counters for the next one.
        /// Call it inside the gate.
        /// </summary>
        private (long Uploaded, long Downloaded, long Left) AmountsToAnnounce()
        {
            // A complete torrent has downloaded all of it, to the last byte.
            var received = this.left > 0 ? AnnounceMath.RoundDown(this.downloaded, AnnounceMath.DownloadedDenominator) : this.downloaded;
            return (AnnounceMath.RoundDown(this.uploaded, AnnounceMath.UploadedDenominator), received, this.totalSize - received);
        }

        /// <summary>Gets the values to announce now, and the event that goes with them (<see cref="WithPendingEvent"/>).</summary>
        private async Task<(TrackerEvent Sending, AnnounceValues Values)> BuildAnnounceAsync(TrackerEvent requested)
        {
            // The one the computer has now: it may have come into a network only after the torrent was started.
            var localIp = await this.localIpProvider.GetLocalIpAsync().ConfigureAwait(false);
            var announcing = this.identity.ForAnnounce(this.profile, this.random, this.clock);
            bool keyChanged;
            TrackerEvent sending;
            AnnounceValues values;
            lock (this.gate)
            {
                sending = this.WithPendingEvent(requested);
                keyChanged = this.announcedKey != announcing.Key;
                this.announcedKey = announcing.Key;

                var amounts = this.AmountsToAnnounce();
                values = new AnnounceValues
                {
                    InfoHashEncoded = InfoHashEncoder.Encode(this.descriptor.InfoHash, this.profile.HashUpperCase, this.profile.Unreserved),
                    PeerId = announcing.PeerId,
                    Port = announcing.Port,
                    Uploaded = amounts.Uploaded,
                    Downloaded = amounts.Downloaded,
                    Left = amounts.Left,
                    Key = announcing.Key,
                    NumWant = this.NumWantOf(announcing),
                    LocalIp = localIp,
                };
            }

            // Outside the gate: the log event runs whatever a subscriber hooked up to it.
            if (keyChanged)
            {
                this.Log(LogLevel.Info, Strings.LogNewTrackerKey);
            }

            return (sending, values);
        }

        /// <summary>Announces, acts on the answer, and scrapes.</summary>
        private async Task AnnounceAsync(TrackerEvent trackerEvent, CancellationToken cancellationToken)
        {
            this.OpenListener();
            var response = await this.DoAnnounceAsync(trackerEvent, cancellationToken).ConfigureAwait(false);

            // A completed announce that was refused is sent again with the next update.
            if (trackerEvent != TrackerEvent.Completed && await this.HandleFailureAsync(response).ConfigureAwait(false))
            {
                return;
            }

            this.SetRunningState();
            await this.DoScrapeAsync(response, cancellationToken).ConfigureAwait(false);
        }

        private async Task<AnnounceResponse?> DoAnnounceAsync(TrackerEvent trackerEvent, CancellationToken cancellationToken)
        {
            if (trackerEvent != TrackerEvent.Started && trackerEvent != TrackerEvent.Stopped)
            {
                this.SetState(TorrentSessionState.Updating);
            }

            var (sending, values) = await this.BuildAnnounceAsync(trackerEvent).ConfigureAwait(false);
            this.Log(LogLevel.Info, AnnouncingText(sending));
            try
            {
                var outcome = await this.tracker.AnnounceAsync(
                    this.profile, this.descriptor.TrackerUrl, values, sending, this.settings.Proxy, this.settings.IgnoreCertificateErrors, cancellationToken).ConfigureAwait(false);
                this.TrackerExchangeCompleted?.Invoke(this, outcome.Exchange);
                this.ApplyAnnounceResponse(outcome.Response, values);
                if (!outcome.Response.HasFailure)
                {
                    this.MarkSent(sending);
                }

                return outcome.Response;
            }
            catch (Exception ex) when (ex is TrackerException or IOException or ProxyException)
            {
                var exchange = this.ReportFailedExchange(ex);
                this.Log(LogLevel.Warning, ex.Message);
                this.ScheduleRetry(exchange is { WasAnswered: true });
                return null;
            }
            finally
            {
                lock (this.gate)
                {
                    this.updateDueAt = this.clock.Now.AddSeconds(this.currentInterval - this.elapsedInInterval);
                }
            }
        }

        /// <summary>
        /// Gets the event an announce carries: the one asked for, or, on an update, the started or completed the tracker
        /// has not accepted yet. Call it inside the gate.
        /// </summary>
        private TrackerEvent WithPendingEvent(TrackerEvent requested) => requested switch
        {
            TrackerEvent.None when !this.startedSent => TrackerEvent.Started,
            TrackerEvent.None when this.IsCompletedPending => TrackerEvent.Completed,
            _ => requested,
        };

        private void MarkSent(TrackerEvent sent)
        {
            lock (this.gate)
            {
                this.wrongAnswers = 0;
                if (sent == TrackerEvent.Started)
                {
                    this.startedSent = true;
                }
                else if (sent == TrackerEvent.Completed)
                {
                    this.completedSent = true;
                }
            }
        }

        /// <summary>Lists a failed round-trip in the Tracker tab as well, and gets it when there was one.</summary>
        private TrackerExchange? ReportFailedExchange(Exception error)
        {
            var exchange = (error as TrackerException)?.Exchange;
            if (exchange is not null)
            {
                this.TrackerExchangeCompleted?.Invoke(this, exchange);
            }

            return exchange;
        }

        /// <summary>
        /// Pulls the next announce forward, so that a tracker that could not be reached is tried again within a minute.
        /// When something else answers in its place, an error page mostly, the wait doubles every time, up to the announce
        /// interval: that can be for good, and asking for the same page every minute helps nobody.
        /// </summary>
        private void ScheduleRetry(bool wrongAnswer)
        {
            int delay;
            lock (this.gate)
            {
                if (this.shouldStop)
                {
                    return;
                }

                this.wrongAnswers = wrongAnswer ? this.wrongAnswers + 1 : 0;
                delay = Math.Min(RetryDelaySeconds << Math.Clamp(this.wrongAnswers - 1, 0, MaxDoublings), this.currentInterval);
                this.elapsedInInterval = Math.Max(this.elapsedInInterval, this.currentInterval - delay);
            }

            this.Log(LogLevel.Info, string.Format(CultureInfo.CurrentCulture, Strings.LogWillRetry, delay));
        }

        private void ApplyAnnounceResponse(AnnounceResponse response, AnnounceValues announced)
        {
            if (response.HasFailure)
            {
                this.Log(LogLevel.Error, string.Format(CultureInfo.CurrentCulture, Strings.LogTrackerError, response.FailureReason));
                return;
            }

            // Not an error, so the torrent keeps running, but it can be the reason the tracker did not count an
            // announce (NexusPHP answers one that came too early with a warning and drops it).
            if (response.WarningMessage is { Length: > 0 } warning)
            {
                this.Log(LogLevel.Warning, string.Format(CultureInfo.CurrentCulture, Strings.LogTrackerWarning, warning));
            }

            foreach (var value in response.ExtraValues)
            {
                this.Log(LogLevel.Info, value);
            }

            if (response.Interval is { } interval)
            {
                var clamped = ClampInterval(interval);
                bool changed;
                lock (this.gate)
                {
                    changed = clamped != this.currentInterval;
                    this.currentInterval = clamped;
                }

                if (changed)
                {
                    this.Adjusted?.Invoke(this, new EngineAdjustment { IntervalSeconds = clamped });
                }
            }

            lock (this.gate)
            {
                this.knownAsLeecher = announced.Left > 0;
            }

            // Some trackers count before they add a torrent that has just started. They give themselves away by listing as many
            // other peers as they count.
            var others = response.Peers.Count(peer => !IsSelf(peer, announced));
            var isCounted = response.Complete is not { } complete || others < (long)complete + (response.Incomplete ?? 0);
            this.UpdateSwarmStats(response.Complete, response.Incomplete, announced.Left > 0 && isCounted);

            lock (this.gate)
            {
                this.haveInitialPeers = true;
            }

            if (response.Peers.Count > 0)
            {
                this.Log(LogLevel.Info, string.Format(CultureInfo.CurrentCulture, Strings.LogPeers, response.Peers.Count));
            }
        }

        /// <summary>Scrapes after an announce, unless that failed or was refused: so would the scrape be.</summary>
        private async Task DoScrapeAsync(AnnounceResponse? announced, CancellationToken cancellationToken)
        {
            if (!this.settings.RequestScrape || announced is not { HasFailure: false } || this.shouldStop)
            {
                return;
            }

            var encoded = InfoHashEncoder.Encode(this.descriptor.InfoHash, this.profile.HashUpperCase, this.profile.Unreserved);
            try
            {
                var outcome = await this.tracker.ScrapeAsync(
                    this.profile, this.descriptor.TrackerUrl, encoded, this.descriptor.InfoHash, this.settings.Proxy, this.settings.IgnoreCertificateErrors, cancellationToken).ConfigureAwait(false);
                this.TrackerExchangeCompleted?.Invoke(this, outcome.Exchange);
                if (outcome.Response is { HasFailure: false } scrape && (scrape.Complete ?? scrape.Incomplete) is not null)
                {
                    this.Log(LogLevel.Info, $"scrape: complete={scrape.Complete} incomplete={scrape.Incomplete} downloaded={scrape.Downloaded}");
                    this.UpdateSwarmStats(scrape.Complete, scrape.Incomplete, this.knownAsLeecher);
                }
            }
            catch (Exception ex) when (ex is TrackerException or IOException or ProxyException)
            {
                this.ReportFailedExchange(ex);
                this.Log(LogLevel.Warning, string.Format(CultureInfo.CurrentCulture, Strings.LogScrapeError, ex.Message));
            }
        }

        /// <summary>Takes over what a tracker counts. What it does not tell, or does not know, stays as it was.</summary>
        private void UpdateSwarmStats(int? complete, int? incomplete, bool includesUs)
        {
            bool pausedBefore, pausedNow;
            lock (this.gate)
            {
                pausedBefore = this.UploadPaused;
                this.seeders = complete ?? this.seeders;
                if (incomplete is not null)
                {
                    this.leechers = incomplete;
                    this.leechersIncludeUs = includesUs;
                }

                pausedNow = this.UploadPaused;
            }

            this.LogPauseChange(pausedBefore, pausedNow, string.Format(CultureInfo.CurrentCulture, Strings.ResumeReasonLeechers, incomplete));
        }

        private void LogPauseChange(bool pausedBefore, bool pausedNow, string resumeReason)
        {
            if (pausedNow && !pausedBefore)
            {
                this.Log(LogLevel.Info, this.leechers > 0 ? Strings.LogUploadPausedOnlyLeecher : Strings.LogUploadPausedNoLeechers);
            }
            else if (!pausedNow && pausedBefore)
            {
                this.Log(LogLevel.Info, string.Format(CultureInfo.CurrentCulture, Strings.LogUploadResumed, resumeReason));
            }
        }

        private async Task<bool> HandleFailureAsync(AnnounceResponse? response)
        {
            if (response is { HasFailure: true } && !this.settings.IgnoreFailureReason)
            {
                await this.StopWithReasonAsync(string.Format(CultureInfo.CurrentCulture, Strings.LogTrackerError, response.FailureReason), isError: true).ConfigureAwait(false);
                return true;
            }

            return false;
        }

        private string? EvaluateStopConditions()
        {
            var stop = this.settings.Stop;
            var announced = this.AmountsToAnnounce();
            switch (stop.Type)
            {
                case StopConditionType.AfterSeconds when stop.Value > 0 && this.totalRunningSeconds >= stop.Value:
                    return string.Format(CultureInfo.CurrentCulture, Strings.StopReasonRanFor, Threshold(stop.Value));
                case StopConditionType.SeedersBelow when this.seeders is { } s && s < stop.Value:
                    return string.Format(CultureInfo.CurrentCulture, Strings.StopReasonSeedersBelow, Threshold(stop.Value));
                case StopConditionType.LeechersBelow when this.leechers is { } l && l < stop.Value:
                    return string.Format(CultureInfo.CurrentCulture, Strings.StopReasonLeechersBelow, Threshold(stop.Value));
                case StopConditionType.UploadedAboveMb when this.uploaded > (long)(stop.Value * 1024 * 1024):
                    return string.Format(CultureInfo.CurrentCulture, Strings.StopReasonUploadedAbove, Threshold(stop.Value));
                case StopConditionType.DownloadedAboveMb when this.downloaded > (long)(stop.Value * 1024 * 1024):
                    return string.Format(CultureInfo.CurrentCulture, Strings.StopReasonDownloadedAbove, Threshold(stop.Value));
                case StopConditionType.LeecherSeederRatioBelow when this.seeders is { } sd and > 0 && this.leechers is { } lc && lc / (double)sd < stop.Value:
                    return string.Format(CultureInfo.CurrentCulture, Strings.StopReasonRatioBelow, Threshold(stop.Value));

                // By the amounts of the stopped announce: the tracker is the one to see the ratio.
                case StopConditionType.UploadDownloadRatioAtLeast when stop.Value > 0 && this.ComputeRatio(announced.Uploaded, announced.Downloaded) is { } ratio && ratio >= stop.Value:
                    return string.Format(CultureInfo.CurrentCulture, Strings.StopReasonUploadDownloadRatioAtLeast, Threshold(stop.Value));
                default:
                    return null;
            }
        }

        /// <summary>
        /// Ends the run, unless that has begun already. An announce on its way, the <paramref name="request"/>, is waited for:
        /// the tracker is to get the stopped one last.
        /// </summary>
        private async Task StopWithReasonAsync(string? reason, bool isError, Task? request = null)
        {
            TorrentSettings ranWith;
            lock (this.gate)
            {
                if (this.state is TorrentSessionState.Stopping or TorrentSessionState.Stopped or TorrentSessionState.Error)
                {
                    return;
                }

                // From here on the user can edit them all, for the next start.
                ranWith = this.settings;
                this.shouldStop = true;
                this.stopReason = reason;
                this.state = TorrentSessionState.Stopping;
            }

            try
            {
                this.StateChanged?.Invoke(this, TorrentSessionState.Stopping);
                await this.CloseListenerAsync().ConfigureAwait(false);
                if (request is not null)
                {
                    await request.ConfigureAwait(ConfigureAwaitOptions.SuppressThrowing);
                }

                // A tracker that never accepted the started announce does not have the torrent, so there is nothing to take
                // back, as in libtorrent. Saying it anyway kept a torrent of a dead tracker stopping for a minute.
                if (this.startedSent)
                {
                    await this.SayGoodbyeAsync(ranWith, wasRefused: isError).ConfigureAwait(false);
                }

                if (reason is not null)
                {
                    this.Log(isError ? LogLevel.Error : LogLevel.Info, string.Format(CultureInfo.CurrentCulture, Strings.LogStopped, reason));
                }
            }
            finally
            {
                this.SetState(isError ? TorrentSessionState.Error : TorrentSessionState.Stopped);
            }
        }

        /// <summary>
        /// Tells the tracker that the torrent stops, and before that of a completed download it has not heard of, in the same
        /// time: the next start begins with a complete torrent, which never says so. One that has just refused the torrent is
        /// not asked again. The proxy is the one the torrent <paramref name="ranWith"/>: without it the tracker would see
        /// another address, and still have the torrent under the old one.
        /// </summary>
        private async Task SayGoodbyeAsync(TorrentSettings ranWith, bool wasRefused)
        {
            bool isCompletedPending;
            lock (this.gate)
            {
                isCompletedPending = this.IsCompletedPending && !wasRefused;
            }

            var seconds = StoppedTimeoutSeconds;
            if (isCompletedPending)
            {
                seconds /= 2;
                await this.SendLastAsync(TrackerEvent.Completed, ranWith, "{0}", seconds).ConfigureAwait(false);
            }

            await this.SendLastAsync(TrackerEvent.Stopped, ranWith, Strings.LogStoppedAnnounceFailed, seconds).ConfigureAwait(false);
        }

        /// <summary>
        /// Sends one of the last announces. It is not cancelled with the run loop: a torrent can be stopped by hand, or the
        /// program closed, while the stopped announce of a stop condition is on its way.
        /// </summary>
        private async Task SendLastAsync(TrackerEvent trackerEvent, TorrentSettings ranWith, string failure, int seconds)
        {
            var (_, values) = await this.BuildAnnounceAsync(trackerEvent).ConfigureAwait(false);
            this.Log(LogLevel.Info, AnnouncingText(trackerEvent));
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(seconds), this.Time);
            try
            {
                var outcome = await this.tracker.AnnounceAsync(
                    this.profile, this.descriptor.TrackerUrl, values, trackerEvent, ranWith.Proxy, ranWith.IgnoreCertificateErrors, timeout.Token).ConfigureAwait(false);
                this.TrackerExchangeCompleted?.Invoke(this, outcome.Exchange);
                if (outcome.Response.HasFailure)
                {
                    var refusal = string.Format(CultureInfo.CurrentCulture, Strings.LogTrackerError, outcome.Response.FailureReason);
                    this.Log(LogLevel.Warning, string.Format(CultureInfo.CurrentCulture, failure, refusal));
                }
            }
            catch (OperationCanceledException)
            {
                var noResponse = string.Format(CultureInfo.CurrentCulture, Strings.TrackerNoResponse, seconds);
                this.TrackerExchangeCompleted?.Invoke(this, new TrackerExchange
                {
                    Timestamp = this.clock.Now,
                    Kind = trackerEvent.ToString().ToLowerInvariant(),
                    RequestUrl = AnnounceUrlBuilder.Build(this.descriptor.TrackerUrl, this.profile, values, trackerEvent),
                    DurationMs = seconds * 1000,
                    Error = noResponse,
                });
                this.Log(LogLevel.Warning, string.Format(CultureInfo.CurrentCulture, failure, noResponse));
            }
            catch (Exception ex)
            {
                // The last announces are best effort: whatever went wrong, the session still ends.
                this.ReportFailedExchange(ex);
                this.Log(LogLevel.Warning, string.Format(CultureInfo.CurrentCulture, failure, ex.Message));
            }
        }

        private void SetRunningState() => this.SetState(this.seedMode ? TorrentSessionState.Seeding : TorrentSessionState.Downloading);

        /// <summary>Changes the state. An answer that comes after the stop has begun does not set the torrent running again.</summary>
        private void SetState(TorrentSessionState state)
        {
            bool changed;
            lock (this.gate)
            {
                changed = this.state != state
                    && (this.state != TorrentSessionState.Stopping || state is TorrentSessionState.Stopped or TorrentSessionState.Error);
                this.state = changed ? state : this.state;
            }

            if (changed)
            {
                this.StateChanged?.Invoke(this, state);
            }
        }

        private async Task SwitchListenerAsync()
        {
            if (WantsListener(this.settings))
            {
                this.OpenListener();
            }
            else
            {
                await this.CloseListenerAsync().ConfigureAwait(false);
            }
        }

        private void OpenListener()
        {
            if (!WantsListener(this.settings) || this.listener is not null)
            {
                return;
            }

            var listening = this.identity.Current;
            if (!int.TryParse(listening.Port, NumberStyles.None, CultureInfo.InvariantCulture, out var port) || port is < 1 or > IPEndPoint.MaxPort)
            {
                return;
            }

            // Shared with every other torrent announced with this port, as a real client's one listening port is.
            this.listener = this.listeners.Join(port, this.descriptor.InfoHash, listening.PeerId, message => this.Log(LogLevel.Info, message));
        }

        private async Task CloseListenerAsync()
        {
            if (this.listener is { } listener)
            {
                this.listener = null;
                await listener.DisposeAsync().ConfigureAwait(false);
            }
        }

        /// <summary>
        /// Uploaded against downloaded. A torrent that is complete without having downloaded in this run, a seed above
        /// all, is measured against its size, as in qBittorrent; it would never have a ratio otherwise, and stopping at
        /// one (issue #65) is mostly meant for seeds. Null until there is something to measure against.
        /// </summary>
        private double? ComputeRatio(long sent, long received)
        {
            if (received >= RatioMinimumDownloadedBytes)
            {
                return sent / (double)received;
            }

            return this.seedMode && this.descriptor.TotalLength > 0
                ? sent / (double)this.descriptor.TotalLength
                : null;
        }

        private double ComputeFinishedPercent()
        {
            if (this.descriptor.TotalLength <= 0)
            {
                return 100;
            }

            var percent = (this.descriptor.TotalLength - this.left) / (double)this.descriptor.TotalLength * 100;
            return Math.Clamp(percent, 0, 100);
        }

        /// <summary>
        /// Rounded down to four decimals, so that nothing comes back as complete that is not; two would be 100 MB of a torrent
        /// of 1 TB, hours of a slow download. Counted in whole bytes rather than from <see cref="ComputeFinishedPercent"/>:
        /// rounding the double down would sometimes lose a digit (0.29 is 0.28999... in binary).
        /// </summary>
        private double? ComputeResumeFinishedPercent()
        {
            if (this.downloaded <= 0)
            {
                return null;
            }

            var total = this.descriptor.TotalLength;
            if (this.left <= 0 || total <= 0)
            {
                return 100;
            }

            var tenThousandths = (long)((Int128)(total - this.left) * 1_000_000 / total);
            return tenThousandths / 10_000d;
        }

        private TimeSpan? ComputeStopAfterRemaining()
        {
            if (this.settings.Stop.Type != StopConditionType.AfterSeconds || this.settings.Stop.Value <= 0)
            {
                return null;
            }

            var remaining = (int)this.settings.Stop.Value - this.totalRunningSeconds;
            return TimeSpan.FromSeconds(Math.Max(0, remaining));
        }

        private void Log(LogLevel level, string text)
        {
            if (this.settings.EnableLog || level == LogLevel.Error)
            {
                this.LogEmitted?.Invoke(this, new LogEntry(this.clock.Now, level, text));
            }
        }
    }
}
