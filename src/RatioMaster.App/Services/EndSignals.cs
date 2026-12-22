namespace RatioMaster.App.Services
{
    using System;
    using System.Linq;
    using System.Runtime.InteropServices;
    using System.Threading;

    /// <summary>
    /// Asks the program to end where Linux and macOS would just end it: at the end of a session without a session manager, by
    /// "kill", with Ctrl+C or when the terminal it was started from is closed. A signal that was to be ignored from the start
    /// on (nohup) still is.
    /// </summary>
    internal sealed class EndSignals : IDisposable
    {
        private readonly PosixSignalRegistration[] registrations;
        private int received;

        public EndSignals(Action end)
        {
            this.registrations =
            [
                .. new[] { PosixSignal.SIGTERM, PosixSignal.SIGINT, PosixSignal.SIGHUP }.Select(signal => PosixSignalRegistration.Create(signal, context =>
                {
                    // The second one ends it at once, as the first one used to: it may hang.
                    if (Interlocked.Exchange(ref this.received, 1) == 0)
                    {
                        context.Cancel = true;
                        end();
                    }
                })),
            ];
        }

        public void Dispose()
        {
            foreach (var registration in this.registrations)
            {
                registration.Dispose();
            }
        }
    }
}
