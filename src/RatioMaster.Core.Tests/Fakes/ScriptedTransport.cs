namespace RatioMaster.Core.Tests.Fakes
{
    using System.Text;

    using RatioMaster.Core.Networking;

    /// <summary>
    /// A transport without a network: every connection gives the next answer, piece by piece, and ends, or fails, after
    /// it. Records where the client connected and what it sent.
    /// </summary>
    internal sealed class ScriptedTransport(params byte[][] answers) : ITrackerTransport
    {
        private readonly Queue<byte[]> answers = new(answers);

        public List<(string Host, int Port, bool Tls)> Connections { get; } = [];

        public List<string> Requests { get; } = [];

        /// <summary>Gets or sets what every connection attempt fails with.</summary>
        public Exception? ConnectError { get; set; }

        /// <summary>Gets or sets how many attempts fail, when not all of them do; nobody answers those after them.</summary>
        public int? ConnectAttemptsThatFail { get; set; }

        /// <summary>Gets or sets what reading fails with after the answer, in place of the end of the stream.</summary>
        public Exception? ErrorAfterAnswer { get; set; }

        /// <summary>Gets or sets how long an answer takes to come.</summary>
        public TimeSpan Delay { get; set; }

        public async Task<Stream> ConnectAsync(string host, int port, bool useTls, bool ignoreCertificateErrors, ProxySettings proxy, CancellationToken cancellationToken)
        {
            this.Connections.Add((host, port, useTls));
            if (this.Connections.Count > this.ConnectAttemptsThatFail)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }

            return this.ConnectError is null
                ? new ScriptedStream(this, this.answers.Count > 0 ? this.answers.Dequeue() : [])
                : throw this.ConnectError;
        }

        private sealed class ScriptedStream(ScriptedTransport owner, byte[] answer) : MemoryStream(answer)
        {
            public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
            {
                await Task.Delay(owner.Delay, cancellationToken);
                var read = this.Read(buffer.Span);
                return read == 0 && owner.ErrorAfterAnswer is { } error ? throw error : read;
            }

            public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
            {
                owner.Requests.Add(Encoding.Latin1.GetString(buffer.Span));
                return ValueTask.CompletedTask;
            }
        }
    }
}
