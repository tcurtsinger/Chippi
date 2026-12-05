// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using Chippi.Core.Calculation;
using Chippi.Features.Calculator.Engine;

namespace Chippi.Features.Calculator.Tests;

public sealed class KeysTests
{
    private static readonly NumberFormatInfo Us = CultureInfo.GetCultureInfo("en-US").NumberFormat;
    private static readonly NumberFormatInfo German = CultureInfo.GetCultureInfo("de-DE").NumberFormat;

    private static CalcKeys Pad(int digits = 9) => new(() => 0.25) { Format = Us, Digits = digits };

    // "12*7=" → the keys, by the characters a keyboard types.
    private static CalcKeys Run(string keys, CalcKeys? pad = null)
    {
        pad ??= Pad();
        foreach (char c in keys)
            pad.Press(c switch
            {
                >= '0' and <= '9' => CalcKey.D0 + (c - '0'),
                '.' => CalcKey.Point,
                '+' => CalcKey.Add,
                '-' => CalcKey.Subtract,
                '*' => CalcKey.Multiply,
                '/' => CalcKey.Divide,
                '^' => CalcKey.Power,
                '%' => CalcKey.Percent,
                '(' => CalcKey.Open,
                ')' => CalcKey.Close,
                '=' => CalcKey.Equals,
                '~' => CalcKey.Negate,
                'E' => CalcKey.EE,
                '<' => CalcKey.Backspace,
                _ => throw new ArgumentException(c.ToString()),
            });
        return pad;
    }

    [Theory]
    [InlineData("12*7=", "84")]
    [InlineData("2+3*4=", "14")]
    [InlineData("(2+3)*4=", "20")]
    [InlineData("2*(3+4=", "14")]
    [InlineData("2^10=", "1,024")]
    [InlineData("1240*12=", "14,880")]
    [InlineData("10/4=", "2.5")]
    [InlineData("5*=", "25")]
    [InlineData("200*50%=", "100")]
    [InlineData("5~+2=", "−3")]
    [InlineData("1.5E3+1=", "1,501")]
    [InlineData("1E~3=", "0.001")]
    public void Sums(string keys, string display) => Assert.Equal(display, Run(keys).Display);

    [Fact]
    public void The_waiting_operator_is_lit_until_its_number()
    {
        var pad = Run("12*");
        Assert.Equal("×", pad.Lit);
        Assert.Equal("12 ×", pad.Line);
        Assert.Equal("AC", pad.ClearLabel);
        Run("7", pad);
        Assert.Equal("×", pad.Lit); // lit until the next operator or =, as the mock's Typing
        Assert.Equal("7", pad.Display);
        Assert.Equal("12 ×", pad.Line);
        Assert.Equal("C", pad.ClearLabel);
    }

    [Fact]
    public void A_second_operator_replaces_the_waiting_one()
    {
        var pad = Run("12*-");
        Assert.Equal("12 −", pad.Line);
        Assert.Equal("−", pad.Lit);
        Assert.Equal("10", Run("2=", pad).Display);
    }

    [Theory]
    [InlineData("2+3+", "5")]
    [InlineData("2*3*", "6")]
    [InlineData("2+3*", "3")]
    [InlineData("2+3*4+", "14")]
    [InlineData("(2+3)", "5")]
    public void The_display_shows_the_sum_so_far(string keys, string display) => Assert.Equal(display, Run(keys).Display);

    [Fact]
    public void Equals_keeps_the_finished_sum_above_and_adds_it_to_History()
    {
        var pad = Run("3720*1.0825=");
        Assert.Equal("4,026.9", pad.Display);
        Assert.Equal("3,720 × 1.0825", pad.Line);
        var sum = Assert.Single(pad.History);
        Assert.Equal("3,720 × 1.0825", sum.Line);
        Assert.Equal(4026.9, sum.Answer, 9);
    }

    [Fact]
    public void A_lone_number_or_nothing_is_not_a_sum()
    {
        var pad = Run("=5=");
        Assert.Equal("5", pad.Display);
        Assert.Empty(pad.History);
    }

