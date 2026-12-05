// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows.Media;

namespace Chippi.Features.ActivityMonitor.Views;

/// <summary>Activity Monitor's colors, dark and light, from the mock (X:\Gathr\Designs\Chippi\macos-activity-monitor). The window follows the app theme.</summary>
internal sealed class AmPalette
{
    private AmPalette(bool light)
    {
        Light = light;
        if (light)
        {
            Window = Solid(0xF7, 0xF7, 0xF9);
            Text = Solid(0x1A, 0x1A, 0x1A);
            Text2 = Solid(0x6A, 0x6A, 0x72);
            Line = Solid(0, 0, 0, 0.08);
            Stripe = Solid(0, 0, 0, 0.025);
            Sel = Solid(0xE6, 0xDC, 0xFF);
            Hover = Solid(0, 0, 0, 0.05);
            Ask = Solid(0xFF, 0xFF, 0xFF);
            AskText = Text;
            AskButton = Solid(0, 0, 0, 0.07);
            AskEdge = Solid(0, 0, 0, 0.12);
            Dim = Solid(0, 0, 0, 0.18);
        }
        else
        {
            Window = Solid(0x1F, 0x1F, 0x24);
            Text = Solid(0xEC, 0xEC, 0xF0);
            Text2 = Solid(0xA6, 0xA6, 0xB0);
            Line = Solid(255, 255, 255, 0.08);
            Stripe = Solid(255, 255, 255, 0.03);
            Sel = Solid(0x3B, 0x2F, 0x63);
            Hover = Solid(255, 255, 255, 0.06);
            Ask = Solid(44, 44, 52);
            AskText = Solid(0xFF, 0xFF, 0xFF);
            AskButton = Solid(255, 255, 255, 0.1);
            AskEdge = Solid(255, 255, 255, 0.12);
            Dim = Solid(0, 0, 0, 0.3);
        }
        Field = Solid(127, 127, 140, 0.14);
        GraphBack = Solid(127, 127, 140, 0.1);
        Hung = Solid(0xFF, 0x6B, 0x6B);
        Danger = Solid(0xC4, 0x2B, 0x1C);
        Graph1 = Solid(0xB7, 0x8F, 0xFF);
        Graph2 = Solid(0xE5, 0x48, 0x4D);
        OnDanger = Solid(0xFF, 0xFF, 0xFF);
    }

    public static AmPalette Dark { get; } = new(false);

    public static AmPalette LightPalette { get; } = new(true);

    public static AmPalette For(bool light) => light ? LightPalette : Dark;

    public bool Light { get; }

    public Brush Window { get; }
    public Brush Text { get; }
    public Brush Text2 { get; }
    public Brush Line { get; }
    public Brush Stripe { get; }
    public Brush Sel { get; }
    public Brush Hover { get; }
    public Brush Field { get; }
    public Brush GraphBack { get; }
    public Brush Hung { get; }
    public Brush Danger { get; }
    public Brush OnDanger { get; }
    public Brush Graph1 { get; }
    public Brush Graph2 { get; }
    public Brush Ask { get; }
    public Brush AskText { get; }
    public Brush AskButton { get; }
    public Brush AskEdge { get; }
    public Brush Dim { get; }

    private static SolidColorBrush Solid(byte r, byte g, byte b, double alpha = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), r, g, b));
        brush.Freeze();
        return brush;
    }
}
