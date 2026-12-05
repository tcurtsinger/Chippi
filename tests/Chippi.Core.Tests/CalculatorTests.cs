// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Calculation;
using Xunit;

namespace Chippi.Core.Tests;

public sealed class CalculatorTests
{
    [Theory]
    [InlineData("12*7", 84)]
    [InlineData("2^10", 1024)]
    [InlineData("(1+2)*3", 9)]
    [InlineData("200*50%", 100)]
    [InlineData("-3+5", 2)]
    public void Evaluate_gives_Searchs_answers(string text, double expected)
    {
        Assert.Equal(expected, Calculator.Evaluate(text)!.Value, 12);
        Assert.NotNull(Calculator.Solve(text));
    }

    [Theory]
    [InlineData("sin(90)", 1)]
    [InlineData("cos(180)", -1)]
    [InlineData("sin(180)", 0)]
    [InlineData("asin(1)", 90)]
    [InlineData("atan(1)", 45)]
    public void Trig_reads_degrees(string text, double expected) =>
        Assert.Equal(expected, Calculator.Evaluate(text, AngleUnit.Degrees)!.Value, 12);

    [Fact]
    public void Trig_reads_radians() => Assert.Equal(0, Calculator.Evaluate("sin(pi)")!.Value, 12);

    [Fact]
    public void Tan_of_a_right_angle_has_no_answer() =>
        Assert.True(double.IsNaN(Calculator.Evaluate("tan(90)", AngleUnit.Degrees)!.Value));

    [Theory]
    [InlineData("ln(e)", 1)]
    [InlineData("log(1000)", 3)]
    [InlineData("log2(8)", 3)]
    [InlineData("sqrt(16)", 4)]
    [InlineData("cbrt(-27)", -3)]
    [InlineData("exp(0)", 1)]
    [InlineData("5!", 120)]
    [InlineData("0!", 1)]
    [InlineData("3!+1", 7)]
    [InlineData("27 root 3", 3)]
    [InlineData("-8 root 3", -2)]
    [InlineData("1.5e3", 1500)]
    [InlineData("2e-2*100", 2)]
    [InlineData("2*e", 2 * Math.E)]
    [InlineData("pi*2", 2 * Math.PI)]
    [InlineData("sinh(0)+cosh(0)", 1)]
    public void Functions_and_constants(string text, double expected) =>
        Assert.Equal(expected, Calculator.Evaluate(text)!.Value, 12);

    [Theory]
    [InlineData("2.5!")]
    [InlineData("171!")]
    [InlineData("(-1)!")]
    [InlineData("sqrt(-1)")]
    [InlineData("4 root 0")]
    public void No_answer_is_NaN(string text) => Assert.True(double.IsNaN(Calculator.Evaluate(text)!.Value));

    [Fact]
    public void Divide_by_zero_is_infinite() => Assert.True(double.IsInfinity(Calculator.Evaluate("1/0")!.Value));

    [Theory]
    [InlineData("")]
    [InlineData("sin 90")]
    [InlineData("foo(2)")]
    [InlineData("2+")]
    [InlineData("(1")]
    public void Unparsed_is_null(string text) => Assert.Null(Calculator.Evaluate(text));

    [Theory]
    [InlineData("sin(90)")]
    [InlineData("5!")]
    [InlineData("1e3")]
    [InlineData("pi*2")]
    public void Search_never_takes_the_windows_grammar(string text) => Assert.Null(Calculator.Solve(text));

    [Fact]
    public void Measures_list_the_units()
    {
        var length = Assert.Single(Calculator.Measures, m => m.Name == "Length");
        Assert.Contains("km", length.Units);
        Assert.Contains("mi", length.Units);
        Assert.DoesNotContain(Calculator.Measures, m => m.Units.Count == 0);
    }

    [Fact]
    public void Convert_within_a_measure()
    {
        Assert.Equal(3.10686, Calculator.Convert(5, "km", "mi")!.Value, 4);
        Assert.Null(Calculator.Convert(5, "km", "kg"));
        Assert.Null(Calculator.Convert(5, "km", "nope"));
    }
}
