namespace Moneta.Core;

public sealed record Allocation(Guid TransactionId, Guid CategoryId, Guid? SubcategoryId, long AmountMinor)
{
    public static void Validate(IEnumerable<Allocation> lines, long total, IReadOnlyDictionary<Guid, LedgerCategory> categories)
    {
        decimal sum = 0;
        int count = 0;
        foreach (var line in lines)
        {
            if (++count > 100 || line.AmountMinor <= 0 ||
                !categories.TryGetValue(line.CategoryId, out var category) || category.ParentId != null ||
                line.SubcategoryId is Guid child && (!categories.TryGetValue(child, out var sub) || sub.ParentId != category.Id))
                throw new ArgumentException(L.Get("Advanced.SplitError"));
            sum += line.AmountMinor;
        }
        if (count < 2 || sum != total) throw new ArgumentException(L.Get("Advanced.SplitError"));
    }

    public static long Percentage(long total, decimal percent)
    {
        if (percent is <= 0 or > 100 || total <= 0) throw new ArgumentException(L.Get("Advanced.SplitError"));
        return checked((long)decimal.Round(total * percent / 100, 0, MidpointRounding.AwayFromZero));
    }
}
