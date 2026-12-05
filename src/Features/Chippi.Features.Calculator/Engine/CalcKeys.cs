// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Text;
using Chippi.Core.Calculation;

namespace Chippi.Features.Calculator.Engine;

/// <summary>A key of the window's pad (or the keyboard's stand-in for it).</summary>
public enum CalcKey
{
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9, Point,
    Add, Subtract, Multiply, Divide, Equals,
    Clear, AllClear, ClearEntry, Backspace, Negate, Percent,
    Open, Close,
    MemoryClear, MemoryAdd, MemorySubtract, MemoryRecall,
    Second, Square, Cube, Power, Exp, TenPower, Reciprocal, Sqrt, Cbrt, Root, Ln, Log10, Factorial,
    Sin, Cos, Tan, Sinh, Cosh, Tanh, E, EE, Pi, Rand, Angle,
}

/// <summary>A finished sum in History: what was typed, as the line showed it, and its answer.</summary>
public sealed record CalcSum(string Line, double Answer);

/// <summary>
/// The pad (Shared/calculator-brief.md): what's typed, the sum so far, the operator waiting for its number, memory, 2nd, Rand,
/// Rad/Deg and this window's History. Sums run on <see cref="Chippi.Core.Calculation.Calculator.Evaluate"/>, Search's own engine, so
/// precedence and brackets are its; a sum with no answer is "Error" until the next key. Pure: no window, no clipboard.
/// </summary>
public sealed class CalcKeys
{
    // A number in the sum: what the engine reads and what the line shows (Label, while it's the current number: a pasted or recalled sum's own text).
    private sealed record Entry(string Engine, string Shown, double Value, string? Typed)
    {
        public string? Label { get; init; }
    }

    private readonly Func<double> _random;
    private readonly StringBuilder _expr = new();
    private readonly StringBuilder _line = new();
    private readonly Stack<(int Expr, int Term, int Line)> _brackets = new();
    // The bracket just closed, while nothing has followed it: a function key works on it (where it starts and ends, in the sum and the line).
    private (int Expr, int Line, int ExprEnd, int LineEnd)? _group;
    private readonly List<CalcSum> _history = [];
    private int _levelStart;
    private int _termStart;
    private Entry? _entry;
    private double _last;
    private bool _done;

    public CalcKeys(Func<double>? random = null) => _random = random ?? Random.Shared.NextDouble;

    /// <summary>Windows' regional format; tests pass a fixed one.</summary>
    public NumberFormatInfo Format { get; init; } = NumberFormatInfo.CurrentInfo;

    /// <summary>9 in Basic, 16 in Scientific.</summary>
    public int Digits { get; set; } = 9;

    public AngleUnit Angles { get; set; } = AngleUnit.Degrees;

    /// <summary>2nd: the function keys show their inverses (and 10ˣ is 2ˣ, log₁₀ is log₂).</summary>
    public bool Second { get; private set; }

    public double? Memory { get; private set; }

    public bool IsError { get; private set; }

    /// <summary>The operator waiting for its number ("×"), lit on the pad until a number comes.</summary>
    public string? Lit { get; private set; }

    /// <summary>"C" once something's typed, else "AC".</summary>
    public string ClearLabel => _entry is { Typed: "" } || (_entry is null && !IsError) ? "AC" : "C";

    /// <summary>This window's sums, oldest first.</summary>
    public IReadOnlyList<CalcSum> History => _history;

    /// <summary>The number the display shows (null with Error).</summary>
    public double? Value => IsError ? null : _entry?.Value ?? _last;

    /// <summary>The display's text: what's being typed as typed, else the number at <see cref="Digits"/>.</summary>
    public string Display => IsError ? CalcDisplay.Error
        : _entry is { Typed: { } typed } ? CalcDisplay.Typed(typed, Format)
        : CalcDisplay.Format(_entry?.Value ?? _last, Digits, Format);

    /// <summary>The line above: the sum so far (the finished one after =), and a function's own form ("√2").</summary>
    public string Line
    {
        get
        {
            string line = _line.ToString();
            if (_entry is { Typed: null } entry)
            {
                string shown = entry.Label ?? entry.Shown;
                line = line.Length == 0 ? shown : line + " " + shown;
            }
            return line;
        }
    }

    /// <summary>Raised after every key that changed something.</summary>
    public event Action? Changed;

