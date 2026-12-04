// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Chippi.Features.Finder.Engine;
using Chippi.UI.Themes;

namespace Chippi.Features.Finder.Views;

/// <summary>
/// A Finder window: Chippi's own chrome with Windows' minimize, maximize (with Snap layouts) and close, round corners,
/// Windows' acrylic under the sidebar, the app's theme. It remembers its place and size.
/// </summary>
internal sealed class FinderWindow : Window
{
    private const int WM_NCHITTEST = 0x84, WM_NCMOUSEMOVE = 0xA0, WM_NCLBUTTONDOWN = 0xA1, WM_NCLBUTTONUP = 0xA2, WM_NCMOUSELEAVE = 0x2A2;
    private const int HTMAXBUTTON = 9;

    private readonly FinderTabs _tabs;
    private readonly Border _root = new();
    private readonly Dictionary<FinderModel, FinderView> _views = [];
    private FinderView _view = null!;
    private TabStrip? _strip;
    private nint _handle;
    private LazyQuickLook? _look;
    private bool _glass, _light, _maximizePressed;

    public FinderWindow(FinderTabs tabs)
    {
        _tabs = tabs;
        var settings = tabs.Active.Settings;
        Title = "Finder";
        Width = settings.Width;
        Height = settings.Height;
        MinWidth = 640;
        MinHeight = 400;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.CanResize;
        _glass = Glass.On;
        if (settings.Left is { } left && settings.Top is { } top && OnScreen(left, top, settings.Width, settings.Height))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Left = left;
            Top = top;
        }
        else
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        if (settings.Maximized)
            WindowState = WindowState.Maximized;
        Content = _root;
        Build();
        SourceInitialized += (_, _) =>
        {
            var handle = _handle = new WindowInteropHelper(this).Handle;
            foreach (var model in _tabs.All)
                model.Owner = () => handle;
            var source = HwndSource.FromHwnd(handle);
            source?.AddHook(OnHook);
            if (_glass && source?.CompositionTarget is { } target)
                target.BackgroundColor = Colors.Transparent;
            if (!Glass.Apply(handle, _light, _glass) && _glass)
            {
                _glass = false; // Windows refused the acrylic: the sidebar goes solid
                Build();
            }
        };
        StateChanged += (_, _) => OnStateChanged();
        Activated += (_, _) => _view.Focus();
        _tabs.Changed += OnTabs;
        ThemeManager.ThemeChanged += OnTheme;
        OnStateChanged();
    }

    /// <summary>The window's content, for the tests.</summary>
    internal FinderView View => _view;

    /// <summary>The window's tabs, for the tests.</summary>
    internal FinderTabs Tabs => _tabs;

    /// <summary>A tab was added, closed or switched to, or a tab's folder changed: the strip and the showing view follow.</summary>
    private void OnTabs()
    {
        if (_tabs.Active != _view.Model)
            ShowTab();
        _strip?.Show();
        Title = _tabs.Active.Title;
    }

    /// <summary>The showing tab's view: made the first time, kept while the tab is open, with the strip under its toolbar.</summary>
    private void ShowTab()
    {
        foreach (var gone in _views.Keys.Except(_tabs.All).ToList())
            _views.Remove(gone);
        var model = _tabs.Active;
        var handle = _handle;
        model.Owner = () => handle;
        if (!_views.TryGetValue(model, out var view))
        {
            view = new FinderView(model, _palette, _glass)
            {
                Minimize = () => WindowState = WindowState.Minimized,
                Maximize = () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized,
                Close = Close,
                WindowKey = OnWindowKey,
            };
            _views[model] = view;
        }
        if (_view is { } old)
            old.TabsHost.Content = null;
        _look?.Close(); // Quick Look belongs to the view it opened from
        _look = new LazyQuickLook(this);
        _view = view;
        view.QuickLook = _look;
        view.TabsHost.Content = _strip;
        view.ShowMaximized(WindowState == WindowState.Maximized);
        _root.Child = view;
        Title = model.Title;
        if (IsActive)
            view.Focus();
    }

    /// <summary>The tabs' keys: Ctrl+T, Ctrl+W, Ctrl+Tab and Ctrl+Shift+Tab.</summary>
    private bool OnWindowKey(System.Windows.Input.Key key, System.Windows.Input.ModifierKeys modifiers)
    {
        if ((modifiers & System.Windows.Input.ModifierKeys.Control) == 0 || (modifiers & System.Windows.Input.ModifierKeys.Alt) != 0)
            return false;
        bool shift = (modifiers & System.Windows.Input.ModifierKeys.Shift) != 0;
        switch (key)
        {
            case System.Windows.Input.Key.T when !shift:
                _tabs.New();
                return true;
            case System.Windows.Input.Key.W when !shift:
                if (!_tabs.Close())
                    Close();
                return true;
            case System.Windows.Input.Key.Tab when _tabs.All.Count > 1:
                _tabs.Step(shift ? -1 : 1);
                return true;
            default:
                return false;
        }
    }

    private FinderPalette _palette = null!;

    private void Build()
    {
        _light = ThemeManager.IsLight;
        _look?.Close();
        var palette = FinderPalette.For(_light);
        Background = _glass ? Brushes.Transparent : palette.Window;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = 52,
            ResizeBorderThickness = new Thickness(6),
            GlassFrameThickness = _glass ? new Thickness(-1) : new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
        });
        _palette = palette;
        // A theme or glass change builds every tab's view again, as each is shown.
        if (_view is { } old)
            old.TabsHost.Content = null;
        _views.Clear();
        _view = null!;
        _strip = new TabStrip(_tabs, palette);
        ShowTab();
    }

    private void OnTheme(object? sender, EventArgs e)
    {
        if (ThemeManager.IsLight == _light)
            return;
        Build();
        if (new WindowInteropHelper(this).Handle is var handle and not 0)
            Glass.Apply(handle, _light, _glass);
    }

    private void OnStateChanged()
    {
        bool maximized = WindowState == WindowState.Maximized;
        // A maximized WindowChrome window overhangs the monitor by its resize frame; pad it back in.
        var frame = SystemParameters.WindowResizeBorderThickness;
        _root.Margin = maximized ? new Thickness(frame.Left + 4, frame.Top + 4, frame.Right + 4, frame.Bottom + 4) : new Thickness(0);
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
            _tabs.Active.SetBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height, maximized);
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeManager.ThemeChanged -= OnTheme;
        _tabs.Changed -= OnTabs;
        _look?.Close();
        _tabs.Dispose();
        base.OnClosed(e);
    }

    private static bool OnScreen(double left, double top, double width, double height)
    {
        var screen = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop, SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
        var title = new Rect(left + 40, top, Math.Max(1, width - 80), 40); // some of the title bar, to drag it by
        return screen.IntersectsWith(title);
    }

    /// <summary>
    /// Snap layouts: Windows shows its flyout only over a window's own maximize button, so the hit test reports ours as one
    /// (HTMAXBUTTON). Windows then sends its mouse input as non-client messages, so this lights and clicks it.
    /// </summary>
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
                var track = new TrackMouse { Size = (uint)Marshal.SizeOf<TrackMouse>(), Flags = 0x2 | 0x10 /* TME_LEAVE | TME_NONCLIENT */, Window = hwnd };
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

    /// <summary>Quick Look's window, made the first time Space asks for it.</summary>
    private sealed class LazyQuickLook(FinderWindow owner) : IQuickLook
    {
        private QuickLookWindow? _window;

        public bool Shown => _window?.Shown == true;

        public void Show(FinderItem item)
        {
            _window ??= new QuickLookWindow(owner, owner._view, owner._light);
            _window.Show(item);
        }

        public void Hide() => _window?.Hide();

        public void Close()
        {
            _window?.Close();
            _window = null;
        }
    }
}
