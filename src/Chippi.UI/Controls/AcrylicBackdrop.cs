// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Media;

namespace Chippi.UI.Controls;

/// <summary>
/// Windows' acrylic under a layered window, as the dock's glass does it (the dock keeps its own copy): WPF can't blur behind
/// a layered window, so a plain popup the glass's size and rounded shape sits just under it with the acrylic in it, and the
/// window's tint is drawn over that. Click-through, never activated, never in Alt+Tab. Null with transparency effects off,
/// or where Windows refuses the acrylic: the window then draws a denser tint. Spotlight's, and Launchpad's next.
/// </summary>
public sealed class AcrylicBackdrop : IDisposable
{
    private readonly HwndSource _source;
    private (int Left, int Top, int Width, int Height) _bounds;
    private double _corner = -1;
    private bool _shown;

    private AcrylicBackdrop(HwndSource source) => _source = source;

    public nint Handle => _source.Handle;

    /// <summary>A backdrop, or null when transparency effects are off or the acrylic is refused.</summary>
    public static AcrylicBackdrop? Create(bool light, string name = "Chippi glass")
    {
        if (!TransparencyOn())
            return null;
        var source = new HwndSource(new HwndSourceParameters(name)
        {
            WindowStyle = unchecked((int)0x80000000), // WS_POPUP
            ExtendedWindowStyle = 0x80 | 0x08000000 | 0x20 | 0x8, // WS_EX_TOOLWINDOW | NOACTIVATE | TRANSPARENT | TOPMOST
            Width = 1,
            Height = 1,
        });
        if (source.CompositionTarget is { } target)
            target.BackgroundColor = Colors.Transparent;
        int corner = 1; // DWMWCP_DONOTROUND: the region gives the glass's own corners
        _ = DwmSetWindowAttribute(source.Handle, 33, ref corner, sizeof(int));
        int none = unchecked((int)0xFFFFFFFE); // DWMWA_COLOR_NONE: no system border
        _ = DwmSetWindowAttribute(source.Handle, 34, ref none, sizeof(int));
        var backdrop = new AcrylicBackdrop(source);
        if (!backdrop.SetTint(light))
        {
            source.Dispose();
            return null;
        }
        return backdrop;
    }

    /// <summary>Windows' acrylic with a faint tint of the theme's glass under it.</summary>
    public bool SetTint(bool light)
    {
        var policy = new AccentPolicy
        {
            AccentState = 4, // ACCENT_ENABLE_ACRYLICBLURBEHIND
            GradientColor = light ? 0x30F8F6F6u : 0x302E2828u, // ABGR
        };
        int size = Marshal.SizeOf<AccentPolicy>();
        nint data = Marshal.AllocHGlobal(size);
        try
        {
            Marshal.StructureToPtr(policy, data, false);
            var attribute = new CompositionAttributeData { Attribute = 19 /* WCA_ACCENT_POLICY */, Data = data, Size = size };
            return SetWindowCompositionAttribute(_source.Handle, ref attribute);
        }
        finally
        {
            Marshal.FreeHGlobal(data);
        }
    }

    /// <summary>
    /// Puts the backdrop on <paramref name="bounds"/> (physical pixels) with <paramref name="corner"/> pixel corners, just
    /// under <paramref name="above"/>. An empty rectangle hides it. With <paramref name="show"/> false a hidden backdrop is only
    /// moved and shaped, for <see cref="Reveal"/> to show with its window: it never shows a frame before the window it sits under.
    /// </summary>
    public void Place(nint above, System.Windows.Rect bounds, double corner, bool show = true)
    {
        if (bounds.IsEmpty || bounds.Width < 2 || bounds.Height < 2)
        {
            Hide();
            return;
        }
        int left = (int)Math.Round(bounds.Left), top = (int)Math.Round(bounds.Top);
        int width = (int)Math.Round(bounds.Right) - left, height = (int)Math.Round(bounds.Bottom) - top;
        bool resized = width != _bounds.Width || height != _bounds.Height || corner != _corner;
        if (_shown && !resized && left == _bounds.Left && top == _bounds.Top)
            return;
        _bounds = (left, top, width, height);
        _corner = corner;
        // The rounded shape first, so the backdrop never shows a square frame.
        if (resized)
        {
            int d = (int)Math.Round(corner * 2);
            _ = SetWindowRgn(_source.Handle, CreateRoundRectRgn(0, 0, width + 1, height + 1, d, d), _shown);
        }
        bool visible = _shown || show;
        SetWindowPos(_source.Handle, above, left, top, width, height, 0x0010 | 0x0200 | (visible ? 0x0040u : 0)); // NOACTIVATE | NOOWNERZORDER | SHOWWINDOW
        _shown = visible;
    }

    /// <summary>Shows a backdrop placed with show false, once its window shows; nothing when it was never placed or already shows.</summary>
    public void Reveal()
    {
        if (_shown || _bounds.Width < 2)
            return;
        _shown = true;
        ShowWindow(_source.Handle, 4); // SW_SHOWNOACTIVATE
    }

    public void Hide()
    {
        if (!_shown)
            return;
        _shown = false;
        ShowWindow(_source.Handle, 0); // SW_HIDE
    }

    public void Dispose() => _source.Dispose();

    /// <summary>Settings › Personalization › Colors › Transparency effects.</summary>
    public static bool TransparencyOn()
    {
        try
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
            return key?.GetValue("EnableTransparency") is not int value || value != 0;
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            return true;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct AccentPolicy
    {
        public int AccentState;
        public int AccentFlags;
        public uint GradientColor;
        public int AnimationId;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct CompositionAttributeData
    {
        public int Attribute;
        public nint Data;
        public int Size;
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowCompositionAttribute(nint window, ref CompositionAttributeData data);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(nint window, nint after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShowWindow(nint window, int command);

    [DllImport("user32.dll")] private static extern int SetWindowRgn(nint window, nint region, [MarshalAs(UnmanagedType.Bool)] bool redraw);
    [DllImport("gdi32.dll")] private static extern nint CreateRoundRectRgn(int left, int top, int right, int bottom, int width, int height);
    [DllImport("dwmapi.dll")] private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
