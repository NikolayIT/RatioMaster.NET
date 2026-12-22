namespace RatioMaster.Core.Sessions
{
    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.MemoryScan;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Tracker;

    /// <summary>
    /// Resolves the client profile and identity for a torrent and builds a ready <see cref="TorrentSession"/>.
    /// Identity comes from the settings when custom, otherwise from another row of the same torrent that is running with
    /// the same client, otherwise from the running client's memory when that profile supports it, otherwise from the
    /// generator; the port, unless typed in, is the client's one port from <see cref="Ports"/>.
    /// </summary>
    public sealed class TorrentSessionFactory
    {
        private readonly ClientProfileCatalog catalog;
        private readonly ITrackerClient tracker;
        private readonly ClientIdentityGenerator generator;
        private readonly ClientValueScanner scanner;
        private readonly ILocalIpProvider localIpProvider;
        private readonly IRandomSource random;
        private readonly ISystemClock clock;
        private readonly PeerListenerPool listeners;
        private readonly Lock gate = new();

        /// <summary>The sessions that have not stopped, by the info hash of their torrent.</summary>
        private readonly Dictionary<string, List<TorrentSession>> running = new(StringComparer.Ordinal);

        public TorrentSessionFactory(
            ClientProfileCatalog catalog,
            ITrackerClient? tracker = null,
            ClientValueScanner? scanner = null,
            ILocalIpProvider? localIpProvider = null,
            IRandomSource? random = null,
            ISystemClock? clock = null,
            PeerListenerPool? listeners = null)
        {
            this.catalog = catalog ?? throw new ArgumentNullException(nameof(catalog));
            this.tracker = tracker ?? new TrackerClient();
            this.random = random ?? SystemRandomSource.Instance;
            this.generator = new ClientIdentityGenerator(this.random);
            this.scanner = scanner ?? new ClientValueScanner();
            this.localIpProvider = localIpProvider ?? LocalIpProvider.Instance;
            this.clock = clock ?? SystemClock.Instance;
            this.listeners = listeners ?? PeerListenerPool.Shared;
        }

        public ClientProfileCatalog Catalog => this.catalog;

        /// <summary>Gets the port each client listens on, which the application loads from and saves into its settings.</summary>
        public ClientPortBook Ports { get; } = new();

        /// <summary>
        /// Builds the identity a session would use, without creating the session (for the UI preview). It looks for the
        /// running client even when a search a moment ago found nothing: the user may just have started it.
        /// </summary>
        public ClientIdentity CreateIdentity(TorrentSettings settings, Action<string>? log = null) =>
            this.BuildIdentity(settings, log, ignoreRecentMiss: true).Current;

        /// <summary>
        /// Creates a session for a torrent with the given settings. While another row of the same torrent runs with the
        /// same client, the new one announces with its identity.
        /// </summary>
        public TorrentSession Create(TorrentDescriptor descriptor, TorrentSettings settings, Action<string>? log = null)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            ArgumentNullException.ThrowIfNull(settings);

            var profile = this.catalog.GetByName(settings.ClientName);
            var others = this.FindOthers(descriptor);
            var address = TrackerUrl.ForRequest(descriptor.TrackerUrl);

            // Torrents started together look for the running client once, not once each.
            var identity = this.BuildIdentity(settings, log, ignoreRecentMiss: false, FindShared(others, profile));
            var session = new TorrentSession(descriptor, profile, identity, settings, this.tracker, this.localIpProvider, this.random, this.clock, this.listeners)
            {
                RunsBefore = [.. others.Where(s => TrackerUrl.ForRequest(s.Descriptor.TrackerUrl) == address).Select(s => s.Ending)],
            };
            this.Track(session);
            return session;
        }

        private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

        /// <summary>Gets the identity made up for, or copied from the client to, a row of the torrent that runs with the same client.</summary>
        private static SessionIdentity? FindShared(List<TorrentSession> others, ClientProfile profile) =>
            others.Find(s => s.Profile.Name == profile.Name && s.Identity.Source != ClientIdentitySource.Custom)?.SharedIdentity;

        /// <summary>Puts what the user typed in over the values of an automatic identity.</summary>
        private static ClientIdentity Customize(ClientIdentity automatic, TorrentSettings settings) => new()
        {
            PeerId = string.IsNullOrWhiteSpace(settings.CustomPeerId) ? automatic.PeerId : PercentEncoding.EscapeTyped(settings.CustomPeerId),
            Key = string.IsNullOrWhiteSpace(settings.CustomKey) ? automatic.Key : PercentEncoding.EscapeTyped(settings.CustomKey),
            Port = Or(settings.CustomPort, automatic.Port),
            NumWant = Or(settings.CustomNumWant, automatic.NumWant),
            Source = ClientIdentitySource.Custom,
        };

        /// <summary>Gets the sessions of the same torrent that have not stopped.</summary>
        private List<TorrentSession> FindOthers(TorrentDescriptor descriptor)
        {
            lock (this.gate)
            {
                return this.running.TryGetValue(Convert.ToHexString(descriptor.InfoHash), out var sessions) ? [.. sessions] : [];
            }
        }

        /// <summary>Keeps the session among the running ones until it stops, and again when it is started again.</summary>
        private void Track(TorrentSession session)
        {
            var torrent = Convert.ToHexString(session.Descriptor.InfoHash);
            Add();
            session.StateChanged += (_, state) =>
            {
                if (state is TorrentSessionState.Starting)
                {
                    Add();
                }
                else if (state is TorrentSessionState.Stopped or TorrentSessionState.Error)
                {
                    Remove();
                }
            };

            void Add()
            {
                lock (this.gate)
                {
                    if (!this.running.TryGetValue(torrent, out var sessions))
                    {
                        this.running[torrent] = sessions = [];
                    }

                    if (!sessions.Contains(session))
                    {
                        sessions.Add(session);
                    }
                }
            }

            void Remove()
            {
                lock (this.gate)
                {
                    if (this.running.TryGetValue(torrent, out var sessions) && sessions.Remove(session) && sessions.Count == 0)
                    {
                        this.running.Remove(torrent);
                    }
                }
            }
        }

        /// <summary>
        /// Builds the identity for some settings: the <paramref name="shared"/> one, or else one of its own, with what the user
        /// typed in over it.
        /// </summary>
        private SessionIdentity BuildIdentity(TorrentSettings settings, Action<string>? log, bool ignoreRecentMiss, SessionIdentity? shared = null)
        {
            ArgumentNullException.ThrowIfNull(settings);
            var automatic = shared ?? new SessionIdentity(this.MakeIdentity(settings, log, ignoreRecentMiss), this.clock.Now);
            return settings.IdentityMode == IdentityMode.Custom ? new SessionIdentity(automatic, values => Customize(values, settings)) : automatic;
        }

        /// <summary>Makes up an identity or, when it is for an automatic one, copies that of the running client.</summary>
        private ClientIdentity MakeIdentity(TorrentSettings settings, Action<string>? log, bool ignoreRecentMiss)
        {
            var profile = this.catalog.GetByName(settings.ClientName);
            var generated = this.generator.Generate(profile);

            // One port for all of a client's torrents, kept from run to run, as a real client listens on one port. A
            // port typed in still wins, and one copied out of the running client below replaces it.
            if (settings.IdentityMode == IdentityMode.Automatic || string.IsNullOrWhiteSpace(settings.CustomPort))
            {
                var picked = generated.Port;
                generated = generated with { Port = this.Ports.GetOrPick(profile.Name, () => picked) };
            }

            if (settings.IdentityMode == IdentityMode.Automatic && this.scanner.TryScan(profile, generated, log, ignoreRecentMiss) is { } copied)
            {
                this.Ports.Remember(profile.Name, copied.Port);
                return copied;
            }

            return generated;
        }
    }
}
