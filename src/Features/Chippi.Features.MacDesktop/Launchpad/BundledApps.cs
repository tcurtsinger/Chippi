// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Chippi.Features.MacDesktop.Launchpad;

/// <summary>One of Chippi's own apps: its name, the feature that runs it and the command that opens it.</summary>
public sealed record BundledApp(string Name, string Feature, string Command);

/// <summary>
/// Chippi's own apps, shown in Launchpad while their feature runs, with an icon Chippi draws. Their features aren't ones this project
/// references: <c>MenuBarItemKeysTests</c> holds these keys against theirs.
/// </summary>
public static class BundledApps
{
    /// <summary>Activity Monitor's feature and command (<c>ActivityMonitorModule.Id</c>, <c>ActivityMonitorModule.OpenCommand</c>).</summary>
    public const string ActivityMonitorFeature = "activity-monitor", ActivityMonitorCommand = "activity-monitor/open";

    /// <summary>Notes' feature and command (<c>NotesModule.Id</c>, <c>NotesModule.OpenCommand</c>).</summary>
    public const string NotesFeature = "notes", NotesCommand = "notes/open";

    /// <summary>Calculator's feature and command (<c>CalculatorModule.Id</c>, <c>CalculatorModule.OpenCommand</c>).</summary>
    public const string CalculatorFeature = "calculator", CalculatorCommand = "calculator/open";

    /// <summary>Clock's feature and command (<c>ClockModule.Id</c>, <c>ClockModule.OpenCommand</c>).</summary>
    public const string ClockFeature = "clock", ClockCommand = "clock/open";

    public const string KeyPrefix = "chippi:";

    public static IReadOnlyList<BundledApp> All { get; } =
    [
        new("Activity Monitor", ActivityMonitorFeature, ActivityMonitorCommand),
        new("Notes", NotesFeature, NotesCommand),
        new("Calculator", CalculatorFeature, CalculatorCommand),
        new("Clock", ClockFeature, ClockCommand),
    ];

    /// <summary>Launchpad's entries for the apps whose feature runs now.</summary>
    public static IReadOnlyList<LaunchpadApp> Running(Func<string, bool> running) =>
        [.. All.Where(a => running(a.Feature)).Select(a => new LaunchpadApp(a.Name, KeyPrefix + a.Feature) { Command = a.Command })];

