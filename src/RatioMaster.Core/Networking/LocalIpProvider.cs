namespace RatioMaster.Core.Networking
{
    using System.Net;
    using System.Net.NetworkInformation;
    using System.Net.Sockets;

    public sealed class LocalIpProvider : ILocalIpProvider
    {
        public const string Fallback = "127.0.0.1";

        public static LocalIpProvider Instance { get; } = new();

        public ValueTask<string> GetLocalIpAsync(CancellationToken cancellationToken = default) => new(Resolve());

        /// <summary>
        /// Gets the address this computer reaches the internet from. Connecting a UDP socket sends nothing, but makes the
        /// system pick the route, and so the address; 192.0.2.1 is an address reserved for documentation (RFC 5737).
        /// </summary>
        private static string Resolve()
        {
            try
            {
                using var socket = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp);
                socket.Connect(IPAddress.Parse("192.0.2.1"), 9);
                if (socket.LocalEndPoint is IPEndPoint { Address: { } routed } && !IPAddress.IsLoopback(routed) && !routed.Equals(IPAddress.Any))
                {
                    return routed.ToString();
                }
            }
            catch (SocketException)
            {
                // No way to the internet over IPv4: take the first address there is.
            }

            return FirstAdapterAddress();
        }

        private static string FirstAdapterAddress()
        {
            try
            {
                foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (nic.OperationalStatus != OperationalStatus.Up
                        || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback)
                    {
                        continue;
                    }

                    foreach (var address in nic.GetIPProperties().UnicastAddresses)
                    {
                        if (address.Address.AddressFamily == AddressFamily.InterNetwork
                            && !IPAddress.IsLoopback(address.Address))
                        {
                            return address.Address.ToString();
                        }
                    }
                }
            }
            catch (NetworkInformationException)
            {
                // Fall through to the loopback fallback.
            }

            return Fallback;
        }
    }
}
