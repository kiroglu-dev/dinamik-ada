using System.Globalization;
using System.Text;

namespace DinamikAda.Core;

/// <summary>Arama eşleşmesi. Büyük küçük harf ve Türkçe karakter farkı gözetmez: "gorev" yazınca "Görev" bulunur.</summary>
public static class TextMatch
{
    public static string Fold(string text)
    {
        var result = new StringBuilder(text.Length);
        foreach (var c in text.Normalize(NormalizationForm.FormD))
        {
            if (CharUnicodeInfo.GetUnicodeCategory(c) == UnicodeCategory.NonSpacingMark) continue;
            result.Append(c == 'ı' ? 'i' : char.ToLowerInvariant(c));
        }

        return result.ToString();
    }

    /// <summary>0: eşleşmiyor, 100: birebir aynı.</summary>
    public static double Score(string query, string name)
    {
        var (q, n) = (Fold(query).Trim(), Fold(name));
        if (q.Length == 0 || n.Length == 0) return 0;
        var score = Base(q, n);
        return score == 0 || score == 100 ? score : score - Math.Min(n.Length, 50) * 0.1;
    }

    private static double Base(string q, string n)
    {
        if (n == q) return 100;
        if (n.StartsWith(q, StringComparison.Ordinal)) return 90;
        var words = n.Split([' ', '-', '_', '.', '(', ')'], StringSplitOptions.RemoveEmptyEntries);
        if (words.Any(w => w.StartsWith(q, StringComparison.Ordinal))) return 80;
        if (q.Length > 1 && string.Concat(words.Select(w => w[0])).StartsWith(q, StringComparison.Ordinal)) return 70;
        if (q.Contains(' ') && q.Split(' ', StringSplitOptions.RemoveEmptyEntries).All(p => words.Any(w => w.StartsWith(p, StringComparison.Ordinal)))) return 65;
        if (q.Length > 1 && n.Contains(q, StringComparison.Ordinal)) return 60;
        if (q.Length < 3 || n[0] != q[0]) return 0;
        var at = 0;
        foreach (var c in n)
            if (at < q.Length && c == q[at]) at++;
        return at == q.Length ? 30 : 0;
    }
}

/// <summary>Arama kutusundaki hesap makinesi: + - * / ^ %, ayraçlar, kök, pi. Virgül de nokta da ondalık ayırıcı olabilir.</summary>
public static class Calculator
{
    /// <summary>İşlem değilse veya sonuç tanımsızsa null.</summary>
    public static double? Evaluate(string text)
    {
        var s = text.Replace('×', '*').Replace('÷', '/').Replace('−', '-').Replace(" ", "").TrimEnd('=').ToLowerInvariant();
        // Yalnızca sayı veya kelime yazılınca hesap sonucu çıkmasın.
        if (s.Length is 0 or > 200 || !s.Any(char.IsAsciiDigit) && !s.Contains("pi")) return null;
        if (s.IndexOfAny(['+', '*', '/', '^', '%', '(']) < 0 && s.LastIndexOf('-') <= 0) return null;
        var parser = new Parser(s);
        return parser.Sum() is { } value && parser.AtEnd && double.IsFinite(value) ? value : null;
    }

    public static string Format(double value, CultureInfo culture) => Math.Abs(value) is >= 1e15 or (> 0 and < 1e-9) ? value.ToString("G10", culture) : Math.Round(value, 10).ToString("#,##0.##########", culture);

    private sealed class Parser(string s)
    {
        private int _at, _depth;

        public bool AtEnd => _at == s.Length;

        public double? Sum()
        {
            if (++_depth > 60) return null;
            var left = Product();
            while (left is not null && Peek is '+' or '-')
            {
                var minus = s[_at++] == '-';
                left = Product() is { } right ? left + (minus ? -right : right) : null;
            }

            _depth--;
            return left;
        }

        private char Peek => _at < s.Length ? s[_at] : '\0';

        private double? Product()
        {
            var left = Unary();
            while (left is not null && Peek is '*' or '/')
            {
                var divide = s[_at++] == '/';
                left = Unary() is { } right ? divide ? left / right : left * right : null;
            }

            return left;
        }

        private double? Unary()
        {
            var negative = false;
            while (Peek is '-' or '+') negative ^= s[_at++] == '-';
            var value = Power();
            return negative ? -value : value;
        }

        private double? Power()
        {
            var left = Postfix();
            if (left is null || Peek != '^') return left;
            _at++;
            if (++_depth > 60) return null;
            var right = Unary();
            _depth--;
            return right is { } power ? Math.Pow(left.Value, power) : null;
        }

        private double? Postfix()
        {
            // Türkçede yüzde işareti öndedir: %20.
            var percent = Peek == '%';
            if (percent) _at++;
            var value = Atom();
            if (!percent && Peek == '%')
            {
                _at++;
                percent = true;
            }

            return percent ? value / 100 : value;
        }

        private double? Atom()
        {
            foreach (var root in new[] { "karekök", "karekok", "sqrt", "√" })
                if (Skip(root)) return Atom() is { } inner ? Math.Sqrt(inner) : null;
            if (Skip("pi") || Skip("π")) return Math.PI;
            if (Peek == '(')
            {
                _at++;
                var inner = Sum();
                if (Peek != ')') return null;
                _at++;
                return inner;
            }

            var start = _at;
            while (char.IsAsciiDigit(Peek) || Peek is '.' or ',') _at++;
            return Number(s[start.._at]);
        }

        private bool Skip(string word)
        {
            if (string.CompareOrdinal(s, _at, word, 0, word.Length) != 0) return false;
            _at += word.Length;
            return true;
        }

        /// <summary>İkisi birden varsa sondaki ondalık, öndeki binlik ayırıcıdır: 1.250,5 ve 1,250.5.</summary>
        private static double? Number(string text)
        {
            var point = text.LastIndexOfAny(['.', ',']);
            if (point >= 0)
            {
                var mark = text[point];
                var whole = text[..point];
                // Aynı işaret birden çok geçiyorsa hepsi binliktir: 1.000.000
                if (whole.Contains(mark)) (whole, point) = (text, text.Length - 1);
                text = whole.Replace(".", "").Replace(",", "") + (point < text.Length - 1 ? "." + text[(point + 1)..] : "");
            }

            return double.TryParse(text, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value) ? value : null;
        }
    }
}
