using System.Globalization;
using System.Numerics;
using System.Text;

namespace Moneta.Core;

/// <summary>
/// Safe decimal arithmetic for amount fields and the standalone calculator.
/// Supports + - * /, parentheses, unary signs and postfix percent (x% = x / 100).
/// No code evaluation, no floating point, no implicit rounding.
/// </summary>
public static class FinancialCalculator
{
    public const int MaximumLength = 256;

    public static bool LooksLikeExpression(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;
        var value = text.AsSpan().Trim();
        var index = 0;
        while (index < value.Length && value[index] is '+' or '-') index++;
        for (; index < value.Length; index++)
            if (value[index] is '+' or '-' or '*' or '/' or '(' or ')' or '%') return true;
        return false;
    }

    public static bool TryEvaluate(string? expression, CultureInfo? culture, out decimal value, out string? error)
    {
        try
        {
            value = Evaluate(expression ?? string.Empty, culture ?? L.FormatCulture);
            error = null;
            return true;
        }
        catch (ArgumentException exception)
        {
            value = 0;
            error = exception.Message;
            return false;
        }
    }

    public static decimal Evaluate(string? expression, CultureInfo culture)
        => EvaluateCore(expression, culture, null, false);

    internal static decimal EvaluateField(string expression, Func<string, decimal> resolve, bool validateOnly = false, bool allowLegacyDivisors = false)
        => EvaluateCore(expression, CultureInfo.InvariantCulture, resolve, validateOnly, allowLegacyDivisors);

