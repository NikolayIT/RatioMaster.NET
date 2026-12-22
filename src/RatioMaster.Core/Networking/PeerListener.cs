namespace RatioMaster.Core.Networking
{
    using System.Net;
    using System.Net.Sockets;
    using System.Text;

    /// <summary>
    /// Answers incoming BitTorrent handshakes on one port for every torrent announced with it, the way a real client
    /// listens on one port for all of its torrents, so each of them looks connectable. The reply carries the torrent the
    /// peer asked for and that torrent's own peer id. Torrents join and leave through <see cref="PeerListenerPool"/>.
    /// Managed replacement for the old RM TcpListener responder. Only meaningful without a proxy.
    /// </summary>
    public sealed class PeerListener : IAsyncDisposable
    {
        private const string ProtocolIdentifier = "BitTorrent protocol";
        private const int ReservedLength = 8;
        private const int InfoHashLength = 20;
        private const int InfoHashOffset = 1 + 19 + ReservedLength;

        /// <summary>
        /// What a handshake is answered after: its first 48 bytes, up to and with the info hash. The peer id comes after
        /// the answer, and never from a tracker that only checks whether the port is open.
        /// </summary>
        private const int HandshakeLengthToAnswer = InfoHashOffset + InfoHashLength;

        private static readonly byte[] Protocol = Encoding.ASCII.GetBytes(ProtocolIdentifier);

        /// <summary>The pause after a connection that failed as it was accepted, so that a lasting failure is not a busy loop.</summary>
        private static readonly TimeSpan AcceptRetryDelay = TimeSpan.FromMilliseconds(100);

        private readonly Lock gate = new();
        private readonly List<PeerListenerRegistration> torrents = [];

        private TcpListener? listener;
        private CancellationTokenSource? cts;
        private Task? acceptLoop;
        private int peers;

        public PeerListener(int port)
        {
            this.Port = port;
        }

        public int Port { get; }

        public bool IsListening => this.listener is not null;

        /// <summary>Gets how long a peer may take to say which torrent it wants, and to hang up after the answer.</summary>
        internal TimeSpan PeerTimeout { get; init; } = TimeSpan.FromSeconds(5);

        /// <summary>
        /// Gets how many peers are listened to at one time, about as many as a real client connects to. A flood of connections
        /// would use up the ones the trackers are reached with.
        /// </summary>
        internal int MaxPeers { get; init; } = 500;

        /// <summary>Gets a value indicating whether no torrent is left on this port.</summary>
        internal bool IsEmpty
        {
            get
            {
                lock (this.gate)
                {
                    return this.torrents.Count == 0;
                }
            }
        }

        /// <summary>Starts listening. Returns null, or the reason it could not, which is usually that the port is in use.</summary>
        public string? Start()
        {
            if (this.listener is not null)
            {
                return null;
            }

            var listener = Open(this.Port, out var error);
            if (listener is null)
            {
                return error;
            }

            this.listener = listener;
            this.cts = new CancellationTokenSource();
            this.acceptLoop = Task.Run(() => this.AcceptLoopAsync(listener, this.cts.Token));
            return null;
        }

        public async ValueTask DisposeAsync()
        {
            this.StopAccepting();
            if (this.acceptLoop is not null)
            {
                await this.acceptLoop.ConfigureAwait(false);
            }

            this.cts?.Dispose();
            this.listener = null;
            this.cts = null;
            this.acceptLoop = null;
        }

        internal void Add(PeerListenerRegistration torrent)
        {
            lock (this.gate)
            {
                this.torrents.Add(torrent);
            }
        }

        internal void Remove(PeerListenerRegistration torrent)
        {
            lock (this.gate)
            {
                this.torrents.Remove(torrent);
            }
        }

        /// <summary>Closes the port at once, so another listener can open it, without waiting for the accept loop.</summary>
        internal void StopAccepting()
        {
            this.cts?.Cancel();
            this.listener?.Stop();
        }

        /// <summary>
        /// Opens the port for IPv4 and IPv6 alike, or for IPv4 only on a system without IPv6: a tracker reached over IPv6
        /// checks the IPv6 address. Returns null, with the reason, when the port cannot be opened.
        /// </summary>
        private static TcpListener? Open(int port, out string error)
        {
            error = string.Empty;
            foreach (var address in Socket.OSSupportsIPv6 ? [IPAddress.IPv6Any, IPAddress.Any] : new[] { IPAddress.Any })
            {
                var listener = new TcpListener(address, port);
                try
                {
                    if (address.AddressFamily == AddressFamily.InterNetworkV6)
                    {
                        listener.Server.DualMode = true;
                    }

                    // Windows and macOS let a dual-stack listener onto a port that another program has for IPv4, and that
                    // program goes on getting the connections. Windows can be told not to; macOS refuses only a listener
                    // for IPv4 alone, so that is tried first.
                    if (OperatingSystem.IsWindows())
                    {
                        listener.ExclusiveAddressUse = true;
                    }
                    else if (OperatingSystem.IsMacOS() && address.AddressFamily == AddressFamily.InterNetworkV6)
                    {
                        using var probe = new TcpListener(IPAddress.Any, port);
                        probe.Start();
                    }

                    listener.Start();
                    return listener;
                }
                catch (SocketException ex)
                {
                    listener.Dispose();
                    error = ex.Message;
                    if (ex.SocketErrorCode is SocketError.AddressAlreadyInUse or SocketError.AccessDenied)
                    {
                        break;
                    }
                }
            }

            return null;
        }

        private static async Task<bool> ReadAsync(Stream stream, byte[] handshake, CancellationToken cancellationToken)
        {
            var total = 0;
            while (total < handshake.Length)
            {
                var read = await stream.ReadAsync(handshake.AsMemory(total), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    return false;
                }

                total += read;
            }

            return true;
        }

        /// <summary>
        /// Hangs up only after the peer has, or has had time to: closing a socket with unread bytes in it, such as the peer
        /// id that follows, resets the connection, and a reset can overtake the answer.
        /// </summary>
        private static async Task HangUpAsync(Socket socket, Stream stream, CancellationToken cancellationToken)
        {
            socket.Shutdown(SocketShutdown.Send);
            var rest = new byte[4 * 1024];
            while (await stream.ReadAsync(rest, cancellationToken).ConfigureAwait(false) > 0)
            {
                // Whatever the peer still sends is not for us.
            }
        }

        private static byte[] BuildHandshakeResponse(PeerListenerRegistration torrent)
        {
            var response = new byte[HandshakeLengthToAnswer + torrent.PeerId.Length];
            response[0] = (byte)Protocol.Length;
            Protocol.CopyTo(response, 1); // the reserved bytes after it stay zero
            torrent.InfoHash.CopyTo(response, InfoHashOffset);
            torrent.PeerId.CopyTo(response, HandshakeLengthToAnswer);
            return response;
        }

        private async Task AcceptLoopAsync(TcpListener listener, CancellationToken cancellationToken)
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    var socket = await listener.AcceptSocketAsync(cancellationToken).ConfigureAwait(false);
                    _ = this.HandleClientAsync(socket, cancellationToken);
                }
                catch (Exception) when (cancellationToken.IsCancellationRequested)
                {
                    // The port was closed underneath the pending accept.
                    break;
                }
                catch (SocketException)
                {
                    // One peer went away before it was accepted, or the system is out of sockets for the moment. The port
                    // is still open, and ending here would leave it open with nobody answering.
                    await Task.Delay(AcceptRetryDelay, CancellationToken.None).ConfigureAwait(false);
                }
            }
        }

        private async Task HandleClientAsync(Socket socket, CancellationToken cancellationToken)
        {
            try
            {
                using (socket)
                await using (var stream = new NetworkStream(socket, ownsSocket: false))
                {
                    if (Interlocked.Increment(ref this.peers) > this.MaxPeers)
                    {
                        return;
                    }

                    using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
                    timeout.CancelAfter(this.PeerTimeout);
                    var handshake = new byte[HandshakeLengthToAnswer];
                    if (await ReadAsync(stream, handshake, timeout.Token).ConfigureAwait(false)
                        && this.FindTorrent(handshake) is { } torrent)
                    {
                        await stream.WriteAsync(BuildHandshakeResponse(torrent), timeout.Token).ConfigureAwait(false);
                        timeout.CancelAfter(this.PeerTimeout);
                        await HangUpAsync(socket, stream, timeout.Token).ConfigureAwait(false);
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
            {
                // A misbehaving or disconnecting peer must never take down the listener.
            }
            finally
            {
                Interlocked.Decrement(ref this.peers);
            }
        }

        /// <summary>Gets the torrent a handshake asks for; when one torrent is on the port twice, the later one answers.</summary>
        private PeerListenerRegistration? FindTorrent(ReadOnlySpan<byte> handshake)
        {
            if (handshake[0] != Protocol.Length || !handshake[1..].StartsWith(Protocol))
            {
                return null;
            }

            var infoHash = handshake.Slice(InfoHashOffset, InfoHashLength);
            lock (this.gate)
            {
                for (var i = this.torrents.Count - 1; i >= 0; i--)
                {
                    if (infoHash.SequenceEqual(this.torrents[i].InfoHash))
                    {
                        return this.torrents[i];
                    }
                }
            }

            return null;
        }
    }
}
