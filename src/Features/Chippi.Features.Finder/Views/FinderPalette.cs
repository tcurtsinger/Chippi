// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows.Media;

namespace Chippi.Features.Finder.Views;

/// <summary>Finder's colors, dark and light, from docs' macos-finder mock. The window follows the app theme.</summary>
public sealed class FinderPalette
{
    private FinderPalette(bool light)
    {
        Light = light;
        if (light)
        {
            Window = Solid(0xFF, 0xFF, 0xFF);
            Side = Solid(236, 236, 240, 0.78);
            SideSolid = Solid(236, 236, 240);
            Tool = Solid(0xF6, 0xF6, 0xF8);
            Text = Solid(0x1A, 0x1A, 0x1A);
            Text2 = Solid(0, 0, 0, 0.6);
            Text3 = Solid(0x6E, 0x6E, 0x73);
            Line = Solid(0, 0, 0, 0.08);
            Field = Solid(0, 0, 0, 0.06);
            Hover = Solid(0, 0, 0, 0.04);
            SelSoft = Solid(0, 0, 0, 0.06);
            SegOn = Solid(0xFF, 0xFF, 0xFF);
            Folder = Solid(0x3A, 0x9B, 0xF0);
            Stripe = Solid(127, 127, 127, 0.05);
            Dim = Solid(0, 0, 0, 0.18);
            Glass = Solid(246, 246, 248, 0.86);
            GlassSolid = Solid(246, 246, 248, 0.97);
            GlassText = Text;
            GlassButton = Solid(0, 0, 0, 0.07);
            GlassEdge = Solid(0, 0, 0, 0.1);
        }
        else
        {
            Window = Solid(0x1E, 0x1E, 0x22);
            Side = Solid(44, 44, 52, 0.72);
            SideSolid = Solid(0x2A, 0x2A, 0x31);
            Tool = Solid(0x26, 0x26, 0x2B);
            Text = Solid(0xFF, 0xFF, 0xFF);
            Text2 = Solid(255, 255, 255, 0.62);
            Text3 = Solid(255, 255, 255, 0.45);
            Line = Solid(255, 255, 255, 0.08);
            Field = Solid(255, 255, 255, 0.08);
            Hover = Solid(255, 255, 255, 0.06);
            SelSoft = Solid(255, 255, 255, 0.08);
            SegOn = Solid(255, 255, 255, 0.16);
            Folder = Solid(0x5A, 0xB0, 0xFF);
            Stripe = Solid(127, 127, 127, 0.05);
            Dim = Solid(0, 0, 0, 0.25);
            Glass = Solid(30, 30, 36, 0.82);
            GlassSolid = Solid(30, 30, 36, 0.97);
            GlassText = Solid(0xFF, 0xFF, 0xFF);
            GlassButton = Solid(255, 255, 255, 0.12);
            GlassEdge = Solid(255, 255, 255, 0.12);
        }
        Sel = Solid(0x2F, 0x6F, 0xEB);
        OnSel = Solid(0xFF, 0xFF, 0xFF);
        CloseHover = Solid(0xC4, 0x2B, 0x1C);
    }

    public static FinderPalette Dark { get; } = new(false);

    public static FinderPalette LightPalette { get; } = new(true);

    public static FinderPalette For(bool light) => light ? LightPalette : Dark;

    public bool Light { get; }

    public Brush Window { get; }
    public Brush Side { get; }
    /// <summary>The sidebar without glass: transparency effects off, or the shots.</summary>
    public Brush SideSolid { get; }
    public Brush Tool { get; }
    public Brush Text { get; }
    public Brush Text2 { get; }
    public Brush Text3 { get; }
    public Brush Line { get; }
    public Brush Field { get; }
    public Brush Hover { get; }
    public Brush SelSoft { get; }
    public Brush SegOn { get; }
    public Brush Sel { get; }
    public Brush OnSel { get; }
    public Brush Folder { get; }
    public Brush Stripe { get; }
    public Brush Dim { get; }
    public Brush Glass { get; }
    /// <summary>Quick Look's card where nothing blurs what's behind it.</summary>
    public Brush GlassSolid { get; }
    public Brush GlassText { get; }
    public Brush GlassButton { get; }
    public Brush GlassEdge { get; }
    public Brush CloseHover { get; }

    private static SolidColorBrush Solid(byte r, byte g, byte b, double alpha = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), r, g, b));
        brush.Freeze();
        return brush;
    }
}
