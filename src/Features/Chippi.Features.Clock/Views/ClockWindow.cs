// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Chippi.Features.Clock.Engine;
using Chippi.UI.Themes;

namespace Chippi.Features.Clock.Views;

/// <summary>
/// The Clock window: Chippi's own chrome with Windows' minimize, maximize (with Snap layouts) and close, round corners, the app's theme. A
/// view of the module's engine: closing it keeps alarms and timers going. Remembers its place, size and tab.
/// </summary>
internal sealed class ClockWindow : Window
{
    private const int WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCLBUTTONDOWN = 0xA1, WM_NCLBUTTONUP = 0xA2, WM_NCMOUSELEAVE = 0x2A2;
    private const int HTMAXBUTTON = 9;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

    private readonly ClockEngine _engine;
    private readonly Func<ClockSettings> _settings;
    private readonly Action<ClockSettings> _save;
    private ClockView _view = null!;
    private bool _light, _maximizePressed;

    public ClockWindow(ClockEngine engine, Func<ClockSettings> settings, Action<ClockSettings> save)
    {
        _engine = engine;
        _settings = settings;
        _save = save;
        var s = settings();
        Title = "Clock";
        Width = s.Width;
        Height = s.Height;
        MinWidth = 640;
        MinHeight = 460;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        if (s.Left is { } left && s.Top is { } top && OnScreen(left, top, s.Width, s.Height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (s.Maximized)
            WindowState = WindowState.Maximized;
        Build();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(OnHook);
            Frame(handle);
        };
        StateChanged += (_, _) => OnStateChanged();
        Activated += (_, _) => _view.Focus();
        ThemeManager.ThemeChanged += OnTheme;
        OnStateChanged();
    }

    internal ClockView View => _view;

    private void Build()
    {
        _light = ThemeManager.IsLight;
        var palette = ClockPalette.For(_light);
        Background = palette.Window;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
        });
        var tab = _view?.Tab ?? _settings().Tab;
        _view?.Detach(); // a theme change builds it again
        _view = new ClockView(_engine, palette, tab, () => _settings().Cities, cities => _save(_settings() with { Cities = cities }))
        {
            Minimize = () => WindowState = WindowState.Minimized,
            Maximize = () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized,
            Close = Close,
        };
        _view.TabChanged += t => _save(_settings() with { Tab = t });
        _view.ShowMaximized(WindowState == WindowState.Maximized);
        Content = _view;
    }

    /// <summary>Shows a tab (the island's Timer press, Ctrl+1–4).</summary>
    public void ShowTab(ClockTab tab) => _view.ShowTab(tab);


    private void OnTheme(object? sender, EventArgs e)
    {
        if (ThemeManager.IsLight == _light)
            return;
        Build();
        OnStateChanged();
        if (new WindowInteropHelper(this).Handle is var handle and not 0)
            Frame(handle);
    }

    private void Frame(nint handle)
    {
        int corner = DWMWCP_ROUND;
        _ = DwmSetWindowAttribute(handle, DWMWA_WINDOW_CORNER_PREFERENCE, ref corner, sizeof(int));
        int dark = _light ? 0 : 1;
        _ = DwmSetWindowAttribute(handle, DWMWA_USE_IMMERSIVE_DARK_MODE, ref dark, sizeof(int));
    }

    private void OnStateChanged()
    {
        bool maximized = WindowState == WindowState.Maximized;
        // A maximized WindowChrome window overhangs the monitor by its resize frame; pad it back in.
        var frame = SystemParameters.WindowResizeBorderThickness;
        _view.Margin = maximized ? new Thickness(frame.Left + 4, frame.Top + 4, frame.Right + 4, frame.Bottom + 4) : new Thickness(0);
        _view.ShowMaximized(maximized);
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;
        bool maximized = WindowState == WindowState.Maximized;
        var bounds = maximized ? RestoreBounds : new Rect(Left, Top, ActualWidth, ActualHeight);
        if (!bounds.IsEmpty)
            _save(_settings() with { Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height, Maximized = maximized, Tab = _view.Tab });
    }

    protected override void OnClosed(EventArgs e)
    {
        _view.Detach();
        ThemeManager.ThemeChanged -= OnTheme;
        base.OnClosed(e);
    }

    private static bool OnScreen(double left, double top, double width, double height)
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var title = new Rect(left + 40, top, Math.Max(1, width - 80), 40);
        return screen.IntersectsWith(title);
    }

    /// <summary>Snap layouts over Chippi's own maximize button, as Finder's window has them (HTMAXBUTTON).</summary>
    private nint OnHook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        switch (msg)
        {
            case WM_NCHITTEST:
                if (OverMaximize(lParam))
                {
                    _view.MaximizeButton.Lit = true;
                    handled = true;
                    return HTMAXBUTTON;
                }
                _view.MaximizeButton.Lit = _view.MaximizeButton.IsMouseOver;
                break;
            case WM_NCMOUSEMOVE when wParam == HTMAXBUTTON:
                var track = new TrackMouse { Size = (uint)Marshal.SizeOf<TrackMouse>(), Flags = 0x2 | 0x10, Window = hwnd };
                TrackMouseEvent(ref track);
                break;
            case WM_NCLBUTTONDOWN when wParam == HTMAXBUTTON:
                _maximizePressed = true;
                handled = true;
                break;
            case WM_NCLBUTTONUP when wParam == HTMAXBUTTON:
                if (_maximizePressed)
                    _view.Maximize?.Invoke();
                _maximizePressed = false;
                handled = true;
                break;
            case WM_NCMOUSELEAVE:
                _maximizePressed = false;
                _view.MaximizeButton.Lit = false;
                break;
        }
        return 0;
    }

    private bool OverMaximize(nint lParam)
    {
        var button = _view.MaximizeButton;
        if (PresentationSource.FromVisual(button) is null)
            return false;
        var point = button.PointFromScreen(new Point((short)(lParam & 0xFFFF), (short)((lParam >> 16) & 0xFFFF)));
        return point.X >= 0 && point.Y >= 0 && point.X < button.ActualWidth && point.Y < button.ActualHeight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct TrackMouse { public uint Size, Flags; public nint Window; public uint HoverTime; }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TrackMouseEvent(ref TrackMouse track);

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(nint window, int attribute, ref int value, int size);
}
