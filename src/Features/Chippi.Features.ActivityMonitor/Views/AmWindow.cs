// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Chippi.Features.ActivityMonitor.Engine;
using Chippi.UI.Themes;

namespace Chippi.Features.ActivityMonitor.Views;

/// <summary>
/// Activity Monitor's window: Chippi's own chrome with Windows' minimize, maximize (with Snap layouts) and close, round corners, the app's
/// theme. Polls every 2 s only while it shows and isn't minimized; remembers its place, size, tab, sort, tree and column widths.
/// </summary>
internal sealed class AmWindow : Window
{
    private const int WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCLBUTTONDOWN = 0xA1, WM_NCLBUTTONUP = 0xA2, WM_NCMOUSELEAVE = 0x2A2;
    private const int HTMAXBUTTON = 9;
    private const int DWMWA_USE_IMMERSIVE_DARK_MODE = 20, DWMWA_WINDOW_CORNER_PREFERENCE = 33, DWMWCP_ROUND = 2;

    private readonly AmModel _model;
    private readonly Func<ActivityMonitorSettings> _settings;
    private readonly Action<ActivityMonitorSettings> _save;
    private readonly Func<string, int, Task<ImageSource?>>? _icon;
    private readonly DispatcherTimer _poll;
    private AmView _view = null!;
    private bool _light, _maximizePressed;

    public AmWindow(AmModel model, Func<ActivityMonitorSettings> settings, Action<ActivityMonitorSettings> save, Func<string, int, Task<ImageSource?>>? icon)
    {
        _model = model;
        _settings = settings;
        _save = save;
        _icon = icon;
        var s = settings();
        Title = "Activity Monitor";
        Width = s.Width;
        Height = s.Height;
        MinWidth = 720;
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
        _model.Restore(s.Tab, s.SortBy, s.Ascending, s.Tree);
        _poll = new DispatcherTimer(DispatcherPriority.Background) { Interval = AmRules.Poll };
        _poll.Tick += (_, _) => Poll();
        Build();
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            HwndSource.FromHwnd(handle)?.AddHook(OnHook);
            Frame(handle);
        };
        StateChanged += (_, _) => OnStateChanged();
        IsVisibleChanged += (_, _) => Follow();
        Activated += (_, _) => _view.Focus();
        _model.Changed += SaveView;
        ThemeManager.ThemeChanged += OnTheme;
        OnStateChanged();
    }

    internal AmView View => _view;

    /// <summary>Polls now and every 2 s while shown and not minimized; stops otherwise, so nothing is read while it's away.</summary>
    private void Follow()
    {
        bool live = IsVisible && WindowState != WindowState.Minimized;
        if (live && !_poll.IsEnabled)
        {
            // Opened already filled (the module read first): the next poll comes on the timer.
            if (DateTimeOffset.Now - _model.Last.At > TimeSpan.FromSeconds(1))
                Poll();
            _poll.Start();
        }
        else if (!live)
            _poll.Stop();
    }

    private void Poll() => _ = _model.RefreshAsync();

    private void Build()
    {
        _light = ThemeManager.IsLight;
        var palette = AmPalette.For(_light);
        Background = palette.Window;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
        });
        _view?.Detach(); // a theme change builds it again
        _view = new AmView(_model, palette, _settings().Widths, _icon)
        {
            Minimize = () => WindowState = WindowState.Minimized,
            Maximize = () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized,
            Close = Close,
            ShowInFinder = path => ShowInFinder?.Invoke(path),
            CommandLine = p => CommandLine?.Invoke(p),
            WidthsChanged = widths => _save(_settings() with { Widths = new Dictionary<AmColumn, double>(widths) }),
        };
        _view.ShowMaximized(WindowState == WindowState.Maximized);
        Content = _view;
    }

    public Action<string>? ShowInFinder { get; set; }

    public Func<AmProcess, string?>? CommandLine { get; set; }

    // The tab, sort and tree are saved as they change; the place and size as the window closes.
    private void SaveView()
    {
        var s = _settings();
        if (s.Tab == _model.Tab && s.SortBy == _model.SortBy && s.Ascending == _model.Ascending && s.Tree == _model.TreeView)
            return;
        _save(s with { Tab = _model.Tab, SortBy = _model.SortBy, Ascending = _model.Ascending, Tree = _model.TreeView });
    }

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
        Follow();
    }

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (e.Cancel)
            return;
        bool maximized = WindowState == WindowState.Maximized;
        var bounds = maximized ? RestoreBounds : new Rect(Left, Top, ActualWidth, ActualHeight);
        if (!bounds.IsEmpty)
            _save(_settings() with { Left = bounds.Left, Top = bounds.Top, Width = bounds.Width, Height = bounds.Height, Maximized = maximized });
    }

    protected override void OnClosed(EventArgs e)
    {
        _poll.Stop();
        _view.Detach();
        _model.Changed -= SaveView;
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