    [Fact]
    public void After_equals_a_digit_starts_over_and_an_operator_carries_the_answer()
    {
        Assert.Equal("3", Run("1+1=3").Display);
        var pad = Run("1+1=*5=");
        Assert.Equal("10", pad.Display);
        Assert.Equal("2 × 5", pad.Line);
    }

    [Fact]
    public void No_answer_is_Error_and_the_next_key_clears_it()
    {
        var pad = Run("5/0=");
        Assert.True(pad.IsError);
        Assert.Equal("Error", pad.Display);
        Assert.Null(pad.Value);
        Assert.Null(pad.CopyText);
        Assert.Equal("5 ÷ 0", pad.Line);
        Run("7", pad);
        Assert.False(pad.IsError);
        Assert.Equal("7", pad.Display);
        Assert.Equal("", pad.Line);
    }

    [Fact]
    public void Clear_then_all_clear()
    {
        var pad = Run("12*7");
        pad.Press(CalcKey.Clear);
        Assert.Equal("0", pad.Display);
        Assert.Equal("12 ×", pad.Line);
        Assert.Equal("AC", pad.ClearLabel);
        Assert.Equal("36", Run("3=", pad).Display);
        pad.Press(CalcKey.Clear);
        Assert.Equal("0", pad.Display);
        Assert.Equal("", pad.Line);
    }

    [Fact]
    public void Typing_is_grouped_and_stops_at_the_digit_limit()
    {
        Assert.Equal("123,456,789", Run("1234567890").Display);
        Assert.Equal("1,234,567,890,123,456", Run("12345678901234567", Pad(16)).Display);
        Assert.Equal("0.50", Run(".50").Display);
        Assert.Equal("12.", Run("12.").Display);
        Assert.Equal("1.5e3", Run("1.5E3").Display);
        Assert.Equal("12", Run("123<").Display);
        Assert.Equal("0", Run("1<").Display);
    }

    [Fact]
    public void Answers_round_to_the_digits_and_switch_to_e_notation_past_them()
    {
        Assert.Equal("0.33333333", Run("1/3=").Display);
        Assert.Equal("0.333333333333333", Run("1/3=", Pad(16)).Display);
        Assert.Equal("1e10", Run("100000*100000=").Display);
        Assert.Equal("−123,456,789", Run("123456~*1000-789=").Display);
    }

    [Fact]
    public void Scientific_functions_work_on_the_number()
    {
        var pad = Pad(16);
        Run("2", pad).Press(CalcKey.Sqrt);
        Assert.Equal("1.414213562373095", pad.Display);
        Assert.Equal("√2", pad.Line);

        pad = Run("30");
        pad.Press(CalcKey.Sin);
        Assert.Equal("0.5", pad.Display);
        pad.Press(CalcKey.Second);
        Run("1", pad).Press(CalcKey.Sin);
        Assert.Equal("90", pad.Display);
        Assert.Equal("sin⁻¹(1)", pad.Line);

        pad = Run("5");
        pad.Press(CalcKey.Factorial);
        Assert.Equal("120", pad.Display);
        pad = Run("3");
        pad.Press(CalcKey.Square);
        Run("+1=", pad);
        Assert.Equal("10", pad.Display);
        Assert.Equal("3² + 1", pad.Line);
    }

    [Fact]
    public void A_function_on_a_closed_bracket_takes_its_place()
    {
        var pad = Run("2*(3+4)");
        Assert.Equal("7", pad.Display);
        pad.Press(CalcKey.Square);
        Assert.Equal("49", pad.Display);
        Assert.Equal("2 × (3 + 4)²", pad.Line);
        Run("=", pad);
        Assert.Equal("98", pad.Display); // the × before the bracket survives
        Assert.Equal("2 × (3 + 4)²", pad.Line);

        pad = Run("(2+3)");
        pad.Press(CalcKey.Square);
        Assert.Equal("25", Run("=", pad).Display);
        pad = Run("(2+3)");
        pad.Press(CalcKey.Sqrt);
        Run("+1=", pad);
        Assert.Equal(Math.Sqrt(5) + 1, pad.Value!.Value, 9);
        Assert.Equal("√(2 + 3) + 1", pad.Line);
    }