    /// <summary>A Chippi app's icon, drawn at <paramref name="pixels"/>; null for any other app.</summary>
    public static BitmapSource? Icon(LaunchpadApp app, int pixels)
    {
        if (app.Command == NotesCommand)
            return NotesIcon(pixels);
        if (app.Command == CalculatorCommand)
            return CalculatorIcon(pixels);
        if (app.Command == ClockCommand)
            return ClockIcon(pixels);
        if (app.Command != ActivityMonitorCommand)
            return null;
        double s = pixels;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var tile = new RectangleGeometry(new Rect(s * 0.06, s * 0.06, s * 0.88, s * 0.88), s * 0.2, s * 0.2);
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0x3D, 0x3D, 0x48), Color.FromRgb(0x1C, 0x1C, 0x22), 90), null, tile);
            var screen = new Rect(s * 0.16, s * 0.2, s * 0.68, s * 0.5);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb(0x0E, 0x14, 0x10)), null, screen, s * 0.05, s * 0.05);
            var grid = new Pen(new SolidColorBrush(Color.FromArgb(0x40, 0x4F, 0xE0, 0x7F)), Math.Max(1, s * 0.01));
            for (int i = 1; i < 4; i++)
                dc.DrawLine(grid, new Point(screen.Left, screen.Top + screen.Height * i / 4), new Point(screen.Right, screen.Top + screen.Height * i / 4));
            var pulse = new StreamGeometry();
            using (var g = pulse.Open())
            {
                double[] ys = [0.62, 0.62, 0.3, 0.82, 0.48, 0.58, 0.55, 0.2, 0.7, 0.6, 0.6];
                for (int i = 0; i < ys.Length; i++)
                {
                    var p = new Point(screen.Left + screen.Width * (0.06 + 0.88 * i / (ys.Length - 1)), screen.Top + screen.Height * ys[i]);
                    if (i == 0)
                        g.BeginFigure(p, false, false);
                    else
                        g.LineTo(p, true, true);
                }
            }
            dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromRgb(0x4F, 0xE0, 0x7F)), Math.Max(1.5, s * 0.035)) { LineJoin = PenLineJoin.Round, StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, pulse);
            var base_ = new Rect(s * 0.3, s * 0.76, s * 0.4, s * 0.06);
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF)), null, base_, s * 0.03, s * 0.03);
        }
        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // Calculator: a dark tile with the window's orange operators and a display line, as the mock's keys.
    private static BitmapSource CalculatorIcon(int pixels)
    {
        double s = pixels;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var tile = new RectangleGeometry(new Rect(s * 0.06, s * 0.06, s * 0.88, s * 0.88), s * 0.2, s * 0.2);
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0x4A, 0x4A, 0x52), Color.FromRgb(0x22, 0x22, 0x28), 90), null, tile);
            var digit = new SolidColorBrush(Color.FromRgb(0x6A, 0x6A, 0x72));
            var function = new SolidColorBrush(Color.FromRgb(0xA5, 0xA5, 0xAC));
            var op = new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A));
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromArgb(0xE0, 0xF2, 0xF2, 0xF4)), null, new Rect(s * 0.5, s * 0.2, s * 0.3, s * 0.06), s * 0.03, s * 0.03);
            double key = s * 0.13, gap = s * 0.035, left = s * 0.2, top = s * 0.34;
            for (int r = 0; r < 3; r++)
                for (int c = 0; c < 4; c++)
                {
                    var brush = c == 3 ? op : r == 0 ? function : digit;
                    var center = new Point(left + c * (key + gap) + key / 2, top + r * (key + gap) + key / 2);
                    dc.DrawEllipse(brush, null, center, key / 2, key / 2);
                }
        }
        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // Notes: a lined page on a yellow tile, as the dock's Notes tile.
    private static BitmapSource NotesIcon(int pixels)
    {
        double s = pixels;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var tile = new RectangleGeometry(new Rect(s * 0.06, s * 0.06, s * 0.88, s * 0.88), s * 0.2, s * 0.2);
            dc.DrawGeometry(new LinearGradientBrush(Color.FromRgb(0xFF, 0xD8, 0x5E), Color.FromRgb(0xE8, 0xA8, 0x1C), 90), null, tile);
            var page = new Rect(s * 0.22, s * 0.18, s * 0.56, s * 0.64);
            dc.DrawRoundedRectangle(Brushes.White, null, page, s * 0.05, s * 0.05);
            var line = new Pen(new SolidColorBrush(Color.FromArgb(0x70, 0xB0, 0x80, 0x10)), Math.Max(1, s * 0.022));
            for (int i = 0; i < 5; i++)
            {
                double y = page.Top + page.Height * (0.22 + 0.15 * i);
                dc.DrawLine(line, new Point(page.Left + page.Width * 0.14, y), new Point(page.Right - page.Width * 0.14, y));
            }
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0xE8, 0xA8, 0x1C)), null, new Rect(page.Left, page.Top, page.Width, page.Height * 0.1));
        }
        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // Clock: a white face with black hands and an orange hub on a black tile, as the window's World clock.
    private static BitmapSource ClockIcon(int pixels)
    {
        double s = pixels;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var tile = new RectangleGeometry(new Rect(s * 0.06, s * 0.06, s * 0.88, s * 0.88), s * 0.2, s * 0.2);
            dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(0x14, 0x14, 0x18)), null, tile);
            var center = new Point(s / 2, s / 2);
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xF4, 0xF4, 0xF6)), null, center, s * 0.34, s * 0.34);
            var tick = new Pen(new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1E)), Math.Max(1, s * 0.02));
            for (int i = 0; i < 12; i++)
            {
                double a = i * Math.PI / 6;
                dc.DrawLine(tick, new Point(center.X + Math.Sin(a) * s * 0.27, center.Y - Math.Cos(a) * s * 0.27), new Point(center.X + Math.Sin(a) * s * 0.31, center.Y - Math.Cos(a) * s * 0.31));
            }
            var hand = new Pen(new SolidColorBrush(Color.FromRgb(0x1A, 0x1A, 0x1E)), Math.Max(1.5, s * 0.035)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
            dc.DrawLine(hand, center, new Point(center.X + s * 0.12, center.Y - s * 0.08));
            dc.DrawLine(new Pen(hand.Brush, Math.Max(1, s * 0.022)) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round }, center, new Point(center.X - s * 0.04, center.Y - s * 0.25));
            dc.DrawEllipse(new SolidColorBrush(Color.FromRgb(0xFF, 0x9F, 0x0A)), null, center, s * 0.03, s * 0.03);
        }
        var bitmap = new RenderTargetBitmap(pixels, pixels, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }
}
