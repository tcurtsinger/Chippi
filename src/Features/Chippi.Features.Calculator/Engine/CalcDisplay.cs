// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Text;

namespace Chippi.Features.Calculator.Engine;

/// <summary>
/// How the window writes numbers (Shared/calculator-brief.md, Display): grouping and the decimal point from Windows' regional format,
/// up to 9 digits in Basic and 16 in Scientific, a true minus sign, and e notation once a number has more digits than that.
/// </summary>
public static class CalcDisplay
{
    public const string Minus = "−";
    public const string Error = "Error";
    public const double LargestType = 64;
    public const double SmallestType = 40;

    /// <summary><paramref name="value"/> rounded to <paramref name="digits"/> significant digits, grouped, or in e notation past them.</summary>
    public static string Format(double value, int digits, NumberFormatInfo format, bool grouped = true)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return Error;
        if (value == 0)
            return "0";
        double rounded = double.Parse(value.ToString("G" + digits, CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        int whole = (int)Math.Floor(Math.Log10(Math.Abs(rounded))) + 1; // digits before the point; 0 or less for 0.0…
        if (whole > digits || 1 - whole >= digits)
            return Scientific(rounded, digits, format);
        int decimals = Math.Max(0, digits - Math.Max(whole, 1));
        string text = rounded.ToString((grouped ? "N" : "F") + decimals, format);
        if (decimals > 0)
            text = text.TrimEnd('0').TrimEnd(format.NumberDecimalSeparator.ToCharArray());
        return Sign(text, format);
    }

    /// <summary>e notation ("1.23456e15") with as many digits as fit in <paramref name="digits"/>.</summary>
    public static string Scientific(double value, int digits, NumberFormatInfo format)
    {
        if (double.IsNaN(value) || double.IsInfinity(value))
            return Error;
        string pattern = "0." + new string('#', Math.Max(1, digits - 4)) + "e0";
        return Sign(value.ToString(pattern, format), format);
    }

    /// <summary>What's being typed (digits, a point, an "e" and its exponent), grouped as it's typed, with its trailing point or zeros kept.</summary>
    public static string Typed(string typed, NumberFormatInfo format)
    {
        if (typed.Length == 0)
            return "0";
        bool negative = typed[0] == '-';
        string body = negative ? typed[1..] : typed;
        int e = body.IndexOf('e');
        string mantissa = e < 0 ? body : body[..e];
        string exponent = e < 0 ? "" : "e" + body[(e + 1)..].Replace("-", Minus);
        int point = mantissa.IndexOf('.');
        string whole = point < 0 ? mantissa : mantissa[..point];
        var shown = new StringBuilder();
        if (negative)
            shown.Append(Minus);
        shown.Append(whole.Length == 0 ? "0" : Group(whole, format));
        if (point >= 0)
            shown.Append(format.NumberDecimalSeparator).Append(mantissa[(point + 1)..]);
        return shown.Append(exponent).ToString();
    }

    /// <summary>
    /// The answer's type: the largest size from 64 down to 40 at which <paramref name="text"/> fits <paramref name="room"/>; past 40, the
    /// number in e notation at the largest size that fits (40 at least). <paramref name="width"/> measures a text at a size.
    /// </summary>
    public static (string Text, double Size) Fit(string text, double? value, int digits, NumberFormatInfo format, double room, Func<string, double, double> width)
    {
        for (double size = LargestType; size >= SmallestType; size--)
            if (width(text, size) <= room)
                return (text, size);
        if (value is not { } v || double.IsNaN(v) || double.IsInfinity(v))
            return (text, SmallestType);
        // Fewer digits until the e notation fits at 40.
        for (int keep = digits; keep >= 2; keep--)
        {
            string e = Scientific(v, keep, format);
            for (double size = LargestType; size >= SmallestType; size--)
                if (width(e, size) <= room)
                    return (e, size);
        }
        return (Scientific(v, 2, format), SmallestType);
    }

    private static string Group(string digits, NumberFormatInfo format) =>
        decimal.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out decimal whole) ? whole.ToString("N0", format) : digits;

    private static string Sign(string text, NumberFormatInfo format) =>
        text.StartsWith(format.NegativeSign, StringComparison.Ordinal) ? Minus + text[format.NegativeSign.Length..] : text;
}
