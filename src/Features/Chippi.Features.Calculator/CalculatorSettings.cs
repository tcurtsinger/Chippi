// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Calculation;

namespace Chippi.Features.Calculator;

/// <summary>The window's views (View menu, Ctrl+1–3).</summary>
public enum CalcMode { Basic, Scientific, Convert }

/// <summary>Calculator's settings: the window's place, its view, History shown, Rad/Deg and Convert's units.</summary>
public sealed record CalculatorSettings
{
    /// <summary>The window's top left in DIPs; null opens it centered.</summary>
    public double? Left { get; init; }

    public double? Top { get; init; }

    public CalcMode View { get; init; } = CalcMode.Basic;

    public bool History { get; init; }

    public AngleUnit Angles { get; init; } = AngleUnit.Degrees;

    public string Measure { get; init; } = "Length";

    public string From { get; init; } = "km";

    public string To { get; init; } = "mi";

    /// <summary>Fixes values a hand-edited file could break: unknown units fall back to Length's km and mi.</summary>
    public CalculatorSettings Validated()
    {
        var measure = Chippi.Core.Calculation.Calculator.Measures.FirstOrDefault(m => m.Name == Measure);
        bool units = measure is not null && measure.Units.Contains(From) && measure.Units.Contains(To);
        return this with
        {
            Left = Left is { } left && double.IsFinite(left) ? left : null,
            Top = Top is { } top && double.IsFinite(top) ? top : null,
            View = Enum.IsDefined(View) ? View : CalcMode.Basic,
            Angles = Enum.IsDefined(Angles) ? Angles : AngleUnit.Degrees,
            Measure = units ? Measure : "Length",
            From = units ? From : "km",
            To = units ? To : "mi",
        };
    }
}
