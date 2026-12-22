namespace RatioMaster.Core.Tests.Fakes
{
    /// <summary>The clock of what waits on timers: it stands still until a test moves it on.</summary>
    internal sealed class FakeTimeProvider : TimeProvider
    {
        private readonly Lock gate = new();
        private readonly List<FakeTimer> timers = [];
        private Action? onNextReading;
        private long now;

        public override long TimestampFrequency => TimeSpan.TicksPerSecond;

        private long Now
        {
            get
            {
                lock (this.gate)
                {
                    return this.now;
                }
            }
        }

        public override long GetTimestamp()
        {
            Interlocked.Exchange(ref this.onNextReading, null)?.Invoke();
            return this.Now;
        }

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            var timer = new FakeTimer(this, () => callback(state));
            timer.Change(dueTime, period);
            return timer;
        }

        /// <summary>Does something when somebody looks at the clock the next time, who then waits for it.</summary>
        public void OnNextReading(Action action) => this.onNextReading = action;

        /// <summary>Moves the clock on without a timer going off: they are held up, or the computer sleeps.</summary>
        public void Skip(TimeSpan by)
        {
            lock (this.gate)
            {
                this.now += by.Ticks;
            }
        }

        /// <summary>Moves the clock on, and sets off the timers that are due on the way, each at its time.</summary>
        public void Advance(TimeSpan by)
        {
            var end = this.Now + by.Ticks;
            while (this.NextDue(end) is { } timer)
            {
                timer.GoOff();
            }
        }

        private FakeTimer? NextDue(long end)
        {
            lock (this.gate)
            {
                var next = this.timers.Where(t => t.DueAt <= end).MinBy(t => t.DueAt);
                this.now = Math.Max(this.now, next?.DueAt ?? end);
                next?.Repeat();
                return next;
            }
        }

        private sealed class FakeTimer(FakeTimeProvider clock, Action callback) : ITimer
        {
            private long period;

            public long DueAt { get; private set; }

            public void GoOff() => callback();

            public bool Change(TimeSpan dueTime, TimeSpan period)
            {
                lock (clock.gate)
                {
                    clock.timers.Remove(this);
                    this.DueAt = clock.now + dueTime.Ticks;
                    this.period = period.Ticks;
                    if (dueTime >= TimeSpan.Zero)
                    {
                        clock.timers.Add(this);
                    }

                    return true;
                }
            }

            /// <summary>Sets the next time of a timer that goes off again and again; one that does not is through.</summary>
            public void Repeat()
            {
                this.DueAt = clock.now + this.period;
                if (this.period <= 0)
                {
                    clock.timers.Remove(this);
                }
            }

            public void Dispose()
            {
                lock (clock.gate)
                {
                    clock.timers.Remove(this);
                }
            }

            public ValueTask DisposeAsync()
            {
                this.Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}
