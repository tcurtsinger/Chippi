// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>
/// Where Mission Control draws each window, pure. Every window keeps roughly its own place on the display and its size
/// relative to the others: the display is scaled into the free area, the windows are nudged apart until none overlap
/// (each with room under it for its icon and title), and the whole set is scaled to fill the area as far as the largest
/// window's real size. A set the nudging can't settle falls back to a grid in reading order.
/// </summary>
internal static class MissionLayout
{
    /// <summary>The room under each picture for the app's icon and the title, and the space kept between windows (DIPs).</summary>
    public const double Label = 44, Gap = 24;

    /// <summary>The smallest a picture is drawn, on its longer side.</summary>
    public const double Smallest = 72;

    private const int Rounds = 8, Pushes = 300;

    /// <param name="windows">Each window's frame on the display, in DIPs from the display's top-left.</param>
    /// <param name="display">The display's size in DIPs.</param>
    /// <param name="area">Where the pictures may go (labels included), in the same DIPs.</param>
    /// <returns>Each window's picture, in the order given.</returns>
    public static IReadOnlyList<Rect> Place(IReadOnlyList<Rect> windows, Size display, Rect area)
    {
        int n = windows.Count;
        if (n == 0 || area.Width <= 0 || area.Height <= 0 || display.Width <= 0 || display.Height <= 0)
            return [];
        // The display into the area, whole: places and sizes as they are, smaller.
        double fit = Math.Min(area.Width / display.Width, area.Height / display.Height);
        double offsetX = area.X + (area.Width - display.Width * fit) / 2, offsetY = area.Y + (area.Height - display.Height * fit) / 2;
        var rects = new Rect[n];
        var real = new Size[n];
        for (int i = 0; i < n; i++)
        {
            var w = OnDisplay(windows[i], display);
            real[i] = new Size(w.Width, w.Height);
            rects[i] = new Rect(offsetX + w.X * fit, offsetY + w.Y * fit, w.Width * fit, w.Height * fit);
        }
        for (int round = 0; round < Rounds; round++)
        {
            Separate(rects);
            Fill(rects, real, area);
            if (!Overlaps(rects) && Inside(rects, area))
                return rects;
        }
        return Grid(windows, area);
    }

    /// <summary>The picture's box with its label under it and half the gap around: two windows' boxes never touch.</summary>
    internal static Rect Box(Rect picture) =>
        new(picture.X - Gap / 2, picture.Y - Gap / 2, picture.Width + Gap, picture.Height + Label + Gap);

    /// <summary>A window partly off its display counts as the part on it; one wholly off sits at the nearest edge, its size kept.</summary>
    private static Rect OnDisplay(Rect window, Size display)
    {
        double width = Math.Clamp(window.Width, 1, display.Width), height = Math.Clamp(window.Height, 1, display.Height);
        double x = Math.Clamp(window.X, 0, display.Width - width), y = Math.Clamp(window.Y, 0, display.Height - height);
        return new Rect(x, y, width, height);
    }

