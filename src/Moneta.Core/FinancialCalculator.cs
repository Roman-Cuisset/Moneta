using System.Globalization;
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
            value = Evaluate(expression ?? string.Empty, culture ?? CultureInfo.CurrentCulture);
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
    {
        ArgumentNullException.ThrowIfNull(culture);
        if (string.IsNullOrWhiteSpace(expression)) throw new ArgumentException(L.Get("Calculator.Empty"));
        if (expression.Length > MaximumLength) throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
        var parser = new Parser(expression, culture);
        var value = parser.ParseExpression();
        parser.SkipSpaces();
        if (!parser.AtEnd) throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
        return value;
    }

    private sealed class Parser(string text, CultureInfo culture)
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

        public decimal ParseExpression()
        {
            var value = ParseTerm();
            while (Peek() is '+' or '-')
            {
                var op = text[_position++];
                var right = ParseTerm();
                value = op == '+' ? Add(value, right) : Subtract(value, right);
            }
            return value;
        }

        private decimal ParseTerm()
        {
            var value = ParseFactor();
            while (Peek() is '*' or '/')
            {
                var op = text[_position++];
                var right = ParseFactor();
                if (op == '*') value = Multiply(value, right);
                else
                {
                    if (right == 0) throw new ArgumentException(L.Get("Calculator.DivisionByZero"));
                    value = Divide(value, right);
                }
            }
            return value;
        }

        private decimal ParseFactor()
        {
            var sign = 1m;
            while (Peek() is '+' or '-')
            {
                if (text[_position++] == '-') sign = -sign;
            }
            decimal value;
            var next = Peek();
            if (next == '(')
            {
                _position++;
                value = ParseExpression();
                Consume(')');
            }
            else if (next is not null && (char.IsAsciiDigit(next.Value) || IsSeparator(next.Value)))
                value = ParseNumber();
            else throw new ArgumentException(L.Get("Calculator.InvalidExpression"));
            while (Peek() == '%')
            {
                _position++;
                value = Divide(value, 100m);
            }
            return sign * value;
        }

        private bool IsSeparator(char character) =>
            character == culture.NumberFormat.NumberDecimalSeparator[0] || character is '.' or ',';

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
            return value;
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
