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

        /// <summary>The sessions that have not stopped, by the torrent and the client they announce it with.</summary>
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
            this.BuildIdentity(settings, log, ignoreRecentMiss: true);

        /// <summary>
        /// Creates a session for a torrent with the given settings. While another row of the same torrent runs with the
        /// same client, the new one announces with its identity.
        /// </summary>
        public TorrentSession Create(TorrentDescriptor descriptor, TorrentSettings settings, Action<string>? log = null)
        {
            ArgumentNullException.ThrowIfNull(descriptor);
            ArgumentNullException.ThrowIfNull(settings);

            var profile = this.catalog.GetByName(settings.ClientName);
            var torrent = profile.Name + " " + Convert.ToHexString(descriptor.InfoHash);
            var shared = this.FindShared(torrent);
            SessionIdentity identity;
            if (shared is not null && settings.IdentityMode == IdentityMode.Automatic)
            {
                identity = shared;
            }
            else
            {
                // Torrents started together look for the running client once, not once each.
                identity = new SessionIdentity(this.BuildIdentity(settings, log, ignoreRecentMiss: false, shared?.Current), this.clock.Now);
            }

            var session = new TorrentSession(descriptor, profile, identity, settings, this.tracker, this.localIpProvider, this.random, this.clock, this.listeners);
            this.Track(torrent, session);
            return session;
        }

        private static string Or(string? value, string fallback) => string.IsNullOrWhiteSpace(value) ? fallback : value;

        /// <summary>Gets the identity made up for, or copied from the client to, a row of the torrent that is running.</summary>
        private SessionIdentity? FindShared(string torrent)
        {
            lock (this.gate)
            {
                return this.running.TryGetValue(torrent, out var sessions)
                    ? sessions.Find(s => s.Identity.Source != ClientIdentitySource.Custom)?.SharedIdentity
                    : null;
            }
        }

        /// <summary>Keeps the session among the running ones until it stops, and again when it is started again.</summary>
        private void Track(string torrent, TorrentSession session)
        {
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

        /// <summary>Builds an identity from the settings; <paramref name="shared"/> fills what a custom one leaves blank.</summary>
        private ClientIdentity BuildIdentity(TorrentSettings settings, Action<string>? log, bool ignoreRecentMiss, ClientIdentity? shared = null)
        {
            ArgumentNullException.ThrowIfNull(settings);
            var profile = this.catalog.GetByName(settings.ClientName);
            var generated = shared ?? this.generator.Generate(profile);

            // One port for all of a client's torrents, kept from run to run, as a real client listens on one port. A
            // port typed in still wins, and one copied out of the running client below replaces it.
            if (settings.IdentityMode == IdentityMode.Automatic || string.IsNullOrWhiteSpace(settings.CustomPort))
            {
                var picked = generated.Port;
                generated = generated with { Port = this.Ports.GetOrPick(profile.Name, () => picked) };
            }

            if (settings.IdentityMode == IdentityMode.Custom)
            {
                return new ClientIdentity
                {
                    PeerId = Or(settings.CustomPeerId, generated.PeerId),
                    Key = Or(settings.CustomKey, generated.Key),
                    Port = Or(settings.CustomPort, generated.Port),
                    NumWant = Or(settings.CustomNumWant, generated.NumWant),
                    Source = ClientIdentitySource.Custom,
                };
            }

            if (this.scanner.TryScan(profile, generated, log, ignoreRecentMiss) is { } copied)
            {
                this.Ports.Remember(profile.Name, copied.Port);
                return copied;
            }

            return generated;
        }
    }
}
