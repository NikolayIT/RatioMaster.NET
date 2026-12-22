namespace RatioMaster.Core.Sessions
{
    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Clients;

    /// <summary>
    /// The identity a running torrent announces with. The rows of one torrent with different trackers share one, because
    /// in a real client they are one torrent, with one peer id and one key for all of its trackers (issue #59). A new key
    /// made for one of them is therefore the key of them all.
    /// </summary>
    internal sealed class SessionIdentity
    {
        private readonly Lock gate = new();
        private readonly Func<ClientIdentity, ClientIdentity> customize;
        private readonly SessionIdentity? automatic;
        private ClientIdentity current;
        private DateTimeOffset keyMadeAt;

        public SessionIdentity(ClientIdentity identity, DateTimeOffset now)
        {
            this.current = identity ?? throw new ArgumentNullException(nameof(identity));
            this.customize = values => values;
            this.keyMadeAt = now;
        }

        /// <summary>
        /// Initializes a new instance of the <see cref="SessionIdentity"/> class for an identity the user typed in: what they
        /// left blank is that of <paramref name="automatic"/>, a new key it gets later included.
        /// </summary>
        public SessionIdentity(SessionIdentity automatic, Func<ClientIdentity, ClientIdentity> customize)
        {
            this.automatic = automatic ?? throw new ArgumentNullException(nameof(automatic));
            this.customize = customize ?? throw new ArgumentNullException(nameof(customize));
            this.current = automatic.Current;
        }

        public ClientIdentity Current
        {
            get
            {
                if (this.automatic is not null)
                {
                    return this.customize(this.automatic.Current);
                }

                lock (this.gate)
                {
                    return this.current;
                }
            }
        }

        /// <summary>
        /// Gets the identity for an announce, with a new key when the emulated client would have made one. uTorrent and
        /// BitTorrent do every ten minutes, so a session that announced the same key for hours would not look like them. Only
        /// a generated identity gets one: a key read out of the real client's memory, or typed by the user, is theirs to keep.
        /// </summary>
        public ClientIdentity ForAnnounce(ClientProfile profile, IRandomSource random, ISystemClock clock)
        {
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(random);
            ArgumentNullException.ThrowIfNull(clock);
            if (this.automatic is not null)
            {
                return this.customize(this.automatic.ForAnnounce(profile, random, clock));
            }

            lock (this.gate)
            {
                // Read in here: two rows that announce at the same moment would otherwise see each other's time as a clock
                // set back, and make a key each.
                var now = clock.Now;
                if (profile.KeyRefresh == KeyRefreshPolicy.Timed && this.current.Source == ClientIdentitySource.Generated && this.IsKeyOld(profile, now))
                {
                    this.keyMadeAt = now;
                    this.current = this.current with { Key = new ClientIdentityGenerator(random).GenerateValue(profile.Key) };
                }

                return this.current;
            }
        }

        /// <summary>Measured both ways, so a clock set back does not keep a key for longer.</summary>
        private bool IsKeyOld(ClientProfile profile, DateTimeOffset now)
        {
            var age = now - this.keyMadeAt;
            return age < TimeSpan.Zero || age >= TimeSpan.FromMinutes(Math.Max(1, profile.KeyRefreshMinutes));
        }
    }
}
