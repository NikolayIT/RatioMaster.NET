namespace RatioMaster.Core.Tracker
{
    using System.Globalization;
    using System.Net.Sockets;
    using System.Security.Authentication;

    using RatioMaster.Core.Clients;
    using RatioMaster.Core.Networking;
    using RatioMaster.Core.Resources;

    /// <summary>
    /// Sends a hand-built HTTP announce/scrape request over the tracker transport and parses the response,
    /// following redirects and retrying the connection. This is the byte-exact replacement for RM.MakeWebRequestEx.
    /// </summary>
    public sealed class TrackerHttpClient
    {
        private const int ReadBufferSize = 32 * 1024;

        /// <summary>The most that is read before the answer's body begins: servers send less than 1 KB of headers.</summary>
        private const int MaxHeaderLength = 64 * 1024;

        private readonly ITrackerTransport transport;
        private readonly TrackerHttpClientOptions options;

        public TrackerHttpClient(ITrackerTransport? transport = null, TrackerHttpClientOptions? options = null)
        {
            this.transport = transport ?? TrackerTransport.Instance;
            this.options = options ?? new TrackerHttpClientOptions();
        }

        /// <summary>The same client (transport, attempts, timeout) with certificate validation switched off.</summary>
        public TrackerHttpClient WithIgnoredCertificateErrors() => this.options.IgnoreCertificateErrors
            ? this
            : new TrackerHttpClient(this.transport, this.options with { IgnoreCertificateErrors = true });

        /// <summary>Sends a GET for <paramref name="url"/> using the client's headers, following redirects.</summary>
        public async Task<TrackerResponse> GetAsync(string url, ClientProfile profile, ProxySettings proxy, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrEmpty(url);
            ArgumentNullException.ThrowIfNull(profile);
            ArgumentNullException.ThrowIfNull(proxy);

            var uri = ParseUrl(url);
            var target = HttpRequestWriter.RequestTarget(url.Trim());
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            timeoutCts.CancelAfter(this.options.Timeout);
            try
            {
                for (var redirect = 0; ; redirect++)
                {
                    var response = await this.SendOnceAsync(uri, target, profile, proxy, timeoutCts.Token, cancellationToken).ConfigureAwait(false);

                    // A redirect that cannot be followed (unparsable Location, or not http) is returned as it is.
                    if (!response.IsRedirect
                        || redirect == this.options.MaxRedirects
                        || !Uri.TryCreate(uri, response.Location, out var next)
                        || !TrackerUrl.IsHttp(next))
                    {
                        return response;
                    }

                    target = RedirectTarget(response.Location!, next);
                    uri = next;
                }
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // Our own timeout, not the caller cancelling: report it like any other tracker failure.
                throw new TrackerException(string.Format(
                    CultureInfo.CurrentCulture,
                    Strings.TrackerNoResponse,
                    this.options.Timeout.TotalSeconds.ToString("0", CultureInfo.CurrentCulture)));
            }
        }

        /// <summary>
        /// Gets the request target after a redirect: the Location as the server wrote it when it is an absolute URL or
        /// an absolute path, so its escapes survive as they did in the first request; the resolved path otherwise.
        /// </summary>
        private static string RedirectTarget(string location, Uri next)
        {
            location = location.Trim();
            if (location.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || location.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                return HttpRequestWriter.RequestTarget(location);
            }

            if (location.StartsWith('/') && !location.StartsWith("//", StringComparison.Ordinal))
            {
                return HttpRequestWriter.RequestTarget(next.GetLeftPart(UriPartial.Authority) + location);
            }

            return next.PathAndQuery;
        }

        private static Uri ParseUrl(string url)
        {
            if (TrackerUrl.Validate(url) is { } problem)
            {
                throw new TrackerException(problem);
            }

            return new Uri(url.Trim(), UriKind.Absolute);
        }

        /// <summary>
        /// Reads one HTTP response. Stops as soon as the message is complete according to its Content-Length or
        /// chunked framing, because keep-alive servers never close the connection; responses without framing
        /// are read until the server closes (HTTP/1.0 style). Some servers reset the connection instead of closing it,
        /// so what came before an error is returned with it.
        /// </summary>
        private static async Task<(byte[] Data, IOException? Error)> ReadResponseAsync(Stream stream, CancellationToken cancellationToken)
        {
            using var output = new MemoryStream();
            var buffer = new byte[ReadBufferSize];
            try
            {
                while (output.Length < TrackerResponse.MaxLength
                    && await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false) is > 0 and var read)
                {
                    output.Write(buffer, 0, read);
                    var received = output.GetBuffer().AsSpan(0, (int)output.Length);
                    if (HttpMessageFraming.IsComplete(received)
                        || (received.Length > MaxHeaderLength
                            && HttpMessageFraming.FindBodyStart(received[HttpMessageFraming.FinalResponseStart(received)..]) < 0))
                    {
                        break;
                    }
                }
            }
            catch (IOException ex)
            {
                return (output.ToArray(), ex);
            }

            return (output.ToArray(), null);
        }

        private async Task<TrackerResponse> SendOnceAsync(Uri uri, string target, ClientProfile profile, ProxySettings proxy, CancellationToken timeout, CancellationToken caller)
        {
            var useTls = string.Equals(uri.Scheme, "https", StringComparison.OrdinalIgnoreCase);
            var stream = await this.ConnectWithRetryAsync(uri, useTls, proxy, timeout, caller).ConfigureAwait(false);
            await using (stream.ConfigureAwait(false))
            {
                var request = HttpRequestWriter.BuildRequest(target, HttpRequestWriter.HostHeader(uri, profile.HostPort), profile);
                await stream.WriteAsync(request, timeout).ConfigureAwait(false);
                await stream.FlushAsync(timeout).ConfigureAwait(false);

                var (data, error) = await ReadResponseAsync(stream, timeout).ConfigureAwait(false);
                if (data.Length == 0)
                {
                    throw new TrackerException(error?.Message ?? Strings.TrackerEmptyResponse);
                }

                // An error page is an answer as well, and so is a sign-in page: they say more than the reset after them.
                var response = TrackerResponse.Parse(data);
                return error is null || response.Dictionary is not null || response.IsRedirect || response.StatusCode >= 400 || response.IsPage
                    ? response
                    : throw new TrackerException(error.Message, error);
            }
        }

        private async Task<Stream> ConnectWithRetryAsync(Uri uri, bool useTls, ProxySettings proxy, CancellationToken timeout, CancellationToken caller)
        {
            TrackerException? failure = null;
            for (var attempt = 1; ; attempt++)
            {
                try
                {
                    return await this.transport.ConnectAsync(
                        uri.IdnHost, uri.Port, useTls, this.options.IgnoreCertificateErrors, proxy, timeout).ConfigureAwait(false);
                }
                catch (OperationCanceledException) when (failure is not null && !caller.IsCancellationRequested)
                {
                    // The time is up. Why the attempts before this one failed says more than that.
                    throw failure;
                }
                catch (AuthenticationException ex)
                {
                    // The connection worked but the certificate was refused; another attempt cannot change that.
                    throw new TrackerException(
                        string.Format(CultureInfo.CurrentCulture, Strings.TrackerCertificateNotTrusted, uri.Host, ex.Message),
                        ex);
                }
                catch (Exception ex) when (ex is SocketException or IOException)
                {
                    // With a proxy, the socket is the proxy's.
                    var (host, port) = ex is SocketException && !proxy.IsDirect ? (proxy.Host, proxy.Port) : (uri.Host, uri.Port);
                    failure = new TrackerException(
                        string.Format(CultureInfo.CurrentCulture, Strings.TrackerConnectFailed, host, port, attempt, ex.Message),
                        ex);
                    if (attempt == this.options.ConnectAttempts)
                    {
                        throw failure;
                    }
                }
            }
        }
    }
}