    private static decimal EvaluateCore(string? expression, CultureInfo culture, Func<string, decimal>? resolve, bool validateOnly, bool allowLegacyDivisors = false)
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (string.IsNullOrWhiteSpace(expression)) throw new ArgumentException(L.Get("Calculator.Empty"));
        if (expression.Length > MaximumLength) throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
        var parser = new Parser(expression, culture, resolve, validateOnly, allowLegacyDivisors);
        var value = parser.ParseExpression().Value;
        parser.SkipSpaces();
        if (!parser.AtEnd) throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
        return value;
    }

    private sealed class Parser(string text, CultureInfo culture, Func<string, decimal>? resolve, bool validateOnly, bool allowLegacyDivisors)
    {
        private int _position;

        public bool AtEnd => _position >= text.Length;

        public void SkipSpaces()
        {
            while (_position < text.Length && char.IsWhiteSpace(text[_position])) _position++;
        }

        private char? Peek()
        {
            SkipSpaces();
            return _position < text.Length ? text[_position] : null;
        }

        private void Consume(char expected)
        {
            if (Peek() != expected) throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
            _position++;
        }

        public (decimal Value, bool IsConstant) ParseExpression()
        {
            var value = ParseTerm();
            while (Peek() is '+' or '-')
            {
                var op = text[_position++];
                var right = ParseTerm();
                value = Operation(value, right, op);
            }
            return value;
        }

        private (decimal Value, bool IsConstant) ParseTerm()
        {
            var value = ParseFactor();
            while (Peek() is '*' or '/')
            {
                var op = text[_position++];
                var right = ParseFactor();
                value = Operation(value, right, op);
            }
            return value;
        }

        private (decimal Value, bool IsConstant) ParseFactor()
        {
            var sign = 1m;
            while (Peek() is '+' or '-')
            {
                if (text[_position++] == '-') sign = -sign;
            }
            (decimal Value, bool IsConstant) value;
            var next = Peek();
            if (next == '(')
            {
                _position++;
                value = ParseExpression();
                Consume(')');
            }
            else if (next == '{' && resolve is not null)
            {
                var start = ++_position;
                var end = text.IndexOf('}', start);
                if (end < 0) throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
                _position = end + 1;
                value = (resolve(text[start..end]), false);
            }
            else if (next == 'a' && resolve is not null && text.AsSpan(_position).StartsWith("abs(", StringComparison.Ordinal))
            {
                _position += 4;
                var inner = ParseExpression();
                Consume(')');
                value = (Math.Abs(inner.Value), inner.IsConstant);
            }
            else if (next is not null && (char.IsAsciiDigit(next.Value) || IsSeparator(next.Value)))
                value = (ParseNumber(), true);
            else throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
            while (Peek() == '%')
            {
                _position++;
                value = Operation(value, (100m, true), '/');
            }
            return (sign * value.Value, value.IsConstant);
        }

        private bool IsSeparator(char character) =>
            character == culture.NumberFormat.NumberDecimalSeparator[0] || resolve is null && character is '.' or ',';

        private decimal ParseNumber()
        {
            var start = _position;
            var separatorCount = 0;
            var digits = 0;
            while (_position < text.Length)
            {
                var character = text[_position];
                if (char.IsAsciiDigit(character)) { digits++; _position++; }
                else if (IsSeparator(character)) { separatorCount++; _position++; }
                else break;
            }
            if (digits == 0 || separatorCount > 1) throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
            var raw = text[start.._position];
            var builder = new StringBuilder(raw.Length);
            foreach (var character in raw)
                builder.Append(IsSeparator(character) ? '.' : character);
            var normalized = builder.ToString();
            if (normalized.EndsWith('.') || normalized.StartsWith('.')) normalized = normalized.TrimEnd('.');
            if (normalized.Length == 0 || normalized[0] == '.') normalized = "0" + normalized;
            if (!decimal.TryParse(normalized, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value))
                throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
            if (resolve is not null)
                _ = ExtraFields.Canonicalize(ExtraFieldKind.Number, normalized, CultureInfo.InvariantCulture);
            return value;
        }

        private (decimal Value, bool IsConstant) Operation((decimal Value, bool IsConstant) left, (decimal Value, bool IsConstant) right, char op)
        {
            var bothConstant = left.IsConstant && right.IsConstant;
            if (validateOnly && !bothConstant)
            {
                if (op == '/' && right.IsConstant && !allowLegacyDivisors)
                {
                    if (right.Value == 0m) throw new ArgumentException(L.Get("Calculator.DivisionByZero"));
                    if (resolve is not null && !HasTerminatingBase10Reciprocal(right.Value))
                        throw new ArgumentException(L.Get("ExtraFields.Inexact"));
                }
                return (0m, false);
            }
            var result = op switch
            {
                '+' => Add(left.Value, right.Value),
                '-' => Subtract(left.Value, right.Value),
                '*' => Multiply(left.Value, right.Value),
                _ => Divide(left.Value, right.Value)
            };
            if (resolve is null) return (result, bothConstant);
            var (a, sa) = Coefficient(left.Value);
            var (b, sb) = Coefficient(right.Value);
            var (c, sc) = Coefficient(result);
            var exact = op switch
            {
                '+' => (a * sb + b * sa) * sc == c * sa * sb,
                '-' => (a * sb - b * sa) * sc == c * sa * sb,
                '*' => a * b * sc == c * sa * sb,
                _ => a * sb * sc == c * sa * b
            };
            return exact ? (result, bothConstant) : throw new ArgumentException(L.Get("ExtraFields.Inexact"));
        }

        private static bool HasTerminatingBase10Reciprocal(decimal divisor)
        {
            var (num, _) = Coefficient(divisor);
            var mag = BigInteger.Abs(num);
            if (mag.IsZero) return false;
            while (mag % 2 == 0) mag /= 2;
            while (mag % 5 == 0) mag /= 5;
            return mag == BigInteger.One;
        }

        private static (BigInteger Number, BigInteger Scale) Coefficient(decimal value)
        {
            Span<int> bits = stackalloc int[4];
            decimal.GetBits(value, bits);
            var number = ((BigInteger)(uint)bits[2] << 64) | ((BigInteger)(uint)bits[1] << 32) | (uint)bits[0];
            return (bits[3] < 0 ? -number : number, BigInteger.Pow(10, (bits[3] >> 16) & 0xff));
        }

        private static decimal Add(decimal left, decimal right)
        {
            try { return left + right; }
            catch (OverflowException) { throw new ArgumentException(L.Get("Calculator.Overflow")); }
        }

        private static decimal Subtract(decimal left, decimal right)
        {
            try { return left - right; }
            catch (OverflowException) { throw new ArgumentException(L.Get("Calculator.Overflow")); }
        }

        private static decimal Multiply(decimal left, decimal right)
        {
            try { return left * right; }
            catch (OverflowException) { throw new ArgumentException(L.Get("Calculator.Overflow")); }
        }

        private static decimal Divide(decimal left, decimal right)
        {
            if (right == 0) throw new ArgumentException(L.Get("Calculator.DivisionByZero"));
            try { return left / right; }
            catch (OverflowException) { throw new ArgumentException(L.Get("Calculator.Overflow")); }
        }
    }
}