    public void Press(CalcKey key)
    {
        if (IsError && key is not (CalcKey.Second or CalcKey.Angle or CalcKey.MemoryClear))
        {
            Reset();
            if (key is CalcKey.Clear or CalcKey.AllClear or CalcKey.ClearEntry or CalcKey.Backspace)
            {
                Changed?.Invoke();
                return;
            }
        }
        switch (key)
        {
            case >= CalcKey.D0 and <= CalcKey.D9:
                Type((char)('0' + (key - CalcKey.D0)));
                break;
            case CalcKey.Point:
                Type('.');
                break;
            case CalcKey.EE:
                Type('e');
                break;
            case CalcKey.Add: Binary(" + ", "+", term: true); break;
            case CalcKey.Subtract: Binary(" - ", CalcDisplay.Minus, term: true); break;
            case CalcKey.Multiply: Binary(" * ", "×", term: false); break;
            case CalcKey.Divide: Binary(" / ", "÷", term: false); break;
            case CalcKey.Power: Binary(" ^ ", "^", term: false); break;
            case CalcKey.Root: Binary(" root ", "ʸ√", term: false); break;
            case CalcKey.Equals: Finish(); break;
            case CalcKey.Clear:
                if (ClearLabel == "AC")
                    Reset();
                else
                    _entry = Typing("");
                break;
            case CalcKey.AllClear: Reset(); break;
            case CalcKey.ClearEntry: _entry = Typing(""); break;
            case CalcKey.Backspace: Backspace(); break;
            case CalcKey.Negate: Negate(); break;
            case CalcKey.Percent: Apply("({0})/100", "{0}%"); break;
            case CalcKey.Open: Open(); break;
            case CalcKey.Close: Close(); break;
            case CalcKey.MemoryClear: Memory = null; break;
            case CalcKey.MemoryAdd: if (Value is { } add) Memory = (Memory ?? 0) + add; break;
            case CalcKey.MemorySubtract: if (Value is { } sub) Memory = (Memory ?? 0) - sub; break;
            case CalcKey.MemoryRecall: if (Memory is { } m) Put(Number(m)); break;
            case CalcKey.Second: Second = !Second; break;
            case CalcKey.Angle: Angles = Angles == AngleUnit.Degrees ? AngleUnit.Radians : AngleUnit.Degrees; break;
            case CalcKey.Square: Apply("({0})^2", "{0}²"); break;
            case CalcKey.Cube: Apply("({0})^3", "{0}³"); break;
            case CalcKey.Exp: Apply("exp({0})", "e^{0}"); break;
            case CalcKey.TenPower: if (Second) Apply("2^({0})", "2^{0}"); else Apply("10^({0})", "10^{0}"); break;
            case CalcKey.Reciprocal: Apply("1/({0})", "1/{0}"); break;
            case CalcKey.Sqrt: Apply("sqrt({0})", "√{0}"); break;
            case CalcKey.Cbrt: Apply("cbrt({0})", "∛{0}"); break;
            case CalcKey.Ln: Apply("ln({0})", "ln({0})"); break;
            case CalcKey.Log10: if (Second) Apply("log2({0})", "log₂({0})"); else Apply("log({0})", "log₁₀({0})"); break;
            case CalcKey.Factorial: Apply("({0})!", "{0}!"); break;
            case CalcKey.Sin: Trig("sin"); break;
            case CalcKey.Cos: Trig("cos"); break;
            case CalcKey.Tan: Trig("tan"); break;
            case CalcKey.Sinh: Trig("sinh"); break;
            case CalcKey.Cosh: Trig("cosh"); break;
            case CalcKey.Tanh: Trig("tanh"); break;
            case CalcKey.Pi: Put(new Entry("pi", "π", Math.PI, null)); break;
            case CalcKey.E: Put(new Entry("e", "e", Math.E, null)); break;
            case CalcKey.Rand: Put(Number(_random())); break;
        }
        Changed?.Invoke();
    }

    /// <summary>A pasted number or sum ("1,240", "12*7", "3,720 × 1.0825") as the current number; false when it's neither.</summary>
    public bool Paste(string text)
    {
        text = text.Trim();
        if (text.Length == 0 || text.Length > Chippi.Core.Calculation.Calculator.MaxLength)
            return false;
        if (IsError)
            Reset();
        string plain = text.Replace(CalcDisplay.Minus, "-");
        if (double.TryParse(plain, NumberStyles.Float | NumberStyles.AllowThousands, Format, out double number))
            Put(Number(number));
        else
        {
            string sum = plain.Replace('×', '*').Replace('÷', '/').Replace(Format.NumberGroupSeparator, "");
            if (Format.NumberDecimalSeparator != ".")
                sum = sum.Replace(Format.NumberDecimalSeparator, ".");
            if (Chippi.Core.Calculation.Calculator.Evaluate(sum, Angles) is not { } value || !double.IsFinite(value))
                return false;
            Put(Number(value) with { Label = text });
        }
        Changed?.Invoke();
        return true;
    }