    [Fact]
    public void Rad_and_Deg_switch_the_trig()
    {
        var pad = Pad();
        pad.Press(CalcKey.Angle);
        Assert.Equal(AngleUnit.Radians, pad.Angles);
        pad.Press(CalcKey.Pi);
        pad.Press(CalcKey.Cos);
        Assert.Equal("−1", pad.Display);
    }

    [Fact]
    public void Roots_powers_and_constants()
    {
        var pad = Run("27");
        pad.Press(CalcKey.Root);
        Run("3=", pad);
        Assert.Equal("3", pad.Display);
        pad = Run("2*");
        pad.Press(CalcKey.Pi);
        Run("=", pad);
        Assert.Equal("6.28318531", pad.Display);
        pad = Pad();
        pad.Press(CalcKey.Rand);
        Assert.Equal("0.25", pad.Display);
    }

    [Fact]
    public void Tan_of_ninety_degrees_is_Error()
    {
        var pad = Run("90");
        pad.Press(CalcKey.Tan);
        Assert.True(pad.IsError);
    }

    [Fact]
    public void Memory_adds_subtracts_recalls_and_clears()
    {
        var pad = Run("5");
        pad.Press(CalcKey.MemoryAdd);
        Run("=2", pad).Press(CalcKey.MemorySubtract);
        Assert.Equal(3, pad.Memory);
        pad.Press(CalcKey.AllClear);
        pad.Press(CalcKey.MemoryRecall);
        Assert.Equal("3", pad.Display);
        pad.Press(CalcKey.MemoryClear);
        Assert.Null(pad.Memory);
    }

    [Fact]
    public void Paste_takes_a_number_or_a_sum()
    {
        var pad = Pad();
        Assert.True(pad.Paste("1,240"));
        Assert.Equal("1,240", pad.Display);
        Assert.True(pad.Paste("3,720 × 1.0825"));
        Assert.Equal("4,026.9", pad.Display);
        Assert.True(pad.Paste("12*7"));
        Assert.Equal("84", pad.Display);
        Assert.False(pad.Paste("hello"));
        Assert.Equal("84", pad.Display);
        Assert.Equal("85", Run("+1=", pad).Display);
    }

    [Fact]
    public void Copy_is_plain_digits()
    {
        Assert.Equal("14880", Run("1240*12=").CopyText);
        Assert.Equal("-2.5", Run("5~/2=").CopyText);
    }

    [Fact]
    public void Regional_format_sets_the_point_and_grouping()
    {
        var pad = new CalcKeys { Format = German };
        Run("1234.5", pad);
        Assert.Equal("1.234,5", pad.Display);
        Run("*2=", pad);
        Assert.Equal("2.469", pad.Display);
        Assert.Equal("2469", pad.CopyText);
        Assert.True(pad.Paste("1.000,5"));
        Assert.Equal("1.000,5", pad.Display);
    }

    [Fact]
    public void History_recalls_and_clears()
    {
        var pad = Run("12*7=");
        Run("1+1=", pad);
        Assert.Equal(2, pad.History.Count);
        pad.Recall(pad.History[0]);
        Assert.Equal("84", pad.Display);
        Assert.Equal("12 × 7", pad.Line);
        Run("+1=", pad);
        Assert.Equal("84 + 1", pad.Line); // in a new sum it's its answer
        pad.ClearHistory();
        Assert.Empty(pad.History);
    }

    [Fact]
    public void Fit_shrinks_the_type_then_switches_to_e_notation()
    {
        double Width(string text, double size) => text.Length * size * 0.5;
        Assert.Equal(("123", 64.0), CalcDisplay.Fit("123", 123, 9, Us, 200, Width));
        var (_, size) = CalcDisplay.Fit("−123,456,789", -123456789, 9, Us, 260, Width);
        Assert.InRange(size, 40, 44);
        var (text, small) = CalcDisplay.Fit("1,234,567,890,123,456", 1234567890123456, 16, Us, 260, Width);
        Assert.Contains("e15", text);
        Assert.True(Width(text, small) <= 260);
    }
}
