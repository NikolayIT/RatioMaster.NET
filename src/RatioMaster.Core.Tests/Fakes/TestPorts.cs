namespace RatioMaster.Core.Tests.Fakes
{
    using System.Net;
    using System.Net.Sockets;

    /// <summary>
    /// Free ports for the listeners under test. The system gives outgoing connections, and listeners that leave the choice
    /// to it, the ports above these, so none of another test lands on one before it is opened. No two tests get the same.
    /// </summary>
    internal static class TestPorts
    {
        private const int First = 20_000;
        private const int Count = 12_000;

        private static int last = Random.Shared.Next(Count);

        public static int Next()
        {
            for (var attempt = 0; attempt < Count; attempt++)
            {
                var port = First + (Interlocked.Increment(ref last) % Count);
                using var probe = new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp);
                try
                {
                    probe.Bind(new IPEndPoint(IPAddress.Any, port));
                    return port;
                }
                catch (SocketException)
                {
                    // Another program has it, or the system keeps it for itself.
                }
            }

            throw new InvalidOperationException("No port is free.");
        }
    }
}