    /// <summary>What Copy copies: the shown number as plain digits (no grouping); null with Error.</summary>
    public string? CopyText => Value is { } v ? CalcDisplay.Format(v, Digits, Format, grouped: false).Replace(CalcDisplay.Minus, Format.NegativeSign) : null;

    /// <summary>A sum from History as the current number.</summary>
    public void Recall(CalcSum sum)
    {
        if (IsError)
            Reset();
        Put(Number(sum.Answer) with { Label = sum.Line });
        Changed?.Invoke();
    }

    public void ClearHistory()
    {
        _history.Clear();
        Changed?.Invoke();
    }

    private void Type(char c)
    {
        if (_done)
            Start();
        string typed = _entry?.Typed ?? "";
        if (_entry is { Typed: null })
            typed = "";
        int e = typed.IndexOf('e');
        switch (c)
        {
            case '.':
                if (typed.Contains('.') || e >= 0)
                    return;
                typed = (typed is "" or "-" ? typed + "0" : typed) + ".";
                break;
            case 'e':
                if (e >= 0 || !typed.Any(char.IsAsciiDigit))
                    return;
                typed += "e";
                break;
            default:
                if (e >= 0)
                {
                    if (typed.Length - e - 1 - (typed.EndsWith('-') || typed[(e + 1)..].StartsWith('-') ? 1 : 0) >= 3)
                        return; // exponents to three digits
                }
                else if (typed.Count(char.IsAsciiDigit) >= Digits && typed is not ("0" or "-0"))
                    return;
                typed = typed switch { "0" => c.ToString(), "-0" => "-" + c, _ => typed + c };
                break;
        }
        _entry = Typing(typed); // the operator stays lit while its number is typed
    }

    private void Backspace()
    {
        if (_entry is not { Typed: { Length: > 0 } typed })
            return;
        typed = typed[..^1];
        _entry = Typing(typed is "-" ? "" : typed);
    }

    private void Negate()
    {
        if (_entry is { Typed: { } typed })
        {
            int e = typed.IndexOf('e');
            if (e >= 0 && e == typed.Length - 1)
                typed += "-"; // ± right after EE signs the exponent
            else if (e >= 0 && typed.EndsWith("e-", StringComparison.Ordinal))
                typed = typed[..^1];
            else
                typed = typed.StartsWith('-') ? typed[1..] : "-" + (typed.Length == 0 ? "0" : typed);
            _entry = Typing(typed);
            return;
        }
        Apply("-({0})", CalcDisplay.Minus + "{0}");
    }

    private void Binary(string op, string shown, bool term)
    {
        if (_done)
        {
            Start();
            Commit(Number(_last));
        }
        else if (_entry is { } entry)
            Commit(entry);
        else if (Lit is not null)
            Drop();
        else if (_expr.Length == _levelStart)
            Commit(Number(_last));
        // What the display shows while the next number is awaited: this bracket's sum for + and −, the product run for × and ÷.
        if (term || op is " * " or " / ")
            Preview(term ? _levelStart : _termStart);
        _expr.Append(op);
        _line.Append(' ').Append(shown);
        if (term)
            _termStart = _expr.Length;
        Lit = shown;
        _entry = null;
    }

    private void Finish()
    {
        if (_done || (_expr.Length == 0 && _entry is null))
            return;
        bool plain = _expr.Length == 0 && _entry is { Typed: not null }; // "5 =" is just 5, not a sum for History
        if (_entry is { } entry)
            Commit(entry);
        else if (Lit is not null || _expr.Length == _levelStart)
            Commit(Number(_last)); // "5 × =" is 25, as on a Mac
        while (_brackets.Count > 0)
            CloseOne();
        double? answer = Chippi.Core.Calculation.Calculator.Evaluate(_expr.ToString(), Angles);
        _entry = null;
        Lit = null;
        if (answer is not { } value || !double.IsFinite(value))
        {
            IsError = true;
            return;
        }
        _last = value;
        if (!plain)
            _history.Add(new CalcSum(_line.ToString(), value));
        _done = true;
    }

    private void Open()
    {
        if (_done)
            Start();
        if (_entry is { } entry)
        {
            Commit(entry);
            _expr.Append(" * ");
            _line.Append(" ×");
        }
        _brackets.Push((_levelStart, _termStart, _line.Length));
        _expr.Append('(');
        _line.Append(_line.Length == 0 || _line[^1] == '(' ? "(" : " (");
        _levelStart = _termStart = _expr.Length;
        Lit = null;
    }

