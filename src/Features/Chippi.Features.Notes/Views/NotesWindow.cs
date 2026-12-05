// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Chippi.Features.Notes.Engine;
using Chippi.Features.Scratchpad;
using Chippi.UI.Themes;

namespace Chippi.Features.Notes.Views;

/// <summary>
/// Notes' window: Chippi's own chrome with Windows' minimize, maximize (with Snap layouts) and close, round corners, the app's theme
/// (Activity Monitor's window, as Finder has it). Redraws when the shared session changes; remembers its place, size and pane widths.
/// </summary>
internal sealed class NotesWindow : Window
{
    private const int WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCLBUTTONDOWN = 0xA1, WM_NCLBUTTONUP = 0xA2, WM_NCMOUSELEAVE = 0x2A2;
    private const int HTMAXBUTTON = 9;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

    private readonly NotesModel _model;
    private readonly Func<NotesSettings> _settings;
    private readonly Action<NotesSettings> _save;
    private NotesView _view = null!;
    private bool _light, _maximizePressed;

    public NotesWindow(NotesModel model, Func<NotesSettings> settings, Action<NotesSettings> save)
    {
        _model = model;
        _settings = settings;
        _save = save;
        var s = settings();
        Title = "Notes";
        Width = s.Width;
        Height = s.Height;
        MinWidth = 760;
        MinHeight = 420;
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
        Activated += (_, _) => { if (!_view.IsKeyboardFocusWithin) _view.Editor.Focus(); };
        _model.Session.Changed += OnChanged;
        ThemeManager.ThemeChanged += OnTheme;
        OnStateChanged();
    }

    // The session tells every view; disk results come on its worker, so the window redraws on its own thread.
    private void OnChanged(ScratchpadState state) => Dispatcher.BeginInvoke(() =>
    {
        _model.Saw(state);
        _view.Redraw();
    });

    internal NotesView View => _view;

    private void Build()
    {
        _light = ThemeManager.IsLight;
        var palette = NotesPalette.For(_light);
        Background = palette.Window;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
        });
        var settings = _settings();
        _view = new NotesView(_model, palette, settings.SideWidth, settings.ListWidth)
        {
            Minimize = () => WindowState = WindowState.Minimized,
            Maximize = () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized,
            Close = Close,
            OpenLink = address => OpenLink?.Invoke(address),
            WidthsChanged = (side, list) => _save(_settings() with { SideWidth = side, ListWidth = list }),
        };
        _view.ShowMaximized(WindowState == WindowState.Maximized);
        Content = _view;
    }

    /// <summary>Opens a web or mail address (a Ctrl+click on a link).</summary>
    public Action<string>? OpenLink { get; set; }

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
            _save(_settings() with
            {
                Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height, Maximized = maximized,
                SideWidth = _view.SideWidth, ListWidth = _view.ListWidth,
            });
    }

    protected override void OnClosed(EventArgs e)
    {
        _model.Session.Changed -= OnChanged;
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
