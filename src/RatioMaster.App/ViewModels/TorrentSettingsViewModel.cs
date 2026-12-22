namespace RatioMaster.App.ViewModels
{
    using System;
    using System.Collections.Generic;
    using System.Collections.ObjectModel;
    using System.ComponentModel;
    using System.Globalization;
    using System.Linq;
    using System.Threading.Tasks;

    using CommunityToolkit.Mvvm.ComponentModel;
    using CommunityToolkit.Mvvm.Input;
    using RatioMaster.App.Resources;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tracker;

    /// <summary>
    /// The single settings editor, reused by the Add dialog, the details Settings tab and the defaults page.
    /// Fields the old app locked once a torrent was started stay locked while it runs.
    /// </summary>
    public sealed partial class TorrentSettingsViewModel : ViewModelBase
    {
        /// <summary>The highest speed, stop value and random range limit the boxes take.</summary>
        public const decimal MaxNumber = 1_000_000_000m;

        /// <summary>A "+ random" range may be below zero, which takes speed off instead of adding it.</summary>
        public const decimal MinRandom = -MaxNumber;

        public const decimal MinIntervalSeconds = 60m;

        public const decimal MaxIntervalSeconds = 24 * 60 * 60m;

        public const decimal MaxPort = 65535m;

        private const int PeerIdLength = 20;

        private readonly ClientProfileCatalog catalog;
        private readonly TorrentSessionFactory? factory;
        private bool suppressVersionReset;
        private string? lastValidationMessage;

        /// <summary>The client in the settings when the program does not have it, until another one is picked.</summary>
        private string? missingClient;

        /// <summary>Counts what makes an identity that is still being searched for unwanted.</summary>
        private int identityChanges;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ClientName))]
        [NotifyPropertyChangedFor(nameof(DefaultNumWant))]
        private string clientFamily;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(ClientName))]
        [NotifyPropertyChangedFor(nameof(DefaultNumWant))]
        private string clientVersion;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanEditIdentity))]
        [NotifyPropertyChangedFor(nameof(PeerIdWarning))]
        private bool useAutomaticIdentity = true;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(PeerIdWarning))]
        private string peerId = string.Empty;

        [ObservableProperty]
        private string key = string.Empty;

        [ObservableProperty]
        private decimal? port;

        [ObservableProperty]
        private decimal? numWant;

        [ObservableProperty]
        private string identityStatus = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(CanRegenerateIdentity))]
        private bool isGeneratingIdentity;

        [ObservableProperty]
        private decimal? uploadKb = 60m;

        [ObservableProperty]
        private decimal? downloadKb = 30m;

        [ObservableProperty]
        private bool uploadRandomEnabled = true;

        [ObservableProperty]
        private decimal? uploadRandomMinKb = 1m;

        [ObservableProperty]
        private decimal? uploadRandomMaxKb = 10m;

        [ObservableProperty]
        private bool downloadRandomEnabled = true;

        [ObservableProperty]
        private decimal? downloadRandomMinKb = 1m;

        [ObservableProperty]
        private decimal? downloadRandomMaxKb = 10m;

        [ObservableProperty]
        private bool nextUpdateRandomUpload;

        [ObservableProperty]
        private decimal? nextUpdateUploadMinKb = 10m;

        [ObservableProperty]
        private decimal? nextUpdateUploadMaxKb = 50m;

        [ObservableProperty]
        private bool nextUpdateRandomDownload;

        [ObservableProperty]
        private decimal? nextUpdateDownloadMinKb = 10m;

        [ObservableProperty]
        private decimal? nextUpdateDownloadMaxKb = 100m;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(DefaultNumWant))]
        private decimal? finishedPercent = 0m;

        [ObservableProperty]
        private decimal? intervalSeconds = 1800m;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(StopValueUnit))]
        [NotifyPropertyChangedFor(nameof(IsStopValueVisible))]
        private StopConditionType stopType = StopConditionType.Never;

        [ObservableProperty]
        private decimal? stopValue = 0m;

        [ObservableProperty]
        private bool ignoreFailureReason;

        [ObservableProperty]
        private bool stopUploadWhenNoLeechers = true;

        [ObservableProperty]
        private bool requestScrape = true;

        [ObservableProperty]
        private bool useTcpListener = true;

        [ObservableProperty]
        private bool enableLog = true;

        [ObservableProperty]
        private bool ignoreCertificateErrors;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsProxyConfigured))]
        private ProxyType proxyType = ProxyType.None;

        [ObservableProperty]
        private string proxyHost = string.Empty;

        [ObservableProperty]
        private decimal? proxyPort;

        [ObservableProperty]
        private string proxyUsername = string.Empty;

        [ObservableProperty]
        private string proxyPassword = string.Empty;

        [ObservableProperty]
        [NotifyPropertyChangedFor(nameof(IsLocked))]
        [NotifyPropertyChangedFor(nameof(CanEditIdentity))]
        [NotifyPropertyChangedFor(nameof(CanRegenerateIdentity))]
        private bool isRunning;

        public TorrentSettingsViewModel(ClientProfileCatalog catalog, TorrentSessionFactory? factory = null, TorrentSettings? settings = null)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.factory = factory;
            this.Families = new ObservableCollection<string>(catalog.Families);
            this.clientFamily = catalog.Default.Family;
            this.clientVersion = catalog.Default.Version;
            this.Versions = new ObservableCollection<string>(catalog.VersionsOf(this.clientFamily));
            if (settings is not null)
            {
                this.LoadFrom(settings);
            }
        }

        public static IReadOnlyList<StopConditionType> StopTypes { get; } = Enum.GetValues<StopConditionType>();

        public static IReadOnlyList<ProxyType> ProxyTypes { get; } = Enum.GetValues<ProxyType>();

        public ObservableCollection<string> Families { get; }

        public ObservableCollection<string> Versions { get; }

        /// <summary>
        /// Gets the name of the profile picked by its family and version. For a client the program does not have it is the
        /// one used in its place.
        /// </summary>
        public string ClientName => this.catalog.Find(this.ClientFamily, this.ClientVersion)?.Name ?? $"{this.ClientFamily} {this.ClientVersion}".Trim();

        /// <summary>Gets a value indicating whether the torrent runs: the fields the engine cannot change mid-flight are disabled.</summary>
        public bool IsLocked => this.IsRunning;

        /// <summary>
        /// Gets a value indicating whether the identity boxes take a value: only for a custom identity, since an automatic
        /// one always uses the client's own values (what was typed there used to be ignored), and not while the torrent
        /// runs, as it keeps the identity it started with.
        /// </summary>
        public bool CanEditIdentity => !this.UseAutomaticIdentity && !this.IsLocked;

        public bool CanRegenerateIdentity => !this.IsGeneratingIdentity && !this.IsLocked;

        /// <summary>
        /// Gets the number of peers the client asks for by itself, shown in the box while it is empty. Some ask for fewer once
        /// they seed, and some do not say one.
        /// </summary>
        public string DefaultNumWant => this.catalog.TryGet(this.ClientName, out var profile)
            ? AnnounceUrlBuilder.NumWantOf(profile, (this.FinishedPercent >= 100 && profile.SeedingNumWant is { } seeding ? seeding : profile.DefaultNumWant).ToString(CultureInfo.InvariantCulture))
            : string.Empty;

        /// <summary>
        /// Gets the warning about a peer ID that is not 20 bytes long, or null. Trackers refuse one, but it is up to the
        /// user, so it does not make the settings invalid.
        /// </summary>
        public string? PeerIdWarning
        {
            get
            {
                if (this.UseAutomaticIdentity || string.IsNullOrWhiteSpace(this.PeerId))
                {
                    return null;
                }

                var length = PercentEncoding.Decode(this.PeerId).Length;
                return length == PeerIdLength
                    ? null
                    : string.Format(CultureInfo.CurrentCulture, Strings.PeerIdLengthWarning, PeerIdLength, length);
            }
        }

        /// <summary>Gets a value indicating whether the settings can be used as they are.</summary>
        public bool IsValid => this.ValidationMessage is null;

        /// <summary>
        /// Gets what is wrong with the settings, or null. The number boxes only take numbers in their range, which leaves
        /// one that was emptied, a range that ends before it starts and a proxy without an address. A range that is
        /// switched off, a stop value without a stop condition and an address without a proxy type do not matter. A target
        /// of 0 is reached before the torrent has done anything.
        /// </summary>
        public string? ValidationMessage =>
            Missing(Strings.LabelUploadSpeed, this.UploadKb)
            ?? RangeProblem(BoxNames.UploadRandom, this.UploadRandomEnabled, this.UploadRandomMinKb, this.UploadRandomMaxKb)
            ?? Missing(Strings.LabelDownloadSpeed, this.DownloadKb)
            ?? RangeProblem(BoxNames.DownloadRandom, this.DownloadRandomEnabled, this.DownloadRandomMinKb, this.DownloadRandomMaxKb)
            ?? RangeProblem(Strings.Upload, this.NextUpdateRandomUpload, this.NextUpdateUploadMinKb, this.NextUpdateUploadMaxKb)
            ?? RangeProblem(Strings.Download, this.NextUpdateRandomDownload, this.NextUpdateDownloadMinKb, this.NextUpdateDownloadMaxKb)
            ?? Missing(Strings.LabelFinished, this.FinishedPercent)
            ?? Missing(Strings.LabelUpdateInterval, this.IntervalSeconds)
            ?? (this.IsStopValueVisible ? Missing(Strings.LabelStop, this.StopValue == 0 && IsTarget(this.StopType) ? null : this.StopValue) : null)
            ?? (this.IsProxyConfigured && string.IsNullOrWhiteSpace(this.ProxyHost) ? Missing(BoxNames.ProxyHost, null) : null)
            ?? (this.IsProxyConfigured ? Missing(BoxNames.ProxyPort, this.ProxyPort) : null);

        public bool IsProxyConfigured => this.ProxyType != ProxyType.None;

        public bool IsStopValueVisible => this.StopType != StopConditionType.Never;

        public string StopValueUnit => this.StopType switch
        {
            StopConditionType.AfterSeconds => Strings.UnitSeconds,
            StopConditionType.UploadedAboveMb or StopConditionType.DownloadedAboveMb => Strings.UnitMegabytes,
            StopConditionType.LeecherSeederRatioBelow or StopConditionType.UploadDownloadRatioAtLeast => Strings.UnitRatio,
            _ => string.Empty,
        };

        /// <summary>
        /// Fills the editor from a settings record. What the boxes would not take (an old session may have a range the
        /// wrong way round, or a negative speed) is put right, so that the torrent can start.
        /// </summary>
        public void LoadFrom(TorrentSettings settings)
        {
            ArgumentNullException.ThrowIfNull(settings);
            var profile = this.catalog.GetByName(settings.ClientName);

            this.identityChanges++;
            this.suppressVersionReset = true;
            this.ClientFamily = profile.Family;
            this.suppressVersionReset = false;
            this.ClientVersion = profile.Version;
            this.missingClient = this.catalog.Contains(settings.ClientName) ? null : settings.ClientName;

            this.UseAutomaticIdentity = settings.IdentityMode == IdentityMode.Automatic;
            this.PeerId = settings.CustomPeerId ?? string.Empty;
            this.Key = settings.CustomKey ?? string.Empty;
            this.Port = ParseWhole(settings.CustomPort, 1, MaxPort);
            this.NumWant = ParseWhole(settings.CustomNumWant, 0, MaxNumber);

            this.UploadKb = Math.Clamp(settings.UploadRateBytes / 1024m, 0, MaxNumber);
            this.DownloadKb = Math.Clamp(settings.DownloadRateBytes / 1024m, 0, MaxNumber);
            this.UploadRandomEnabled = settings.UploadRandomEnabled;
            (this.UploadRandomMinKb, this.UploadRandomMaxKb) = ToRange(settings.UploadRandomMinKb, settings.UploadRandomMaxKb, MinRandom);
            this.DownloadRandomEnabled = settings.DownloadRandomEnabled;
            (this.DownloadRandomMinKb, this.DownloadRandomMaxKb) = ToRange(settings.DownloadRandomMinKb, settings.DownloadRandomMaxKb, MinRandom);

            this.NextUpdateRandomUpload = settings.NextUpdateRandomUpload;
            (this.NextUpdateUploadMinKb, this.NextUpdateUploadMaxKb) = ToRange(settings.NextUpdateUploadMinKb, settings.NextUpdateUploadMaxKb, 0);
            this.NextUpdateRandomDownload = settings.NextUpdateRandomDownload;
            (this.NextUpdateDownloadMinKb, this.NextUpdateDownloadMaxKb) = ToRange(settings.NextUpdateDownloadMinKb, settings.NextUpdateDownloadMaxKb, 0);

            this.FinishedPercent = ToDecimal(settings.FinishedPercent, 100);
            this.IntervalSeconds = Math.Clamp(settings.IntervalSeconds, MinIntervalSeconds, MaxIntervalSeconds);
            this.StopType = settings.Stop.Type;
            this.StopValue = ToDecimal(settings.Stop.Value, MaxNumber);

            this.IgnoreFailureReason = settings.IgnoreFailureReason;
            this.StopUploadWhenNoLeechers = settings.StopUploadWhenNoLeechers;
            this.RequestScrape = settings.RequestScrape;
            this.UseTcpListener = settings.UseTcpListener;
            this.EnableLog = settings.EnableLog;
            this.IgnoreCertificateErrors = settings.IgnoreCertificateErrors;

            this.ProxyType = settings.Proxy.Type;
            this.ProxyHost = settings.Proxy.Host;
            this.ProxyPort = settings.Proxy.Port is > 0 and <= (int)MaxPort ? settings.Proxy.Port : null;
            this.ProxyUsername = settings.Proxy.Username;
            this.ProxyPassword = settings.Proxy.Password;
        }

        /// <summary>
        /// Builds a settings record from the editor; only a valid one gives exactly what the boxes show. A client the program
        /// does not have stays in it: its version may be gone for good, but it may also be one of the user's own whose file
        /// cannot be read this time.
        /// </summary>
        public TorrentSettings ToSettings() => new()
        {
            ClientName = this.missingClient ?? this.ClientName,
            IdentityMode = this.UseAutomaticIdentity ? IdentityMode.Automatic : IdentityMode.Custom,
            CustomPeerId = NullIfBlank(this.PeerId),
            CustomKey = NullIfBlank(this.Key),
            CustomPort = this.Port is { } port ? ToWhole(port).ToString(CultureInfo.InvariantCulture) : null,
            CustomNumWant = this.NumWant is { } numWant ? ToWhole(numWant).ToString(CultureInfo.InvariantCulture) : null,
            UploadRateBytes = ToBytes(Math.Clamp(this.UploadKb ?? 0, 0, MaxNumber)),
            DownloadRateBytes = ToBytes(Math.Clamp(this.DownloadKb ?? 0, 0, MaxNumber)),
            UploadRandomEnabled = this.UploadRandomEnabled,
            UploadRandomMinKb = ToWhole(this.UploadRandomMinKb),
            UploadRandomMaxKb = ToWhole(this.UploadRandomMaxKb),
            DownloadRandomEnabled = this.DownloadRandomEnabled,
            DownloadRandomMinKb = ToWhole(this.DownloadRandomMinKb),
            DownloadRandomMaxKb = ToWhole(this.DownloadRandomMaxKb),
            NextUpdateRandomUpload = this.NextUpdateRandomUpload,
            NextUpdateUploadMinKb = ToWhole(this.NextUpdateUploadMinKb),
            NextUpdateUploadMaxKb = ToWhole(this.NextUpdateUploadMaxKb),
            NextUpdateRandomDownload = this.NextUpdateRandomDownload,
            NextUpdateDownloadMinKb = ToWhole(this.NextUpdateDownloadMinKb),
            NextUpdateDownloadMaxKb = ToWhole(this.NextUpdateDownloadMaxKb),
            FinishedPercent = Math.Clamp(ToDouble(this.FinishedPercent), 0, 100),
            IntervalSeconds = (int)Math.Clamp(this.IntervalSeconds ?? 1800, MinIntervalSeconds, MaxIntervalSeconds),
            Stop = new StopCondition { Type = this.StopType, Value = ToDouble(this.StopValue) },
            IgnoreFailureReason = this.IgnoreFailureReason,
            StopUploadWhenNoLeechers = this.StopUploadWhenNoLeechers,
            RequestScrape = this.RequestScrape,
            UseTcpListener = this.UseTcpListener,
            EnableLog = this.EnableLog,
            IgnoreCertificateErrors = this.IgnoreCertificateErrors,
            Proxy = new ProxySettings
            {
                Type = this.ProxyType,
                Host = this.ProxyHost.Trim(),
                Port = ToWhole(this.ProxyPort),
                Username = this.ProxyUsername,
                Password = this.ProxyPassword,
            },
        };

        /// <summary>
        /// Gets a speed in bytes per second. The boxes show six decimals of it in kilobytes, which is a little less than it is:
        /// cutting the bytes off would make it one lower each time what they show is typed in again, and 0 in the end.
        /// </summary>
        internal static long ToBytes(decimal kilobytes) => (long)Math.Round(kilobytes * 1024m);

        /// <summary>Tells the form and the commands when a change made the settings valid or invalid.</summary>
        protected override void OnPropertyChanged(PropertyChangedEventArgs e)
        {
            base.OnPropertyChanged(e);
            if (e.PropertyName is nameof(this.ValidationMessage) or nameof(this.IsValid) || this.ValidationMessage == this.lastValidationMessage)
            {
                return;
            }

            this.lastValidationMessage = this.ValidationMessage;
            this.OnPropertyChanged(nameof(this.ValidationMessage));
            this.OnPropertyChanged(nameof(this.IsValid));
        }

        private static string? Missing(string label, decimal? value) =>
            value is null ? string.Format(CultureInfo.CurrentCulture, Strings.ValidationMissing, label) : null;

        private static string? RangeProblem(string label, bool isEnabled, decimal? min, decimal? max)
        {
            if (!isEnabled)
            {
                return null;
            }

            return Missing(label, min) ?? Missing(label, max)
                ?? (min > max ? string.Format(CultureInfo.CurrentCulture, Strings.ValidationRange, label) : null);
        }

        private static (decimal Min, decimal Max) ToRange(int first, int second, decimal lowest) =>
            (Math.Clamp(Math.Min(first, second), lowest, MaxNumber), Math.Clamp(Math.Max(first, second), lowest, MaxNumber));

        private static decimal? ParseWhole(string? text, decimal min, decimal max) =>
            int.TryParse(text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var value) && value >= min && value <= max ? value : null;

        private static int ToWhole(decimal? value) => (int)Math.Clamp(decimal.Truncate(value ?? 0), int.MinValue, int.MaxValue);

        /// <summary>
        /// Goes through the text, as a cast rounds to 15 digits: a torrent that is 99.99999999999999 percent finished would
        /// become a complete one, a seed.
        /// </summary>
        private static decimal ToDecimal(double value, decimal max)
        {
            if (value >= (double)max)
            {
                return max;
            }

            return value > 0 ? decimal.Parse(value.ToString("R", CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture) : 0;
        }

        private static double ToDouble(decimal? value) =>
            double.Parse((value ?? 0).ToString(CultureInfo.InvariantCulture), NumberStyles.Float, CultureInfo.InvariantCulture);

        private static decimal DefaultStopValue(StopConditionType type) => type switch
        {
            StopConditionType.AfterSeconds => 3600,
            StopConditionType.SeedersBelow or StopConditionType.LeechersBelow => 10,
            StopConditionType.UploadedAboveMb or StopConditionType.DownloadedAboveMb => 1024,
            StopConditionType.LeecherSeederRatioBelow or StopConditionType.UploadDownloadRatioAtLeast => 1,
            _ => 0,
        };

        /// <summary>Gets whether a torrent stops when it has got as far as the value, and not when something falls below it.</summary>
        private static bool IsTarget(StopConditionType type) => type is StopConditionType.AfterSeconds or StopConditionType.UploadedAboveMb
            or StopConditionType.DownloadedAboveMb or StopConditionType.UploadDownloadRatioAtLeast;

        private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value;

        partial void OnClientFamilyChanged(string value)
        {
            missingClient = null;
            Versions.Clear();
            foreach (var version in catalog.VersionsOf(value))
            {
                Versions.Add(version);
            }

            if (!suppressVersionReset && Versions.Count > 0)
            {
                ClientVersion = Versions[0];
            }
        }

        partial void OnClientVersionChanged(string value) => missingClient = null;

        partial void OnPeerIdChanged(string value) => identityChanges++;

        partial void OnKeyChanged(string value) => identityChanges++;

        partial void OnPortChanged(decimal? value) => identityChanges++;

        partial void OnNumWantChanged(decimal? value) => identityChanges++;

        partial void OnIsRunningChanged(bool value) => identityChanges++;

        partial void OnStopTypeChanged(StopConditionType value) => StopValue = DefaultStopValue(value);

        /// <summary>Generates or copies fresh identity values, off the UI thread (the memory scan can take seconds).</summary>
        [RelayCommand]
        private async Task RegenerateIdentityAsync()
        {
            if (this.factory is null || !this.CanRegenerateIdentity)
            {
                return;
            }

            this.IsGeneratingIdentity = true;
            this.IdentityStatus = Strings.IdentityGenerating;
            var changes = this.identityChanges;
            try
            {
                TorrentSettings settings;
                ClientIdentity identity;
                string? searchResult;
                do
                {
                    searchResult = null;
                    settings = this.ToSettings() with { ClientName = this.ClientName, IdentityMode = IdentityMode.Automatic };
                    identity = await Task.Run(() => this.factory.CreateIdentity(settings, message => searchResult = message));
                }
                while (this.ClientName != settings.ClientName && changes == this.identityChanges); // another one was picked while it searched

                if (changes != this.identityChanges)
                {
                    // Values were typed in or put back, or the torrent was started with those that were there.
                    this.IdentityStatus = string.Empty;
                    return;
                }

                this.PeerId = identity.PeerId;
                this.Key = identity.Key;
                this.Port = ParseWhole(identity.Port, 1, MaxPort);
                this.NumWant = ParseWhole(identity.NumWant, 0, MaxNumber);

                // Why nothing was copied is the last thing the search says; there is none for most clients, and on macOS.
                this.IdentityStatus = identity.Source == ClientIdentitySource.CopiedFromProcess
                    ? string.Format(CultureInfo.CurrentCulture, Strings.IdentityCopied, this.ClientName)
                    : $"{Strings.IdentityGenerated} {searchResult}".TrimEnd();
            }
            catch (Exception ex)
            {
                this.IdentityStatus = ex.Message;
            }
            finally
            {
                this.IsGeneratingIdentity = false;
            }
        }
    }
}
