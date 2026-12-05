// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Chippi.Core.Calculation;

/// <summary>A sum or a conversion: the answer as the row's name, what was asked as its detail, and what Copy copies.</summary>
public sealed record Answer(string Name, string Detail, string Copy);

/// <summary>How the trig functions read and give angles: the Calculator window's Rad/Deg.</summary>
public enum AngleUnit { Radians, Degrees }

/// <summary>A measure the converter knows (Length, Mass…) and its units, by symbol, read-only.</summary>
public sealed record MeasureUnits(string Name, IReadOnlyList<string> Units);

/// <summary>
/// Math and conversions, shared by Search and the Calculator window (docs/phase-5.5/command-bar.md, What it finds): "12*7" → 84,
/// "5 km in mi" → 3.107 mi, "72 f in c" → 22.222 °C. Search's sums (<see cref="Solve"/>) take + − × ÷ (and * / x), ^, a trailing %,
/// and brackets; a lone number isn't a sum. The window's (<see cref="Evaluate"/>) add functions, constants, x!, roots and EE on the
/// same parser, which Search's input gate never lets through, so a sum Search accepts gives the same answer in both.
/// </summary>
public static partial class Calculator
{
    private enum Measure { Length, Mass, Volume, Temperature, Time, Speed, Data }

    private sealed record Unit(string Symbol, Measure Measure, double Factor);

    // Each unit's factor to its measure's base (metres, grams, litres, seconds, metres a second, bytes); temperature apart.
    private static readonly Dictionary<string, Unit> Units = Build(
        (new("mm", Measure.Length, 0.001), "mm millimeter millimeters millimetre millimetres"),
        (new("cm", Measure.Length, 0.01), "cm centimeter centimeters centimetre centimetres"),
        (new("m", Measure.Length, 1), "m meter meters metre metres"),
        (new("km", Measure.Length, 1000), "km kilometer kilometers kilometre kilometres"),
        (new("in", Measure.Length, 0.0254), "in inch inches \""),
        (new("ft", Measure.Length, 0.3048), "ft foot feet '"),
        (new("yd", Measure.Length, 0.9144), "yd yard yards"),
        (new("mi", Measure.Length, 1609.344), "mi mile miles"),
        (new("mg", Measure.Mass, 0.001), "mg milligram milligrams"),
        (new("g", Measure.Mass, 1), "g gram grams"),
        (new("kg", Measure.Mass, 1000), "kg kilo kilos kilogram kilograms"),
        (new("oz", Measure.Mass, 28.349523125), "oz ounce ounces"),
        (new("lb", Measure.Mass, 453.59237), "lb lbs pound pounds"),
        (new("st", Measure.Mass, 6350.29318), "st stone stones"),
        (new("ml", Measure.Volume, 0.001), "ml milliliter milliliters millilitre millilitres"),
        (new("l", Measure.Volume, 1), "l liter liters litre litres"),
        (new("tsp", Measure.Volume, 0.00492892159375), "tsp teaspoon teaspoons"),
        (new("tbsp", Measure.Volume, 0.01478676478125), "tbsp tablespoon tablespoons"),
        (new("fl oz", Measure.Volume, 0.0295735295625), "floz fl oz"),
        (new("cup", Measure.Volume, 0.2365882365), "cup cups"),
        (new("pt", Measure.Volume, 0.473176473), "pt pint pints"),
        (new("qt", Measure.Volume, 0.946352946), "qt quart quarts"),
        (new("gal", Measure.Volume, 3.785411784), "gal gallon gallons"),
        (new("°C", Measure.Temperature, 0), "c °c celsius centigrade"),
        (new("°F", Measure.Temperature, 0), "f °f fahrenheit"),
        (new("K", Measure.Temperature, 0), "k kelvin"),
        (new("ms", Measure.Time, 0.001), "ms millisecond milliseconds"),
        (new("s", Measure.Time, 1), "s sec secs second seconds"),
        (new("min", Measure.Time, 60), "min mins minute minutes"),
        (new("hr", Measure.Time, 3600), "h hr hrs hour hours"),
        (new("days", Measure.Time, 86400), "d day days"),
        (new("weeks", Measure.Time, 604800), "wk wks week weeks"),
        (new("m/s", Measure.Speed, 1), "m/s mps"),
        (new("km/h", Measure.Speed, 1000 / 3600.0), "km/h kmh kph"),
        (new("mph", Measure.Speed, 0.44704), "mph"),
        (new("kn", Measure.Speed, 0.514444), "kn knot knots"),
        (new("B", Measure.Data, 1), "b byte bytes"),
        (new("KB", Measure.Data, 1e3), "kb kilobyte kilobytes"),
        (new("MB", Measure.Data, 1e6), "mb megabyte megabytes"),
        (new("GB", Measure.Data, 1e9), "gb gigabyte gigabytes"),
        (new("TB", Measure.Data, 1e12), "tb terabyte terabytes"),
        (new("KiB", Measure.Data, 1024), "kib kibibyte kibibytes"),
        (new("MiB", Measure.Data, 1 << 20), "mib mebibyte mebibytes"),
        (new("GiB", Measure.Data, 1 << 30), "gib gibibyte gibibytes"),
        (new("TiB", Measure.Data, 1L << 40), "tib tebibyte tebibytes"));

