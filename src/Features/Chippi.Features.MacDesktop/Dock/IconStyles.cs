// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Windows.Media;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// The dock's icon styles as a step on an icon's pixels (premultiplied 32-bit BGRA, after <c>IconPixels</c>). Pure, so it's
/// tested on drawn pixels and shot over Windows' real icons. Dark changes no pixel: its plate is drawn behind the icon.
/// </summary>
public static class IconStyles
{
    /// <summary>How much of an icon's own brightness range Tinted keeps at least, so an icon of one tone still shows its shape's inside.</summary>
    public const double MinContrast = 0.45;

    /// <summary>Clear keeps this much of each color, and this much of the icon's opacity.</summary>
    public const double ClearColor = 0.15, ClearOpacity = 0.8;

    /// <summary>How much of the box an icon fills on a plate (Dark, Clear, Tinted): the plate's edge shows round it.</summary>
    public const double OnPlate = 0.74;

    /// <summary>A #RRGGBB tint, or null when it isn't one.</summary>
    /// <summary>Settings › Dock › Tint's choices: the accent (null), then fixed colors.</summary>
    public static readonly IReadOnlyList<(string Name, string? Hex)> Tints =
    [
        ("Accent", null), ("Blue", "#3B82F6"), ("Purple", "#A779FF"), ("Pink", "#F25C9A"), ("Red", "#F0524F"),
        ("Orange", "#F7953B"), ("Yellow", "#F5C842"), ("Green", "#4CC36A"), ("Graphite", "#9AA0A6"),
    ];

    /// <summary>The choice that is <paramref name="tint"/>; the accent's for any other.</summary>
    public static int TintIndex(string? tint)
    {
        for (int i = 1; i < Tints.Count; i++)
            if (string.Equals(Tints[i].Hex, tint, StringComparison.OrdinalIgnoreCase))
                return i;
        return 0;
    }

    public static Color? ParseTint(string? text)
    {
        if (text is not { Length: 7 } || text[0] != '#' || !uint.TryParse(text.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint rgb))
            return null;
        return Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb);
    }

    public static string FormatTint(Color color) => $"#{color.R:X2}{color.G:X2}{color.B:X2}";

    /// <summary>Whether a style changes the icon's pixels (Clear, Tinted); Default and Dark draw them as they are.</summary>
    public static bool ChangesPixels(DockIconStyle style) => style is DockIconStyle.Clear or DockIconStyle.Tinted;

    /// <summary>The icon in <paramref name="style"/>, in place.</summary>
    public static void Apply(Span<byte> bgra, DockIconStyle style, Color tint)
    {
        switch (style)
        {
            case DockIconStyle.Clear:
                Clear(bgra);
                break;
            case DockIconStyle.Tinted:
                Tinted(bgra, tint);
                break;
        }
    }

    private static double Luma(double r, double g, double b) => 0.2126 * r + 0.7152 * g + 0.0722 * b;

    /// <summary>Mostly desaturated and partly see-through.</summary>
    private static void Clear(Span<byte> bgra)
    {
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            double b = bgra[i], g = bgra[i + 1], r = bgra[i + 2], a = bgra[i + 3];
            if (a == 0)
                continue;
            double y = Luma(r, g, b); // premultiplied, so the gray stays under the alpha
            bgra[i] = Byte((y + (b - y) * ClearColor) * ClearOpacity);
            bgra[i + 1] = Byte((y + (g - y) * ClearColor) * ClearOpacity);
            bgra[i + 2] = Byte((y + (r - y) * ClearColor) * ClearOpacity);
            bgra[i + 3] = Byte(a * ClearOpacity);
        }
    }

    /// <summary>
    /// Each pixel's brightness, stretched over the icon's own range (at least <see cref="MinContrast"/>), mapped onto a ramp
    /// from a dark to a light tint. The shape and its alpha stay; only the colors change.
    /// </summary>
    private static void Tinted(Span<byte> bgra, Color tint)
    {
        var (lo, hi) = Range(bgra);
        var dark = (R: tint.R * 0.32, G: tint.G * 0.32, B: tint.B * 0.32);
        var light = (R: tint.R + (255 - tint.R) * 0.75, G: tint.G + (255 - tint.G) * 0.75, B: tint.B + (255 - tint.B) * 0.75);
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            if (a == 0)
                continue;
            double unit = 255.0 / a;
            double y = Luma(bgra[i + 2] * unit, bgra[i + 1] * unit, bgra[i] * unit) / 255;
            double t = Math.Clamp((y - lo) / (hi - lo), 0, 1);
            double keep = a / 255.0;
            bgra[i] = Byte((dark.B + (light.B - dark.B) * t) * keep);
            bgra[i + 1] = Byte((dark.G + (light.G - dark.G) * t) * keep);
            bgra[i + 2] = Byte((dark.R + (light.R - dark.R) * t) * keep);
        }
    }

    /// <summary>
    /// The icon's brightness range: from its 5th to its 95th percentile over pixels that mostly show, widened about its middle
    /// to <see cref="MinContrast"/> and kept within 0 to 1.
    /// </summary>
    internal static (double Lo, double Hi) Range(ReadOnlySpan<byte> bgra)
    {
        var counts = new int[256];
        int total = 0;
        for (int i = 0; i + 3 < bgra.Length; i += 4)
        {
            int a = bgra[i + 3];
            if (a < 128)
                continue;
            double unit = 255.0 / a;
            counts[Math.Clamp((int)Math.Round(Luma(bgra[i + 2] * unit, bgra[i + 1] * unit, bgra[i] * unit)), 0, 255)]++;
            total++;
        }
        if (total == 0)
            return (0.5 - MinContrast / 2, 0.5 + MinContrast / 2);
        double lo = Percentile(counts, total, 0.05) / 255.0, hi = Percentile(counts, total, 0.95) / 255.0;
        if (hi - lo < MinContrast)
        {
            double middle = (lo + hi) / 2;
            lo = Math.Clamp(middle - MinContrast / 2, 0, 1 - MinContrast);
            hi = lo + MinContrast;
        }
        return (lo, hi);
    }

    private static int Percentile(int[] counts, int total, double at)
    {
        int want = (int)Math.Ceiling(total * at), seen = 0;
        for (int v = 0; v < counts.Length; v++)
        {
            seen += counts[v];
            if (seen >= want && seen > 0)
                return v;
        }
        return 255;
    }

    private static byte Byte(double value) => (byte)Math.Clamp(Math.Round(value), 0, 255);
}
