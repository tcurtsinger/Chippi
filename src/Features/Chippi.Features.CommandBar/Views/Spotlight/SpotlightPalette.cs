// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Media;

namespace Chippi.Features.CommandBar.Views.Spotlight;

/// <summary>
/// Spotlight's brushes: the macOS shell's glass (Control Center's), lighter over Windows' acrylic, denser when transparency
/// effects are off. It doesn't use the island's theme resources, so its offscreen shots draw as the window does.
/// </summary>
internal sealed class SpotlightPalette
{
    public bool Light { get; }
    public bool Blurred { get; }
    public Brush Glass { get; }
    public Brush Edge { get; }
    public Brush Ink { get; }
    public Brush Ink2 { get; }
    public Brush Faint { get; }
    public Brush Line { get; }
    public Brush Chip { get; }
    public Brush Key { get; }
    public Brush Button { get; }
    public Brush Accent { get; }
    public Brush OnAccent { get; }
    public Brush Caret { get; }
    public Brush Tint { get; }

    public SpotlightPalette(bool light, bool blurred)
    {
        Light = light;
        Blurred = blurred;
        byte glass = blurred ? (light ? (byte)0xBC : (byte)0xA0) : (byte)0xF4;
        Glass = Frozen(light ? Color.FromArgb(glass, 0xF6, 0xF6, 0xF8) : Color.FromArgb(glass, 0x1E, 0x1E, 0x26));
        Edge = Frozen(light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF));
        Ink = Frozen(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        Ink2 = Frozen(light ? Color.FromRgb(0x5D, 0x5D, 0x5D) : Color.FromRgb(0xB4, 0xB4, 0xBC));
        Faint = Frozen(light ? Color.FromRgb(0x8A, 0x8A, 0x8A) : Color.FromRgb(0x8C, 0x8C, 0x96));
        Line = Frozen(light ? Color.FromArgb(0x14, 0, 0, 0) : Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        Chip = Frozen(light ? Color.FromArgb(0x0D, 0, 0, 0) : Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF));
        Key = Frozen(light ? Color.FromArgb(0x12, 0, 0, 0) : Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
        Button = Frozen(light ? Color.FromArgb(0x0F, 0, 0, 0) : Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        Tint = Frozen(light ? Color.FromArgb(0x24, 0x8F, 0x5C, 0xFF) : Color.FromArgb(0x33, 0xB7, 0x8F, 0xFF));
        var accent = light
            ? new LinearGradientBrush(Color.FromRgb(0x8F, 0x5C, 0xFF), Color.FromRgb(0x5B, 0x86, 0xFF), new Point(0, 0), new Point(1, 1))
            : new LinearGradientBrush(Color.FromRgb(0xB7, 0x8F, 0xFF), Color.FromRgb(0x82, 0xAE, 0xFF), new Point(0, 0), new Point(1, 1));
        accent.Freeze();
        Accent = accent;
        OnAccent = Frozen(light ? Colors.White : Color.FromRgb(0x17, 0x0F, 0x2E));
        Caret = Frozen(light ? Color.FromRgb(0x7A, 0x4D, 0xF0) : Color.FromRgb(0xB7, 0x8F, 0xFF));
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
