namespace RatioMaster.Core.Tests.Sessions
{
    using RatioMaster.Core.Abstractions;
    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Sessions;
    using RatioMaster.Core.Tests.Fakes;

    public class SessionIdentityTests
    {
        private static readonly ClientProfile Profile = ClientProfileCatalog.Load().GetByName("uTorrent 3.6.0");

        /// <summary>
        /// The rows of a torrent often announce at the same moment. One that had read the clock before the other made the
        /// new key took that for a clock set back, and made another one.
        /// </summary>
        [Fact]
        public async Task RowsThatAnnounceTogetherWhenTheKeyIsDueGetTheSameNewOne()
        {
            var clock = new TickingClock();
            for (var round = 0; round < 200; round++)
            {
                var identity = new SessionIdentity(new ClientIdentity { PeerId = "-UT360S-abc", Key = "OLD", Port = "1", NumWant = "1" }, clock.Now);
                clock.Advance(TimeSpan.FromMinutes(11));
                using var together = new Barrier(4);

                var keys = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => Task.Run(() =>
                {
                    together.SignalAndWait(TimeSpan.FromSeconds(20));
                    return identity.ForAnnounce(Profile, SystemRandomSource.Instance, clock).Key;
                })));

                Assert.Single(keys.Distinct());
                Assert.NotEqual("OLD", keys[0]);
            }
        }

        /// <summary>A clock on which some time passes with every look at it.</summary>
        private sealed class TickingClock : ISystemClock
        {
            private long ticks = new DateTimeOffset(2026, 9, 6, 12, 0, 0, TimeSpan.Zero).Ticks;

            public DateTimeOffset Now => new(Interlocked.Increment(ref this.ticks), TimeSpan.Zero);

            public void Advance(TimeSpan by) => Interlocked.Add(ref this.ticks, by.Ticks);
        }
    }
}
