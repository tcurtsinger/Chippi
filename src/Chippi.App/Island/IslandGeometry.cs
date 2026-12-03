// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using Chippi.Core.Modules;

namespace Chippi.App.Island;

/// <summary>
/// Where the widget and its panel go (DESIGN.md §5), in a monitor's physical pixels. Pure arithmetic,
/// so the rules are unit-tested: the puck sits anywhere inside the work area, its place saved as
/// fractions of the room it has there (so a resolution change doesn't move it off screen); the bar
/// grows from it toward the work area's middle; and the panel grows out of the widget's outer corner,
/// kept 8px inside.
/// </summary>
public static class IslandGeometry
{
    /// <summary>The puck's diameter in DIPs, and the bar's height.</summary>
    public const double Puck = 50;

    /// <summary>The bar's width in DIPs, the same whatever it shows (Travis, 2026-10-30).</summary>
    public const double BarWidth = 256;

    /// <summary>Where the puck starts: this far (DIPs) in from the work area's bottom-right corner.</summary>
    public const double CornerInset = 24;

    /// <summary>The open panel stays this far (DIPs) inside the work area.</summary>
    public const double Gap = 8;

    /// <summary>
    /// The puck's rectangle for a saved place: <paramref name="x"/> and <paramref name="y"/> are 0–1
    /// across the room the puck has in the work area (0 is flush left or top). Null, or a bad value,
    /// is the start: 24 in from the bottom-right corner.
    /// </summary>
    public static Rect PuckRect(double? x, double? y, Rect work, double scale)
    {
        double size = Puck * scale;
        if (x is not { } fx || y is not { } fy || !double.IsFinite(fx) || !double.IsFinite(fy))
            return Start(work, scale);
        double roomX = Math.Max(0, work.Width - size), roomY = Math.Max(0, work.Height - size);
        return new Rect(work.Left + Math.Clamp(fx, 0, 1) * roomX, work.Top + Math.Clamp(fy, 0, 1) * roomY, size, size);
    }

    /// <summary>The puck where it starts: 24 in from the work area's bottom-right corner.</summary>
    public static Rect Start(Rect work, double scale)
    {
        double size = Puck * scale, inset = CornerInset * scale;
        return Inside(new Rect(work.Right - inset - size, work.Bottom - inset - size, size, size), work);
    }

    /// <summary>The fractions to save for a puck at <paramref name="puck"/> (inside the work area).</summary>
    public static (double X, double Y) Fractions(Rect puck, Rect work)
    {
        double roomX = work.Width - puck.Width, roomY = work.Height - puck.Height;
        return (roomX <= 0 ? 0 : Math.Clamp((puck.Left - work.Left) / roomX, 0, 1),
                roomY <= 0 ? 0 : Math.Clamp((puck.Top - work.Top) / roomY, 0, 1));
    }

    /// <summary>The puck moved the least distance that puts all of it inside the work area.</summary>
    public static Rect Inside(Rect puck, Rect work) =>
        new(Math.Clamp(puck.Left, work.Left, Math.Max(work.Left, work.Right - puck.Width)),
            Math.Clamp(puck.Top, work.Top, Math.Max(work.Top, work.Bottom - puck.Height)), puck.Width, puck.Height);

    /// <summary>Whether the bar and the panel grow left from the puck: it sits right of the work area's middle.</summary>
    public static bool OpensLeft(Rect puck, Rect work) => puck.Left + puck.Width / 2 > work.Left + work.Width / 2;

    /// <summary>Whether the panel grows up from the puck: it sits below the work area's middle.</summary>
    public static bool OpensUp(Rect puck, Rect work) => puck.Top + puck.Height / 2 > work.Top + work.Height / 2;

    /// <summary>The bar: the puck stretched to <see cref="BarWidth"/> toward the middle, its outer end where the puck's is.</summary>
    public static Rect BarRect(Rect puck, bool opensLeft, double scale)
    {
        return WidgetRect(puck, opensLeft, BarWidth * scale);
    }

    internal static Rect WidgetRect(Rect puck, bool opensLeft, double width) =>
        new(opensLeft ? puck.Right - width : puck.Left, puck.Top, width, puck.Height);

    /// <summary>The pet stays under the same point of the hand across side and DPI changes.</summary>
    internal static Rect HeldPuck(Point pointer, Vector grip, double scale) =>
        new(pointer - grip * scale, new Size(Puck * scale, Puck * scale));

    /// <summary>The 50-DIP square at the outer end of a widget, including a partially unfolded one.</summary>
    internal static Rect PuckEnd(Rect widget, bool opensLeft) =>
        new(opensLeft ? widget.Right - widget.Height : widget.Left, widget.Top, widget.Height, widget.Height);

    /// <summary>Keep the pet and its inward-facing status tab inside the work area.</summary>
    internal static (Rect Bounds, bool OpensLeft) LandWidget(Rect puck, Rect work, double width)
    {
        var anchor = Inside(puck, work);
        bool left = OpensLeft(anchor, work);
        return (Inside(WidgetRect(anchor, left, width), work), left);
    }