    private void Close()
    {
        if (_brackets.Count == 0 || _done)
            return;
        if (_entry is { } entry)
            Commit(entry);
        else if (Lit is not null || _expr.Length == _levelStart)
            Commit(Number(_last));
        int start = _levelStart;
        int line = CloseOne();
        _group = (start - 1, line, _expr.Length, _line.Length);
        // The display shows the bracket's own answer.
        if (Chippi.Core.Calculation.Calculator.Evaluate(_expr.ToString(start - 1, _expr.Length - start + 1), Angles) is { } value && double.IsFinite(value))
            _last = value;
        Lit = null;
    }

    private int CloseOne()
    {
        _expr.Append(')');
        _line.Append(')');
        (_levelStart, _termStart, int line) = _brackets.Pop();
        return line;
    }

    private void Trig(string name)
    {
        string fn = Second ? "a" + name : name;
        string shown = Second ? name + "⁻¹" : name;
        Apply(fn + "({0})", shown + "({0})");
    }

    // A function of the current number (or the answer so far), worked out at once.
    private void Apply(string engine, string shown)
    {
        var target = _entry ?? Number(_last);
        if (_entry is null && !_done && _group is { } g && g.ExprEnd == _expr.Length && g.LineEnd == _line.Length)
        {
            // "2 × (3 + 4) x²": the function takes the bracket's place in the sum, not a second number beside it.
            target = new Entry(_expr.ToString(g.Expr, _expr.Length - g.Expr), _line.ToString(g.Line, _line.Length - g.Line).TrimStart(), _last, null);
            _expr.Length = g.Expr;
            _line.Length = g.Line;
        }
        _group = null;
        if (_done)
            Start();
        if (target.Typed is not null)
            target = Number(target.Value) with { Shown = CalcDisplay.Format(target.Value, Digits, Format) };
        string expr = string.Format(CultureInfo.InvariantCulture, engine, target.Engine);
        double? value = Chippi.Core.Calculation.Calculator.Evaluate(expr, Angles);
        if (value is not { } v || !double.IsFinite(v))
        {
            IsError = true;
            _entry = null;
            Lit = null;
            return;
        }
        _entry = new Entry("(" + expr + ")", string.Format(CultureInfo.InvariantCulture, shown, target.Shown), v, null);
    }

    private void Put(Entry entry)
    {
        if (_done)
            Start();
        _entry = entry;
    }

    private void Commit(Entry entry)
    {
        _expr.Append(entry.Engine);
        string shown = entry.Typed is { } typed ? CalcDisplay.Typed(typed, Format) : entry.Shown;
        _line.Append(_line.Length == 0 || _line[^1] == '(' ? "" : " ").Append(shown);
        _last = entry.Value;
        _entry = null;
    }

    // Replaces the waiting operator ("12 × −" is "12 −").
    private void Drop()
    {
        int at = _expr.Length - 1;
        while (at >= 0 && _expr[at] == ' ')
            at--;
        while (at >= 0 && _expr[at] != ' ')
            at--;
        _expr.Length = Math.Max(at, 0);
        int shown = _line.ToString().LastIndexOf(' ');
        _line.Length = Math.Max(shown, 0);
        if (_termStart > _expr.Length)
            _termStart = _levelStart;
        Lit = null;
    }

    private void Preview(int from)
    {
        if (from < _expr.Length
            && Chippi.Core.Calculation.Calculator.Evaluate(_expr.ToString(from, _expr.Length - from), Angles) is { } value
            && double.IsFinite(value))
            _last = value;
    }

    // A new sum after =, carrying the answer.
    private void Start()
    {
        _expr.Clear();
        _line.Clear();
        _brackets.Clear();
        _group = null;
        _levelStart = _termStart = 0;
        _done = false;
    }

    private void Reset()
    {
        Start();
        _entry = null;
        _last = 0;
        Lit = null;
        IsError = false;
    }

    private Entry Typing(string typed)
    {
        double value = Parse(typed);
        return new Entry(Invariant(value), CalcDisplay.Typed(typed, Format), value, typed);
    }

    private Entry Number(double value) => new(Invariant(value), CalcDisplay.Format(value, Digits, Format), value, null);

    private static double Parse(string typed)
    {
        string number = typed.TrimEnd('-').TrimEnd('e');
        return number is "" or "-" ? 0 : double.Parse(number, NumberStyles.Float, CultureInfo.InvariantCulture);
    }

    private static string Invariant(double value)
    {
        string text = value.ToString("R", CultureInfo.InvariantCulture);
        return value < 0 ? "(" + text + ")" : text;
    }
}
