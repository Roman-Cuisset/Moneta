using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;

namespace Moneta.App;

public enum PasswordStrengthLevel { TooShort, Weak, Fair, Good, Strong }

public static class PasswordPolicy
{
    public const int MinRunes = 15;
    public const int MaxRunes = 256;

    public static int CountRunes(ReadOnlySpan<char> password)
    {
        var count = 0;
        foreach (var _ in password.EnumerateRunes()) count++;
        return count;
    }

    public static bool IsAcceptable(ReadOnlySpan<char> password)
    {
        if (password.Length is < MinRunes or > 512 || password.Trim().IsEmpty) return false;
        var runes = CountRunes(password);
        return runes is >= MinRunes and <= MaxRunes;
    }

    public static PasswordStrengthLevel Evaluate(ReadOnlySpan<char> password)
    {
        var runes = CountRunes(password);
        if (runes < MinRunes || password.Trim().IsEmpty) return PasswordStrengthLevel.TooShort;
        var distinct = new HashSet<int>();
        bool lower = false, upper = false, digit = false, symbol = false;
        foreach (var rune in password.EnumerateRunes())
        {
            distinct.Add(rune.Value);
            if (Rune.IsLower(rune)) lower = true;
            else if (Rune.IsUpper(rune)) upper = true;
            else if (Rune.IsDigit(rune)) digit = true;
            else symbol = true;
        }
        var variety = (lower ? 1 : 0) + (upper ? 1 : 0) + (digit ? 1 : 0) + (symbol ? 1 : 0);
        if (distinct.Count <= 3) return PasswordStrengthLevel.Weak;
        if (runes >= 24 && distinct.Count >= 10) return PasswordStrengthLevel.Strong;
        if (runes >= 20 && (variety >= 2 || distinct.Count >= 8)) return PasswordStrengthLevel.Good;
        if (runes >= 15 && distinct.Count >= 6) return PasswordStrengthLevel.Fair;
        return PasswordStrengthLevel.Weak;
    }

    public static void ZeroChars(char[]? buffer)
    {
        if (buffer is not null && buffer.Length > 0)
            CryptographicOperations.ZeroMemory(MemoryMarshal.AsBytes(buffer.AsSpan()));
    }

    public static void ZeroBytes(byte[]? buffer)
    {
        if (buffer is not null)
            CryptographicOperations.ZeroMemory(buffer);
    }
}
