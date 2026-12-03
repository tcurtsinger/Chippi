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

    private readonly FinderModel _model;
    private readonly Border _root = new();
    private FinderView _view = null!;
    private LazyQuickLook? _look;
    private bool _glass, _light, _maximizePressed;

    public FinderWindow(FinderModel model)
    {
        _model = model;
        var settings = model.Settings;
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
            var handle = new WindowInteropHelper(this).Handle;
            _model.Owner = () => handle;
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
        _model.Changed += OnModelChanged;
        ThemeManager.ThemeChanged += OnTheme;
        OnStateChanged();
    }

    /// <summary>The window's content, for the tests.</summary>
    internal FinderView View => _view;

    private void OnModelChanged() => Title = _model.Title;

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
        _view = new FinderView(_model, palette, _glass)
        {
            Minimize = () => WindowState = WindowState.Minimized,
            Maximize = () => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized,
            Close = Close,
        };
        _look = new LazyQuickLook(this);
        _view.QuickLook = _look;
        _view.ShowMaximized(WindowState == WindowState.Maximized);
        _root.Child = _view;
        if (IsActive)
            _view.Focus();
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
            _model.SetBounds(bounds.Left, bounds.Top, bounds.Width, bounds.Height, maximized);
    }

    protected override void OnClosed(EventArgs e)
    {
        ThemeManager.ThemeChanged -= OnTheme;
        _model.Changed -= OnModelChanged;
        _look?.Close();
        _model.Dispose();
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
