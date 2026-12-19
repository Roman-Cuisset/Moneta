using System.Net;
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
        this.timeout = timeout ?? TimeSpan.FromSeconds(10);
        if (this.timeout <= TimeSpan.Zero || this.timeout.TotalMilliseconds > uint.MaxValue - 1)
            throw new ArgumentOutOfRangeException(nameof(timeout));
        Provider = provider;
        client = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            UseProxy = true,
            Credentials = null,
            // The ECB CSV endpoint timed out on this Windows transport when compression was advertised.
            AutomaticDecompression = provider == RateProvider.Ecb ? DecompressionMethods.None
                : DecompressionMethods.GZip | DecompressionMethods.Deflate
        }, disposeHandler: true)
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("Moneta/0.5");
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
        var endpoint = RateProviders.Get(Provider).Endpoint(date);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(timeout);
        try
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, endpoint);
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, deadline.Token).ConfigureAwait(false);
            // Redirects are HTTP failures; never contact a supplied Location or another provider.
            if (response.StatusCode == HttpStatusCode.NotFound && Provider is RateProvider.Nbp or RateProvider.Ecb)
                throw new RateException(RateFailure.Unavailable, RateRules.ProviderName(Provider));
            if (!response.IsSuccessStatusCode)
                throw new RateException(RateFailure.Http, L.Format("OfficialRateClient.TheOfficialServiceRepliedHttp0", (int)response.StatusCode));
            if (response.Content.Headers.ContentLength > OfficialRateParsers.MaximumPayloadBytes)
                throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("OfficialRateClient.TheRateResponseExceedsTheAuthorizedSize"));
            await using var body = await response.Content.ReadAsStreamAsync(deadline.Token).ConfigureAwait(false);
            using var buffer = new MemoryStream();
            var block = new byte[8192];
            while (true)
            {
                var read = await body.ReadAsync(block, deadline.Token).ConfigureAwait(false);
                if (read == 0) break;
                if (buffer.Length + read > OfficialRateParsers.MaximumPayloadBytes)
                    throw new RateException(RateFailure.InvalidResponse, L.GetCanonical("OfficialRateClient.TheRateResponseExceedsTheAuthorizedSize"));
                buffer.Write(block, 0, read);
            }
            deadline.Token.ThrowIfCancellationRequested();
            var download = OfficialRateParsers.Parse(Provider, date, DateTimeOffset.UtcNow, endpoint,
                buffer.GetBuffer().AsMemory(0, checked((int)buffer.Length)));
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

    public void Dispose() => client.Dispose();
}
