namespace Moneta.Core.Presentation;

internal sealed record DraftMapChange<T>(Guid Id, T? Before, T? After) where T : class
{
    internal static DraftMapChange<T>[] Compare(IReadOnlyDictionary<Guid, T> before, IReadOnlyDictionary<Guid, T> after)
    {
        if (ReferenceEquals(before, after)) return [];
        var changes = new List<DraftMapChange<T>>();
        foreach (var (id, value) in before)
        {
            var next = after.GetValueOrDefault(id);
            if (!Equals(value, next)) changes.Add(new(id, value, next));
        }
        foreach (var (id, value) in after)
            if (!before.ContainsKey(id)) changes.Add(new(id, null, value));
        return changes.ToArray();
    }

    internal void Apply(Dictionary<Guid, T> values, bool undo)
    {
        var expected = undo ? After : Before;
        if (!Equals(expected, values.GetValueOrDefault(Id)))
            throw new InvalidOperationException(L.Get("UndoRedo.Incompatible"));
        var target = undo ? Before : After;
        if (target is null) values.Remove(Id);
        else values[Id] = target;
    }
}

// Keep only the changed range. In particular, catalogue append operations retain no shared prefix.
internal sealed record DraftListChange<T>(int Offset, int BeforeCount, T[] Before, T[] After)
{
    internal static DraftListChange<T>? Compare(IReadOnlyList<T> before, IReadOnlyList<T> after)
    {
        if (ReferenceEquals(before, after)) return null;
        var equal = EqualityComparer<T>.Default;
        var prefix = 0;
        var common = Math.Min(before.Count, after.Count);
        while (prefix < common && equal.Equals(before[prefix], after[prefix])) prefix++;
        if (prefix == before.Count && prefix == after.Count) return null;
        var suffix = 0;
        while (suffix < common - prefix && equal.Equals(before[before.Count - 1 - suffix], after[after.Count - 1 - suffix])) suffix++;
        return new(prefix, before.Count, before.Skip(prefix).Take(before.Count - prefix - suffix).ToArray(),
            after.Skip(prefix).Take(after.Count - prefix - suffix).ToArray());
    }

    internal IReadOnlyList<T> Apply(IReadOnlyList<T> values, bool undo)
    {
        var expected = undo ? After : Before;
        var target = undo ? Before : After;
        if (values.Count != BeforeCount + (undo ? After.Length - Before.Length : 0) ||
            !values.Skip(Offset).Take(expected.Length).SequenceEqual(expected))
            throw new InvalidOperationException(L.Get("UndoRedo.Incompatible"));
        return [.. values.Take(Offset), .. target, .. values.Skip(Offset + expected.Length)];
    }

    internal long Estimate(Func<T, long> bytes) => 64 + Before.Sum(bytes) + After.Sum(bytes);
}
