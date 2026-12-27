namespace Moneta.Core;

// Public market identifiers are the only instrument data an adapter receives.
public sealed record InvestmentQuoteRequest(string Instrument, string? Exchange, string CurrencyCode, DateOnly Date);
public sealed record InvestmentProviderQuote(InvestmentQuoteRequest Request, decimal Price, DateTimeOffset? ObservedAt);

public interface IInvestmentQuoteProvider
{
    string Source { get; }
    Task<InvestmentProviderQuote?> FetchAsync(InvestmentQuoteRequest request, CancellationToken token);
}

public sealed class InvestmentQuoteProviderService(TimeSpan? timeout = null, TimeProvider? clock = null)
{
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<InvestmentQuote?> FetchAsync(IInvestmentQuoteProvider provider, InvestmentQuoteRequest request,
        Guid assetId, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(provider);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(timeout ?? TimeSpan.FromSeconds(10));
        var result = await provider.FetchAsync(request, deadline.Token).WaitAsync(deadline.Token).ConfigureAwait(false);
        if (result is null) return null;
        var now = _clock.GetUtcNow();
        if (result.Request != request || result.Price <= 0 || decimal.Round(result.Price, 12) != result.Price ||
            (result.ObservedAt is { } timestamp && (DateOnly.FromDateTime(timestamp.Date) != request.Date || timestamp > now)) ||
            string.IsNullOrWhiteSpace(provider.Source) || provider.Source.Length > 120)
            throw InvestmentRules.Invalid("Investments.QuoteInvalid");
        // Valid results can be staged in the same local, document-scoped quote history as manual observations.
        return new(Guid.NewGuid(), assetId, request.Date, result.Price, provider.Source, result.ObservedAt, now);
    }
}
