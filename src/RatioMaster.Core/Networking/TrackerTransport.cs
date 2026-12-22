namespace RatioMaster.Core.Networking
{
    using System.Net.Security;
    using System.Net.Sockets;
    using System.Security.Authentication;
    using System.Security.Cryptography.X509Certificates;

    using RatioMaster.Core.Resources;

    /// <summary>
    /// The default transport: a dual-stack socket to the tracker (or proxy), the SOCKS/HTTP CONNECT handshake,
    /// and optional TLS. This is the managed replacement for the old BytesRoads SocketEx.
    /// </summary>
    public sealed class TrackerTransport : ITrackerTransport
    {
        public static TrackerTransport Instance { get; } = new();

        public async Task<Stream> ConnectAsync(
            string host,
            int port,
            bool useTls,
            bool ignoreCertificateErrors,
            ProxySettings proxy,
            CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(host);
            ArgumentNullException.ThrowIfNull(proxy);

            var firstHopHost = proxy.IsDirect ? host : proxy.Host;
            var firstHopPort = proxy.IsDirect ? port : proxy.Port;

            var socket = await ConnectSocketAsync(firstHopHost, firstHopPort, cancellationToken).ConfigureAwait(false);
            Stream stream = new NetworkStream(socket, ownsSocket: true);
            try
            {
                await ConnectThroughAsync(proxy, stream, host, port, cancellationToken).ConfigureAwait(false);
                if (useTls)
                {
                    stream = await AuthenticateTlsAsync(stream, host, ignoreCertificateErrors, cancellationToken).ConfigureAwait(false);
                }

                return stream;
            }
            catch
            {
                await stream.DisposeAsync().ConfigureAwait(false);
                throw;
            }
        }

        /// <summary>
        /// A dual-stack socket so IPv6-only trackers work (DualMode maps IPv4 targets automatically), or a plain
        /// IPv4 socket on machines where IPv6 is switched off, where creating an IPv6 socket fails outright.
        /// </summary>
        internal static Socket CreateSocket(bool ipv6Supported)
        {
            if (!ipv6Supported)
            {
                return new Socket(AddressFamily.InterNetwork, SocketType.Stream, ProtocolType.Tcp) { NoDelay = true };
            }

            return new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp)
            {
                DualMode = true,
                NoDelay = true,
            };
        }

        /// <summary>Asks the proxy, if there is one, for a connection to the tracker.</summary>
        private static async Task ConnectThroughAsync(ProxySettings proxy, Stream stream, string host, int port, CancellationToken cancellationToken)
        {
            try
            {
                switch (proxy.Type)
                {
                    case ProxyType.None:
                        break;
                    case ProxyType.HttpConnect:
                        await HttpConnectProxy.ConnectAsync(stream, host, port, proxy, cancellationToken).ConfigureAwait(false);
                        break;
                    case ProxyType.Socks4:
                        await Socks4Proxy.ConnectAsync(stream, host, port, socks4a: false, proxy, cancellationToken).ConfigureAwait(false);
                        break;
                    case ProxyType.Socks4a:
                        await Socks4Proxy.ConnectAsync(stream, host, port, socks4a: true, proxy, cancellationToken).ConfigureAwait(false);
                        break;
                    case ProxyType.Socks5:
                        await Socks5Proxy.ConnectAsync(stream, host, port, proxy, cancellationToken).ConfigureAwait(false);
                        break;
                    default:
                        throw new ProxyException($"Unsupported proxy type {proxy.Type}.");
                }
            }
            catch (IOException ex)
            {
                // A proxy of another type hangs up on what it does not understand.
                throw new ProxyException(Strings.ProxyClosedConnection, ex);
            }
        }

        private static async Task<Socket> ConnectSocketAsync(string host, int port, CancellationToken cancellationToken)
        {
            var socket = CreateSocket(Socket.OSSupportsIPv6);
            try
            {
                await socket.ConnectAsync(host, port, cancellationToken).ConfigureAwait(false);
                return socket;
            }
            catch
            {
                socket.Dispose();
                throw;
            }
        }

        /// <summary>
        /// Starts TLS. Only a certificate that is not trusted ends in an <see cref="AuthenticationException"/>, as that is
        /// what ignoring certificate errors helps against; a server that does not speak TLS on this port, or no version in
        /// common, is a failed connection like any other.
        /// </summary>
        private static async Task<SslStream> AuthenticateTlsAsync(Stream inner, string host, bool ignoreCertificateErrors, CancellationToken cancellationToken)
        {
            string? refused = null;
            var ssl = new SslStream(inner, leaveInnerStreamOpen: false, (_, _, chain, errors) =>
            {
                if (errors != SslPolicyErrors.None && !ignoreCertificateErrors)
                {
                    refused = Describe(errors, chain);
                }

                return refused is null;
            });
            try
            {
                await ssl.AuthenticateAsClientAsync(
                    new SslClientAuthenticationOptions { TargetHost = host },
                    cancellationToken).ConfigureAwait(false);
                return ssl;
            }
            catch (Exception ex)
            {
                await ssl.DisposeAsync().ConfigureAwait(false);
                if (ex is not AuthenticationException)
                {
                    throw;
                }

                throw refused is null
                    ? new IOException((ex.InnerException ?? ex).Message, ex)
                    : new AuthenticationException(refused, ex);
            }
        }

        /// <summary>Gets what is wrong with a certificate, as a sentence: the system's text about its chain, or the names of the errors.</summary>
        private static string Describe(SslPolicyErrors errors, X509Chain? chain)
        {
            var problems = chain?.ChainStatus.Select(status => status.StatusInformation.Trim()).Where(text => text.Length > 0) ?? [];
            if ((errors & ~SslPolicyErrors.RemoteCertificateChainErrors) != SslPolicyErrors.None || !problems.Any())
            {
                problems = problems.Append(errors.ToString());
            }

            return string.Join(' ', problems.Select(text => text.EndsWith('.') ? text : text + "."));
        }
    }
}
