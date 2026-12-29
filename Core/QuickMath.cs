using System.Globalization;

namespace Sift;

public static class QuickMath
{
    public static string? Evaluate(string input)
    {
        if (input is not { Length: >= 2 and <= 160 }) return null;
        var text = input.AsSpan().Trim();
        if (text.IsEmpty || text[0] != '=') return null;
        var parser = new Parser(text[1..]);
        try
        {
            return parser.Sum(0, out var value) && parser.Done
                ? value.ToString("0.############################", CultureInfo.InvariantCulture)
                : null;
        }
        catch (OverflowException) { return null; }
    }

    ref struct Parser(ReadOnlySpan<char> input)
    {
        ReadOnlySpan<char> rest = input.TrimStart();
        public bool Done => rest.IsEmpty;
        bool Take(char token)
        {
            if (rest.IsEmpty || rest[0] != token) return false;
            rest = rest[1..].TrimStart();
            return true;
        }
        public bool Sum(int depth, out decimal value)
        {
            if (!Product(depth, out value)) return false;
            while (true)
            {
                bool subtract = Take('-') || Take('−');
                if (!subtract && !Take('+')) return true;
                if (!Product(depth, out var right)) return false;
                value = subtract ? value - right : value + right;
            }
        }
        bool Product(int depth, out decimal value)
        {
            if (!Factor(depth, out value)) return false;
            while (true)
            {
                bool divide = Take('/') || Take('÷');
                if (!divide && !Take('*') && !Take('×')) return true;
                if (!Factor(depth, out var right) || divide && right == 0) return false;
                value = divide ? value / right : value * right;
            }
        }
        bool Factor(int depth, out decimal value)
        {
            value = 0;
            bool negative = Take('-') || Take('−');
            if (!negative) Take('+');
            if (Take('('))
            {
                if (depth >= 12 || !Sum(depth + 1, out value) || !Take(')')) return false;
            }
            else
            {
                int n = 0;
                while (n < rest.Length && (char.IsAsciiDigit(rest[n]) || rest[n] == '.')) n++;
                // Bound the literal so parsing cannot silently round extra decimals.
                if (n is 0 or > 29 || rest[n - 1] == '.' ||
                    !decimal.TryParse(rest[..n], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out value))
                    return false;
                rest = rest[n..].TrimStart();
            }
            if (negative) value = -value;
            if (Take('%')) value /= 100;
            return true;
        }
    }
}
