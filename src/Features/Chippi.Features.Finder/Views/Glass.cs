// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace Chippi.Features.Finder.Views;

/// <summary>
/// Windows' own acrylic behind a Finder window (<c>DWMWA_SYSTEMBACKDROP_TYPE</c>), seen where the window draws nothing:
/// the sidebar's tint sits on it. Off when transparency effects are off; the sidebar is then solid.
/// </summary>
internal static class Glass
{
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWA_SYSTEMBACKDROP_TYPE = 38;
    private const int DWMWCP_ROUND = 2, DWMSBT_TRANSIENTWINDOW = 3;

    /// <summary>Whether Windows' transparency effects are on (Settings › Personalization › Colors).</summary>
    public static bool On
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
    }

    /// <summary>Round corners and the theme's frame; with <paramref name="glass"/> the acrylic too. False when refused.</summary>
    public static bool Apply(nint window, bool light, bool glass)
    {
        int corner = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(window, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        int dark = light ? 0 : 1;
        _ = DwmSetWindowAttribute(window, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
        if (!glass)
            return false;
        var margins = new Margins { Left = -1, Right = -1, Top = -1, Bottom = -1 };
        _ = DwmExtendFrameIntoClientArea(window, ref margins);
        int backdrop = DWMSBT_TRANSIENTWINDOW;
        return DwmSetWindowAttribute(window, DWMWA_SYSTEMBACKDROP_TYPE, ref backdrop, sizeof(int)) == 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Margins { public int Left, Right, Top, Bottom; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmExtendFrameIntoClientArea(nint window, ref Margins margins);
}
