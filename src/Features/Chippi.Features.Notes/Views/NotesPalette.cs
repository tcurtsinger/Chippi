// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows.Media;

namespace Chippi.Features.Notes.Views;

/// <summary>Notes' colors, dark and light, from the mock (X:\Gathr\Designs\Chippi\macos-notes). The window follows the app theme.</summary>
internal sealed class NotesPalette
{
    private NotesPalette(bool light)
    {
        Light = light;
        if (light)
        {
            Window = Solid(0xFB, 0xFB, 0xFC);
            Side = Solid(0xEC, 0xEC, 0xF0);
            Text = Solid(0x1A, 0x1A, 0x1A);
            Text2 = Solid(0x6D, 0x6D, 0x75);
            Line = Solid(0, 0, 0, 0.08);
            Sel = Solid(0xE8, 0xBA, 0x3C, 0.28);
            Hover = Solid(0, 0, 0, 0.05);
            Link = Solid(0x0A, 0x5F, 0xC8);
            Ask = Solid(0xFF, 0xFF, 0xFF);
            AskText = Text;
            AskButton = Solid(0, 0, 0, 0.07);
            AskEdge = Solid(0, 0, 0, 0.12);
            Menu = Solid(0xFF, 0xFF, 0xFF, 0.98);
            MenuText = Text;
            MenuEdge = Solid(0, 0, 0, 0.12);
            MenuHover = Solid(0, 0, 0, 0.06);
            Dim = Solid(0, 0, 0, 0.18);
        }
        else
        {
            Window = Solid(0x1E, 0x1E, 0x22);
            Side = Solid(0x26, 0x26, 0x2D);
            Text = Solid(0xEC, 0xEC, 0xF0);
            Text2 = Solid(0xA2, 0xA2, 0xAC);
            Line = Solid(255, 255, 255, 0.08);
            Sel = Solid(0xE8, 0xBA, 0x3C, 0.22);
            Hover = Solid(255, 255, 255, 0.05);
            Link = Solid(0x6C, 0xB4, 0xFF);
            Ask = Solid(44, 44, 52);
            AskText = Solid(0xFF, 0xFF, 0xFF);
            AskButton = Solid(255, 255, 255, 0.1);
            AskEdge = Solid(255, 255, 255, 0.12);
            Menu = Solid(40, 40, 48, 0.97);
            MenuText = Solid(0xFF, 0xFF, 0xFF);
            MenuEdge = Solid(255, 255, 255, 0.12);
            MenuHover = Solid(255, 255, 255, 0.1);
            Dim = Solid(0, 0, 0, 0.3);
        }
        Accent = Solid(0xE8, 0xBA, 0x3C);
        Mark = Solid(0xE8, 0xBA, 0x3C, 0.4);
        Code = Solid(127, 127, 140, 0.16);
        Field = Solid(127, 127, 140, 0.14);
        Pill = Solid(127, 127, 140, 0.18);
        On = Solid(127, 127, 140, 0.2);
        Failed = Solid(0xFF, 0x6B, 0x6B);
        Danger = Solid(0xC4, 0x2B, 0x1C);
        OnDanger = Solid(0xFF, 0xFF, 0xFF);
    }

    public static NotesPalette Dark { get; } = new(false);

    public static NotesPalette LightPalette { get; } = new(true);

    public static NotesPalette For(bool light) => light ? LightPalette : Dark;

    public bool Light { get; }

    public Brush Window { get; }
    public Brush Side { get; }
    public Brush Text { get; }
    public Brush Text2 { get; }
    public Brush Line { get; }
    public Brush Sel { get; }
    public Brush Hover { get; }
    public Brush Link { get; }
    public Brush Accent { get; }
    public Brush Mark { get; }
    public Brush Code { get; }
    public Brush Field { get; }
    public Brush Pill { get; }
    public Brush On { get; }
    public Brush Failed { get; }
    public Brush Danger { get; }
    public Brush OnDanger { get; }
    public Brush Ask { get; }
    public Brush AskText { get; }
    public Brush AskButton { get; }
    public Brush AskEdge { get; }
    public Brush Menu { get; }
    public Brush MenuText { get; }
    public Brush MenuEdge { get; }
    public Brush MenuHover { get; }
    public Brush Dim { get; }

    public static readonly FontFamily Ui = new("Segoe UI");
    public static readonly FontFamily Mono = new("Cascadia Mono, Consolas");

    private static SolidColorBrush Solid(byte r, byte g, byte b, double alpha = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(alpha * 255), r, g, b));
        brush.Freeze();
        return brush;
    }
}
