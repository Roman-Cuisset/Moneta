using System.Net;
using System.Text;
using Moneta.Core;

namespace Moneta.Infrastructure.ExchangeRates;

public sealed class OfficialRateClient : IOfficialRateSource, IDisposable
{
    private readonly HttpClient client;
    private readonly TimeSpan timeout;

    public RateProvider Provider { get; }

    public OfficialRateClient(RateProvider provider, HttpMessageHandler? handler = null, TimeSpan? timeout = null)
    {
        if (!Enum.IsDefined(provider)) throw new ArgumentOutOfRangeException(nameof(provider));
        this.timeout = timeout ?? TimeSpan.FromSeconds(15);
        if (this.timeout <= TimeSpan.Zero || this.timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        Provider = provider;
        var info = RateProviders.Get(provider);
        client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = true,
            Credentials = null,
            // Some official CSV endpoints time out on Windows transport when compression is advertised.
            AutomaticDecompression = info.DisableCompression ? DecompressionMethods.None
                : DecompressionMethods.GZip | DecompressionMethods.Deflate
        }, disposeHandler: true)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Moneta/0.6");
    }

    private sealed class Pending(CancellationTokenSource lifetime, Task<RateDownload> response)
    {
        public CancellationTokenSource Lifetime { get; } = lifetime;
        public Task<RateDownload> Response { get; } = response;
        public int Readers;
    }

    private readonly Dictionary<DateOnly, Pending> _requests = [];

    public async Task<RateDownload> FetchAsync(DateOnly date, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        Pending request;
        lock (_requests)
        {
            if (!_requests.TryGetValue(date, out request!))
            {
                var lifetime = new CancellationTokenSource();
                request = new Pending(lifetime, DownloadAsync(date, lifetime.Token));
                _requests.Add(date, request);
            }
            request.Readers++;
        }
        try { return await request.Response.WaitAsync(cancellationToken).ConfigureAwait(false); }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException(cancellationToken);
        }
        finally
        {
            bool last;
            lock (_requests)
            {
                last = --request.Readers == 0;
                if (last) _requests.Remove(date);
            }
            if (last)
            {
                if (!request.Response.IsCompleted) request.Lifetime.Cancel();
                request.Lifetime.Dispose();
            }
        }
    }

    private async Task<RateDownload> DownloadAsync(DateOnly date, CancellationToken cancellationToken)
    {
        if (date == default) throw new ArgumentOutOfRangeException(nameof(date));
        cancellationToken.ThrowIfCancellationRequested();
        var info = RateProviders.Get(Provider);
        var endpoint = info.Endpoint(date);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            using var request = info.PostBody is { } buildBody
                ? new HttpRequestMessage(HttpMethod.Post, endpoint)
                {
                    Content = new StringContent(buildBody(date), Encoding.UTF8, "text/xml")
                }
                : new HttpRequestMessage(HttpMethod.Get, endpoint);
            if (info.SoapAction is { } soapAction)
                request.Headers.Add("SOAPAction", soapAction);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            // Redirects are HTTP failures; never contact a supplied Location or another provider.
            if (response.StatusCode == HttpStatusCode.NotFound && info.NotFoundMeansUnavailable)
                throw new RateException(RateFailure.Unavailable, RateRules.ProviderName(Provider));
            if (response.StatusCode == HttpStatusCode.NoContent && info.NoContentMeansUnavailable)
                throw new RateException(RateFailure.Unavailable, RateRules.ProviderName(Provider));
            if (response.StatusCode == HttpStatusCode.BadRequest && info.BadRequestNotFoundMeansUnavailable)
            {
                var errorBody = await ReadBoundedAsync(response, deadline.Token).ConfigureAwait(false);
                if (Encoding.UTF8.GetString(errorBody).Contains("EXTRACT-NOTFOUND", StringComparison.Ordinal))
                    throw new RateException(RateFailure.Unavailable, RateRules.ProviderName(Provider));
                throw new RateException(RateFailure.Http, L.Format("OfficialRateClient.TheOfficialServiceRepliedHttp0", (int)response.StatusCode));
            }
            if (!response.IsSuccessStatusCode)
                throw new RateException(RateFailure.Http, L.Format("OfficialRateClient.TheOfficialServiceRepliedHttp0", (int)response.StatusCode));
            var bytes = await ReadBoundedAsync(response, deadline.Token).ConfigureAwait(false);
            deadline.Token.ThrowIfCancellationRequested();
            var download = OfficialRateParsers.Parse(Provider, date, DateTimeOffset.UtcNow, endpoint, bytes);
            deadline.Token.ThrowIfCancellationRequested();
            return download;
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            cancellationToken.ThrowIfCancellationRequested();
            throw;
        }
        catch (OperationCanceledException ex) when (deadline.IsCancellationRequested)
        {
            throw new RateException(RateFailure.Timeout, L.GetCanonical("OfficialRateClient.TheResponseTimeOfTheOfficialServiceIs"), ex);
        }
        catch (HttpRequestException ex)
        {
            throw new RateException(RateFailure.Network, L.GetCanonical("OfficialRateClient.TheOfficialServiceIsInaccessible"), ex);
        }
        catch (IOException ex)
        {
            throw new RateException(RateFailure.Network, L.GetCanonical("OfficialRateClient.TheResponseOfTheOfficialServiceWasInterrupted"), ex);
        }
    }

    private static async Task<byte[]> ReadBoundedAsync(HttpResponseMessage response, CancellationToken token)
    {
        if (response.Content.Headers.ContentLength > OfficialRateParsers.MaximumPayloadBytes)
            throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("OfficialRateClient.TheRateResponseExceedsTheAuthorizedSize"));
        await using var body = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var block = new byte[8192];
        while (true)
        {
            var read = await body.ReadAsync(block, token).ConfigureAwait(false);
            if (read == 0) break;
            if (buffer.Length + read > OfficialRateParsers.MaximumPayloadBytes)
                throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("OfficialRateClient.TheRateResponseExceedsTheAuthorizedSize"));
            buffer.Write(block, 0, read);
        }
        return buffer.ToArray();
    }

    public void Dispose() => client.Dispose();
}