    /// <summary>Pushes overlapping boxes apart along the shorter overlap, half each, until none overlap or the pushes run out.</summary>
    private static void Separate(Rect[] rects)
    {
        for (int pass = 0; pass < Pushes; pass++)
        {
            bool moved = false;
            for (int i = 0; i < rects.Length; i++)
                for (int j = i + 1; j < rects.Length; j++)
                {
                    var a = Box(rects[i]);
                    var b = Box(rects[j]);
                    double dx = Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left);
                    double dy = Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top);
                    if (dx <= 0 || dy <= 0)
                        continue;
                    moved = true;
                    double ax = a.X + a.Width / 2, bx = b.X + b.Width / 2, ay = a.Y + a.Height / 2, by = b.Y + b.Height / 2;
                    if (dx < dy)
                    {
                        double sign = ax < bx || (ax == bx && i < j) ? -1 : 1;
                        rects[i].X += sign * (dx / 2 + 0.5);
                        rects[j].X -= sign * (dx / 2 + 0.5);
                    }
                    else
                    {
                        double sign = ay < by || (ay == by && i < j) ? -1 : 1;
                        rects[i].Y += sign * (dy / 2 + 0.5);
                        rects[j].Y -= sign * (dy / 2 + 0.5);
                    }
                }
            if (!moved)
                return;
        }
    }

    /// <summary>
    /// Scales the set about its middle to fill the area (never past the largest window's real size) and centres it there.
    /// The labels and gaps don't scale, so a set made smaller may need separating again.
    /// </summary>
    private static void Fill(Rect[] rects, Size[] real, Rect area)
    {
        var bounds = Rect.Empty;
        foreach (var r in rects)
            bounds.Union(new Rect(r.X, r.Y, r.Width, r.Height + Label));
        // Room for the gap at the area's edges too, and the labels, which keep their size.
        double roomW = Math.Max(1, area.Width - Gap), roomH = Math.Max(1, area.Height - Gap);
        double scale = Math.Min(roomW / Math.Max(1, bounds.Width), roomH / Math.Max(1, bounds.Height));
        double grow = double.MaxValue;
        for (int i = 0; i < rects.Length; i++)
            grow = Math.Min(grow, real[i].Width / Math.Max(1e-9, rects[i].Width));
        scale = Math.Min(scale, Math.Max(grow, 0));
        double middleX = bounds.X + bounds.Width / 2, middleY = bounds.Y + bounds.Height / 2;
        double toX = area.X + area.Width / 2, toY = area.Y + area.Height / 2;
        for (int i = 0; i < rects.Length; i++)
        {
            var r = rects[i];
            double width = r.Width * scale, height = r.Height * scale;
            double longer = Math.Max(width, height);
            if (longer < Smallest && longer > 0)
            {
                double up = Smallest / longer;
                width *= up;
                height *= up;
            }
            double centerX = toX + (r.X + r.Width / 2 - middleX) * scale;
            // The label stays under the picture: scale its top-left corner and keep the picture's box centred as it was.
            double centerY = toY + (r.Y + (r.Height + Label) / 2 - middleY) * scale;
            rects[i] = new Rect(centerX - width / 2, centerY - (height + Label) / 2, width, height);
        }
    }

    internal static bool Overlaps(IReadOnlyList<Rect> rects)
    {
        for (int i = 0; i < rects.Count; i++)
            for (int j = i + 1; j < rects.Count; j++)
            {
                var a = Box(rects[i]);
                var b = Box(rects[j]);
                if (Math.Min(a.Right, b.Right) - Math.Max(a.Left, b.Left) > 0.01 && Math.Min(a.Bottom, b.Bottom) - Math.Max(a.Top, b.Top) > 0.01)
                    return true;
            }
        return false;
    }

    internal static bool Inside(IReadOnlyList<Rect> rects, Rect area)
    {
        foreach (var r in rects)
            if (r.Left < area.Left - 0.5 || r.Top < area.Top - 0.5 || r.Right > area.Right + 0.5 || r.Bottom + Label > area.Bottom + 0.5)
                return false;
        return true;
    }

    /// <summary>The fallback: a grid in reading order (by each window's top, then its left), each picture fitted to its cell.</summary>
    internal static IReadOnlyList<Rect> Grid(IReadOnlyList<Rect> windows, Rect area)
    {
        int n = windows.Count;
        int columns = 1;
        while (columns * columns * area.Height / Math.Max(1, area.Width) < n)
            columns++;
        columns = Math.Min(columns, n);
        int rows = (n + columns - 1) / columns;
        double cellW = area.Width / columns, cellH = area.Height / rows;
        // Top to bottom by middle, each row's share left to right.
        var order = Enumerable.Range(0, n).OrderBy(i => windows[i].Y + windows[i].Height / 2).ThenBy(i => windows[i].X)
            .Chunk(columns).SelectMany(row => row.OrderBy(i => windows[i].X + windows[i].Width / 2)).ToArray();
        var result = new Rect[n];
        for (int k = 0; k < n; k++)
        {
            int i = order[k];
            int row = k / columns, column = k % columns;
            double roomW = Math.Max(1, cellW - Gap), roomH = Math.Max(1, cellH - Gap - Label);
            double w = Math.Max(1, windows[i].Width), h = Math.Max(1, windows[i].Height);
            double scale = Math.Min(1, Math.Min(roomW / w, roomH / h));
            double width = w * scale, height = h * scale;
            double x = area.X + column * cellW + (cellW - width) / 2, y = area.Y + row * cellH + (cellH - height - Label) / 2;
            result[i] = new Rect(x, y, width, height);
        }
        return result;
    }

    /// <summary>
    /// The arrow keys: the nearest picture whose middle lies that way from <paramref name="from"/>'s, counting distance
    /// across the way twice. <paramref name="from"/> -1 picks the first. Stays when nothing lies that way.
    /// </summary>
    public static int Next(IReadOnlyList<Rect> rects, int from, int dx, int dy)
    {
        if (rects.Count == 0)
            return -1;
        if (from < 0 || from >= rects.Count)
            return 0;
        var here = Middle(rects[from]);
        int best = from;
        double bestScore = double.MaxValue;
        for (int i = 0; i < rects.Count; i++)
        {
            if (i == from)
                continue;
            var there = Middle(rects[i]);
            double along = (there.X - here.X) * dx + (there.Y - here.Y) * dy;
            if (along <= 1)
                continue;
            double across = Math.Abs((there.X - here.X) * dy) + Math.Abs((there.Y - here.Y) * dx);
            double score = along + 2 * across;
            if (score < bestScore)
            {
                bestScore = score;
                best = i;
            }
        }
        return best;
    }

    private static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
}