    private static Dictionary<string, Unit> Build(params (Unit Unit, string Names)[] units)
    {
        var all = new Dictionary<string, Unit>(StringComparer.OrdinalIgnoreCase);
        foreach (var (unit, names) in units)
        {
            // "fl oz" is two words; every other name is one.
            foreach (var name in unit.Symbol == "fl oz" ? ["fl oz", "floz", "fluid ounce", "fluid ounces"] : names.Split(' '))
                all[name] = unit;
        }
        return all;
    }

    [GeneratedRegex(@"^\s*(-?\d+(?:\.\d+)?)\s*(.+?)\s+(?:in|to|as|into|=)\s+(.+?)\s*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Conversion();

    // A sum has an operator between two numbers ("12*7", "(3+4)/2"); "12" or "-5" alone isn't one.
    [GeneratedRegex(@"\d\s*[%)]?\s*[-+*/x×÷^]\s*[-(]*\s*\.?\d", RegexOptions.CultureInvariant)]
    private static partial Regex Operator();

    [GeneratedRegex(@"^[\d\s.,+\-*/x×÷^()%]+$", RegexOptions.CultureInvariant)]
    private static partial Regex SumOnly();

    /// <summary>Longer text is never a sum or conversion worth answering: no result, and no deep parse.</summary>
    public const int MaxLength = 200;

    /// <summary>How many brackets and minus signs may nest; deeper input shows no result instead of overflowing the stack.</summary>
    public const int MaxDepth = 64;

    /// <summary>The answer to <paramref name="text"/>, or null when it's neither a sum nor a conversion.</summary>
    public static Answer? Solve(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > MaxLength)
            return null;
        if (Conversion().Match(text) is { Success: true } m && Convert(m) is { } converted)
            return converted;
        if (!SumOnly().IsMatch(text) || !Operator().IsMatch(text))
            return null;
        try
        {
            var sum = new Sum(text.Replace(",", ""), extended: false, AngleUnit.Radians);
            double value = sum.Parse();
            return double.IsFinite(value) ? new Answer(Format(value), sum.Shown, Plain(value)) : null;
        }
        catch (FormatException) { return null; }
    }

    /// <summary>
    /// The window's sums: Search's grammar plus sin cos tan (asin acos atan, sinh cosh tanh and their inverses, in
    /// <paramref name="angles"/>), ln, log (base 10), log2, sqrt, cbrt, exp, pi, e, a postfix ! (whole numbers to 170), "a root b" (the
    /// b-th root of a) and EE ("1.5e3"). Null when it doesn't parse; NaN or infinity when it parses but has no answer.
    /// </summary>
    public static double? Evaluate(string text, AngleUnit angles = AngleUnit.Radians)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > MaxLength)
            return null;
        try { return new Sum(text, extended: true, angles).Parse(); }
        catch (FormatException) { return null; }
    }

    /// <summary>The converter's measures and their units, in the order Search knows them.</summary>
    public static IReadOnlyList<MeasureUnits> Measures { get; } = Units.Values.Distinct()
        .GroupBy(u => u.Measure).Select(g => new MeasureUnits(g.Key.ToString(), g.Select(u => u.Symbol).ToArray())).ToArray();

    /// <summary><paramref name="value"/> in <paramref name="from"/> as <paramref name="to"/> (symbols from <see cref="Measures"/>); null across measures.</summary>
    public static double? Convert(double value, string from, string to)
    {
        var a = Units.Values.FirstOrDefault(u => u.Symbol == from);
        var b = Units.Values.FirstOrDefault(u => u.Symbol == to);
        if (a is null || b is null || a.Measure != b.Measure)
            return null;
        return a.Measure == Measure.Temperature ? Temperature(value, a.Symbol, b.Symbol) : value * a.Factor / b.Factor;
    }

    private static Answer? Convert(Match m)
    {
        if (!double.TryParse(m.Groups[1].Value, NumberStyles.Float, CultureInfo.InvariantCulture, out double value)
            || !Units.TryGetValue(m.Groups[2].Value.Trim(), out var from) || !Units.TryGetValue(m.Groups[3].Value.Trim(), out var to)
            || from.Measure != to.Measure || from == to)
            return null;
        double result = from.Measure == Measure.Temperature ? Temperature(value, from.Symbol, to.Symbol) : value * from.Factor / to.Factor;
        return new Answer($"{Format(result)} {to.Symbol}", $"{Format(value)} {from.Symbol}", Plain(result));
    }

    private static double Temperature(double value, string from, string to)
    {
        double celsius = from switch { "°F" => (value - 32) * 5 / 9, "K" => value - 273.15, _ => value };
        return to switch { "°F" => celsius * 9 / 5 + 32, "K" => celsius + 273.15, _ => celsius };
    }

    /// <summary>"84", "3.107", "1,234.57": whole numbers and big ones grouped with two decimals at most, small ones three.</summary>
    internal static string Format(double value)
    {
        if (value == 0)
            return "0"; // never "-0"
        return Math.Abs(value) >= 1000 || value == Math.Round(value)
            ? value.ToString("#,##0.##", CultureInfo.CurrentCulture)
            : value.ToString("0.###", CultureInfo.CurrentCulture);
    }

    /// <summary>What Copy copies: the number as shown, without the grouping.</summary>
    private static string Plain(double value) => Format(value).Replace(CultureInfo.CurrentCulture.NumberFormat.NumberGroupSeparator, "");

    /// <summary>
    /// A recursive-descent sum: brackets and a trailing %, then ^ (right to left, so -2^2 is −4 and 2^-2 a quarter), a
    /// unary minus, × and ÷, then + and −.
    /// </summary>
    private sealed class Sum(string text, bool extended, AngleUnit angles)
    {
        private int _at;
        private int _depth;
        private readonly StringBuilder _shown = new();

        /// <summary>The sum as the detail shows it: "12 × 7".</summary>
        public string Shown => _shown.ToString().Trim();

        public double Parse()
        {
            double value = Add();
            Skip();
            if (_at != text.Length)
                throw new FormatException();
            return value;
        }

        private double Add()
        {
            double value = Multiply();
            while (Next() is '+' or '-')
            {
                char op = text[_at++];
                _shown.Append(op == '+' ? " + " : " − ");
                double right = Multiply();
                value = op == '+' ? value + right : value - right;
            }
            return value;
        }

        private double Multiply()
        {
            double value = Unary();
            while (Next() is '*' or '/' or 'x' or 'X' or '×' or '÷')
            {
                char op = text[_at++];
                bool divide = op is '/' or '÷';
                _shown.Append(divide ? " ÷ " : " × ");
                double right = Unary();
                value = divide ? value / right : value * right;
            }
            return value;
        }

        // A minus applies to the power after it: -2^2 is −(2^2).
        private double Unary()
        {
            if (Next() == '-')
            {
                _at++;
                _shown.Append('−');
                Enter();
                double negated = -Unary();
                _depth--;
                return negated;
            }
            return Power();
        }

        // The exponent may itself be negative: 2^-2.
        private double Power()
        {
            double value = Percent();
            if (extended && Word("root"))
            {
                _shown.Append(" root ");
                Enter();
                double root = Root(value, Unary());
                _depth--;
                return root;
            }
            if (Next() == '^')
            {
                _at++;
                _shown.Append('^');
                Enter();
                double power = Math.Pow(value, Unary());
                _depth--;
                return power;
            }
            return value;
        }

        private double Percent()
        {
            double value = Atom();
            while (extended && Next() == '!')
            {
                _at++;
                _shown.Append('!');
                value = Factorial(value);
            }
            if (Next() == '%')
            {
                _at++;
                _shown.Append('%');
                value /= 100;
            }
            return value;
        }

        private double Atom()
        {
            if (Next() == '(')
            {
                _at++;
                _shown.Append('(');
                Enter();
                double inner = Add();
                _depth--;
                if (Next() != ')')
                    throw new FormatException();
                _at++;
                _shown.Append(')');
                return inner;
            }
            Skip();
            if (extended && _at < text.Length && char.IsAsciiLetter(text[_at]))
                return Named();
            int start = _at;
            while (_at < text.Length && (char.IsAsciiDigit(text[_at]) || text[_at] == '.'))
                _at++;
            // EE: "1.5e3", "2e-4" (only in the window's sums; an e not followed by digits is the constant, after an operator).
            if (extended && _at < text.Length && text[_at] is 'e' or 'E')
            {
                int exponent = _at + 1;
                if (exponent < text.Length && text[exponent] is '+' or '-')
                    exponent++;
                if (exponent < text.Length && char.IsAsciiDigit(text[exponent]))
                {
                    _at = exponent;
                    while (_at < text.Length && char.IsAsciiDigit(text[_at]))
                        _at++;
                }
            }
            string number = text[start.._at];
            if (!double.TryParse(number, extended ? NumberStyles.Float : NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out double value))
                throw new FormatException();
            _shown.Append(Format(value));
            return value;
        }

        // A constant or a function and its bracketed argument.
        private double Named()
        {
            int start = _at;
            while (_at < text.Length && char.IsAsciiLetterOrDigit(text[_at]))
                _at++;
            string name = text[start.._at].ToLowerInvariant();
            if (name == "pi")
            {
                _shown.Append('π');
                return Math.PI;
            }
            if (name == "e")
            {
                _shown.Append('e');
                return Math.E;
            }
            if (Next() != '(')
                throw new FormatException();
            _at++;
            _shown.Append(name).Append('(');
            Enter();
            double x = Add();
            _depth--;
            if (Next() != ')')
                throw new FormatException();
            _at++;
            _shown.Append(')');
            double toRadians = angles == AngleUnit.Degrees ? Math.PI / 180 : 1;
            return name switch
            {
                "sin" => Clean(Math.Sin(x * toRadians)),
                "cos" => Clean(Math.Cos(x * toRadians)),
                "tan" => Tangent(x * toRadians),
                "asin" => Math.Asin(x) / toRadians,
                "acos" => Math.Acos(x) / toRadians,
                "atan" => Math.Atan(x) / toRadians,
                "sinh" => Math.Sinh(x),
                "cosh" => Math.Cosh(x),
                "tanh" => Math.Tanh(x),
                "asinh" => Math.Asinh(x),
                "acosh" => Math.Acosh(x),
                "atanh" => Math.Atanh(x),
                "ln" => Math.Log(x),
                "log" => Math.Log10(x),
                "log2" => Math.Log2(x),
                "sqrt" => Math.Sqrt(x),
                "cbrt" => Math.Cbrt(x),
                "exp" => Math.Exp(x),
                _ => throw new FormatException(),
            };
        }

        private bool Word(string word)
        {
            Skip();
            if (string.CompareOrdinal(text, _at, word, 0, word.Length) != 0)
                return false;
            _at += word.Length;
            return true;
        }

        // sin(π) is 1.2e-16 in doubles; the window shows 0, as a calculator does.
        private static double Clean(double value) => Math.Abs(value) < 1e-15 ? 0 : value;

        // tan(90°) has no answer.
        private static double Tangent(double radians) =>
            Math.Abs(Math.Cos(radians)) < 1e-15 ? double.NaN : Clean(Math.Tan(radians));

        // The b-th root of a; an odd root of a negative number stays real.
        private static double Root(double a, double b)
        {
            if (b == 0)
                return double.NaN;
            if (a < 0 && b == Math.Round(b) && Math.Abs(b % 2) == 1)
                return -Math.Pow(-a, 1 / b);
            return Math.Pow(a, 1 / b);
        }

        // Whole numbers 0 to 170 (171! is past a double); anything else has no answer.
        private static double Factorial(double n)
        {
            if (n < 0 || n != Math.Round(n) || n > 170)
                return double.NaN;
            double product = 1;
            for (int i = 2; i <= (int)n; i++)
                product *= i;
            return product;
        }

        private void Enter()
        {
            if (++_depth > MaxDepth)
                throw new FormatException();
        }

        private char? Next()
        {
            Skip();
            return _at < text.Length ? text[_at] : null;
        }

        private void Skip()
        {
            while (_at < text.Length && text[_at] == ' ')
                _at++;
        }
    }
}
