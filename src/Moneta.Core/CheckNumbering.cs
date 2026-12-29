using System.Globalization;

namespace Moneta.Core;

/// <summary>Optional automatic cheque numbering: proposes the next free number, never renumbers history.</summary>
public static class CheckNumbering
{
    public const int MaximumNumber = 99_999_999;
    public const string Prefix = "n° ";

    public static string Format(int number)
    {
        if (number is < 1 or > MaximumNumber) throw new ArgumentOutOfRangeException(nameof(number));
        return Prefix + number.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Reads a number written as "n° 123", "N°123" or "no 123" at the start of the text.</summary>
    public static bool TryParse(string? text, out int number)
    {
        number = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var value = text.TrimStart();
        if (value.Length < 2) return false;
        if (value[0] is not ('n' or 'N')) return false;
        var index = 1;
        if (index < value.Length && value[index] is '°' or 'o' or 'O') index++;
        else return false;
        while (index < value.Length && char.IsWhiteSpace(value[index])) index++;
        var start = index;
        while (index < value.Length && char.IsAsciiDigit(value[index])) index++;
        if (index == start) return false;
        if (!int.TryParse(value.AsSpan(start, index - start), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ||
            parsed is < 1 or > MaximumNumber) return false;
        number = parsed;
        return true;
    }

    /// <summary>Reads a cheque number from notes/details first, falling back to the operation label.</summary>
    public static bool TryParse(string? details, string? label, out int number) =>
        TryParse(details, out number) || TryParse(label, out number);

    /// <summary>Extracts every cheque number found at the beginning of the supplied label/notes texts.</summary>
    public static IReadOnlyList<int> Numbers(IEnumerable<string?> texts)
    {
        var result = new List<int>();
        foreach (var text in texts)
            if (TryParse(text, out var number)) result.Add(number);
        return result;
    }

    /// <summary>First free number starting at <paramref name="start"/>; at least one above every existing number.</summary>
    public static int Next(int start, IEnumerable<string?> texts)
    {
        if (start is < 1 or > MaximumNumber) throw new ArgumentOutOfRangeException(nameof(start));
        var used = Numbers(texts).ToHashSet();
        var next = used.Count == 0 ? start : Math.Max(start, checked(used.Max() + 1));
        while (used.Contains(next))
        {
            if (next >= MaximumNumber) throw new InvalidOperationException(L.Get("CheckNumbering.Exhausted"));
            next++;
        }
        if (next > MaximumNumber) throw new InvalidOperationException(L.Get("CheckNumbering.Exhausted"));
        return next;
    }
}

public interface ICheckNumberSource
{
    /// <summary>Active saved transactions of the account with their label and details.</summary>
    IReadOnlyList<(Guid Id, string Label, string Notes)> CheckTexts(Guid accountId);
}