    /// <summary>The full page or shorter tool gallery, on the same corner and at the same scale.</summary>
    public static Rect PanelRect(Rect puck, Rect work, double scale, double height = IslandPage.Height)
    {
        double inset = Gap * scale;
        double fit = Math.Min(scale, Math.Min(
            Math.Max(1, work.Width - 2 * inset) / IslandPage.Width,
            Math.Max(1, work.Height - 2 * inset) / IslandPage.Height));
        var size = new Size(IslandPage.Width * fit, height * fit);
        return new Rect(PanelOrigin(puck, size, work, scale), size);
    }

    /// <summary>How far below a display's menu bar the spot's panel hangs, in DIPs.</summary>
    public const double SpotDrop = 4;

    /// <summary>
    /// The panel in the Mac-style desktop's one spot (docs/mac-style/brief.md, The spot): under the right end of a
    /// display's menu bar, <see cref="SpotDrop"/> below it and 8 in from the right; fitted to the room under the bar.
    /// <paramref name="work"/> starts under the bar, which reserves its strip.
    /// </summary>
    public static Rect SpotPanelRect(Rect work, double scale, double height = IslandPage.Height)
    {
        double inset = Gap * scale, drop = SpotDrop * scale;
        double fit = Math.Min(scale, Math.Min(
            Math.Max(1, work.Width - 2 * inset) / IslandPage.Width,
            Math.Max(1, work.Height - drop - inset) / IslandPage.Height));
        var size = new Size(IslandPage.Width * fit, height * fit);
        return new Rect(new Point(Math.Max(work.Left + inset, work.Right - inset - size.Width), work.Top + drop), size);
    }

    // ----- The macOS shell's notch (Shared/island-notch-brief.md; Designs/macos-island/a-notch.html) -----

    /// <summary>The open notch's width, its band's height and its body's insets (left, top, right, bottom), in DIPs.</summary>
    public const double NotchWidth = 420, NotchBand = 30, NotchRail = 30, NotchRailGap = 8;
    public static readonly Thickness NotchBody = new(6, 2, 10, 10);

    /// <summary>The width a page's content gets in the open notch: 366.</summary>
    public const double NotchContentWidth = NotchWidth - 6 - NotchRail - NotchRailGap - 10;

    /// <summary>
    /// The open notch: <see cref="NotchWidth"/> wide, centered on the display and flush with its top, over the menu bar;
    /// as tall as the band, a page of <paramref name="contentHeight"/> DIPs and the body's insets. Fitted to the display.
    /// <paramref name="monitor"/> is the display's bounds, in physical pixels.
    /// </summary>
    public static Rect NotchPanelRect(Rect monitor, double scale, double contentHeight)
    {
        double height = NotchBand + NotchBody.Top + contentHeight + NotchBody.Bottom;
        double fit = Math.Min(scale, Math.Min(Math.Max(1, monitor.Width - 2 * Gap * scale) / NotchWidth, Math.Max(1, monitor.Height - Gap * scale) / height));
        var size = new Size(NotchWidth * fit, height * fit);
        return new Rect(new Point(Math.Round(monitor.Left + (monitor.Width - size.Width) / 2), monitor.Top), size);
    }

    /// <summary>
    /// Whether a press at <paramref name="physical"/> closes the open notch: a left press on the notch at rest, which the open
    /// notch covers, as a press there opened it. Not while Peek holds it. <paramref name="notch"/> is the notch at rest, in
    /// physical pixels, or null when none shows.
    /// </summary>
    public static bool PressClosesNotch(Point physical, bool left, bool peeking, bool atNotch, Rect? notch) =>
        left && !peeking && atNotch && notch is { } rest && rest.Contains(physical);

    /// <summary>Where a page's content sits in the open notch, in DIPs from its top-left: right of the rail, under the band.</summary>
    public static Rect NotchContent(double contentHeight) =>
        new(NotchBody.Left + NotchRail + NotchRailGap, NotchBand + NotchBody.Top, NotchContentWidth, contentHeight);

    /// <summary>What the spot's panel unrolls from and rolls back into: its own top edge, a DIP tall.</summary>
    public static Rect SpotSource(Rect work, double scale)
    {
        var panel = SpotPanelRect(work, scale);
        return new Rect(panel.X, panel.Y, panel.Width, Math.Max(1, scale));
    }

    /// <summary>The spot's top right corner: the home's Chippi sits on that side of the footer, by the bar's icons.</summary>
    public static Rect SpotCorner(Rect work, double scale)
    {
        var panel = SpotPanelRect(work, scale);
        return new Rect(panel.Right - 1, panel.Y, 1, 1);
    }

    /// <summary>
    /// The open panel's top-left: the widget becomes the panel, so the panel's corner is the puck's
    /// outer corner (a bottom-right puck shares its right and bottom edges with the panel, and the bar,
    /// which grows from the puck, shares them too), then kept 8px inside the work area.
    /// </summary>
    public static Point PanelOrigin(Rect puck, Size panel, Rect work, double scale)
    {
        double gap = Gap * scale;
        double x = OpensLeft(puck, work) ? puck.Right - panel.Width : puck.Left;
        double y = OpensUp(puck, work) ? puck.Bottom - panel.Height : puck.Top;
        x = Math.Clamp(x, work.Left + gap, Math.Max(work.Left + gap, work.Right - gap - panel.Width));
        y = Math.Clamp(y, work.Top + gap, Math.Max(work.Top + gap, work.Bottom - gap - panel.Height));
        return new Point(x, y);
    }
}
