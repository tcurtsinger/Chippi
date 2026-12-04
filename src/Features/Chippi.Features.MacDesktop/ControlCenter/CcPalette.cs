// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Media;

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>
/// Control Center's glass and ink in the app theme (Designs/macos-control-center): the mock's tint over Windows' acrylic,
/// or a denser tint where transparency is off, as the dock does. The accent is the island's.
/// </summary>
public sealed class CcPalette
{
    public bool Light { get; }
    public Brush Glass { get; }
    public Brush Edge { get; }
    public Brush Tile { get; }
    public Brush Disc { get; }
    public Brush Ink { get; }
    public Brush Ink2 { get; }
    public Brush Track { get; }
    public Brush Fill { get; }
    public Brush Row { get; }
    public Brush Ring { get; }
    public Brush Accent { get; }
    public Brush OnAccent { get; }
    public Brush Critical { get; } = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));

    public CcPalette(bool light, bool blurred)
    {
        Light = light;
        byte glass = blurred ? (light ? (byte)0xB8 : (byte)0x9E) : (byte)0xF2;
        Glass = Frozen(light ? Color.FromArgb(glass, 0xF6, 0xF6, 0xF8) : Color.FromArgb(glass, 0x1A, 0x1A, 0x20));
        Edge = Frozen(light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        Tile = Frozen(light ? Color.FromArgb(0x0D, 0, 0, 0) : Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        Disc = Frozen(light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        Ink = Frozen(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        Ink2 = Frozen(light ? Color.FromRgb(0x5D, 0x5D, 0x5D) : Color.FromRgb(0xC9, 0xC9, 0xC9));
        Track = Frozen(light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF));
        Fill = Frozen(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        Row = Frozen(light ? Color.FromArgb(0x0F, 0, 0, 0) : Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        Ring = Frozen(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        var accent = light
            ? new LinearGradientBrush(Color.FromRgb(0x8F, 0x5C, 0xFF), Color.FromRgb(0x5B, 0x86, 0xFF), new Point(0, 0), new Point(1, 1))
            : new LinearGradientBrush(Color.FromRgb(0xB7, 0x8F, 0xFF), Color.FromRgb(0x82, 0xAE, 0xFF), new Point(0, 0), new Point(1, 1));
        accent.Freeze();
        Accent = accent;
        OnAccent = Frozen(light ? Colors.White : Color.FromRgb(0x17, 0x0F, 0x2E));
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}

/// <summary>Where the panel and its list go, in physical pixels. Pure and tested.</summary>
public static class CcPlacement
{
    public const double Width = 340, ListWidth = 280, Drop = 4, Inset = 8, Gap = 8;

    /// <summary>
    /// The panel: under the right end of the bar whose display's work area is <paramref name="work"/> (which starts under
    /// the bar), <see cref="Drop"/> below it and <see cref="Inset"/> in from the right; no taller than the room there.
    /// </summary>
    public static Rect Panel(Rect work, double scale, double height)
    {
        double width = Width * scale;
        double tall = Math.Min(height * scale, Math.Max(1, work.Height - (Drop + Inset) * scale));
        return new Rect(Math.Max(work.Left + Inset * scale, work.Right - Inset * scale - width), work.Top + Drop * scale, width, tall);
    }

    /// <summary>The list beside the panel, on its left, its top with the panel's; on the right where the left has no room.</summary>
    public static Rect List(Rect panel, Rect work, double scale, double height)
    {
        double width = ListWidth * scale;
        double tall = Math.Min(height * scale, Math.Max(1, work.Bottom - panel.Top - Inset * scale));
        double left = panel.Left - Gap * scale - width;
        if (left < work.Left)
            left = Math.Min(panel.Right + Gap * scale, work.Right - width);
        return new Rect(left, panel.Top, width, tall);
    }
}
