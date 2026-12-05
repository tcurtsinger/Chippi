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

    public const string KeyPrefix = "chippi:";

    public static IReadOnlyList<BundledApp> All { get; } = [new("Activity Monitor", ActivityMonitorFeature, ActivityMonitorCommand)];

    /// <summary>Launchpad's entries for the apps whose feature runs now.</summary>
    public static IReadOnlyList<LaunchpadApp> Running(Func<string, bool> running) =>
        [.. All.Where(a => running(a.Feature)).Select(a => new LaunchpadApp(a.Name, KeyPrefix + a.Feature) { Command = a.Command })];

    /// <summary>A Chippi app's icon, drawn at <paramref name="pixels"/>; null for any other app.</summary>
    public static BitmapSource? Icon(LaunchpadApp app, int pixels)
    {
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
}
