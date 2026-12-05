// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows.Media;

namespace Chippi.Features.Calculator.Views;

/// <summary>Calculator's colors, dark and light, from the mock (X:\Gathr\Designs\Chippi\macos-calculator). The window follows the app theme.</summary>
internal sealed class CalcPalette
{
    private CalcPalette(bool light, bool glass)
    {
        Light = light;
        if (light)
        {
            Window = glass ? Solid(246, 246, 248, 0.92) : Solid(246, 246, 248);
            Text = Solid(0x1A, 0x1A, 0x1A);
            Text2 = Solid(0x6D, 0x6D, 0x75);
            Digit = Solid(0xD4, 0xD4, 0xD8);
            Function = Solid(0xFB, 0xFB, 0xFC);
            Line = Solid(0, 0, 0, 0.08);
            Pill = Solid(127, 127, 140, 0.2);
            Selected = Solid(127, 127, 140, 0.18);
            Hover = Solid(0, 0, 0, 0.05);
            Menu = Solid(0xFF, 0xFF, 0xFF);
            MenuEdge = Solid(0, 0, 0, 0.12);
        }
        else
        {
            Window = glass ? Solid(30, 30, 34, 0.9) : Solid(30, 30, 34);
            Text = Solid(0xF2, 0xF2, 0xF4);
            Text2 = Solid(0x9D, 0x9D, 0xA6);
            Digit = Solid(0x5B, 0x5B, 0x62);
            Function = Solid(0x3C, 0x3C, 0x42);
            Line = Solid(255, 255, 255, 0.08);
            Pill = Solid(127, 127, 140, 0.2);
            Selected = Solid(127, 127, 140, 0.18);
            Hover = Solid(255, 255, 255, 0.06);
            Menu = Solid(40, 40, 48);
            MenuEdge = Solid(255, 255, 255, 0.12);
        }
    }

    public static CalcPalette For(bool light, bool glass) => new(light, glass);

    public bool Light { get; }

    public Brush Window { get; }
    public Brush Text { get; }
    public Brush Text2 { get; }
    public Brush Digit { get; }
    public Brush Function { get; }
    public Brush Line { get; }
    public Brush Pill { get; }
    public Brush Selected { get; }
    public Brush Hover { get; }
    public Brush Menu { get; }
    public Brush MenuEdge { get; }

    public static readonly Brush Operator = Solid(0xFF, 0x9F, 0x0A);
    public static readonly Brush White = Solid(0xFF, 0xFF, 0xFF);
    public static readonly Brush CloseHover = Solid(0xC4, 0x2B, 0x1C);

    private static SolidColorBrush Solid(byte r, byte g, byte b, double a = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * 255), r, g, b));
        brush.Freeze();
        return brush;
    }
}
