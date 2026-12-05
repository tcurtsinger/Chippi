// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Chippi.Core.Clipboard;
using Chippi.Core.Diagnostics;
using Chippi.UI.Actions;
using Chippi.UI.Controls;
using Chippi.UI.Themes;

namespace Chippi.Features.CommandBar.Views.Spotlight;

/// <summary>
/// Spotlight on a screen (Shared/spotlight-launchpad-brief.md): the view on Windows' acrylic (a dense tint with transparency
/// effects off), 250 from the top of the display under the pointer, centred. It pops in over 180 ms, at once with reduced
/// motion, takes the keyboard, and closes on Esc (the app that was in front gets the keyboard back), a press outside, another
/// app coming forward, or a row run. Shows a window, so it's checked only on the owner's screen or in the Sandbox.
/// </summary>
internal sealed class SpotlightWindow : Window
{
    public const double PopMs = 180, FromTop = 250, Room = 40, MaxHeight640 = 640;

    private readonly Canvas _canvas = new();
    private readonly CommandBarModule _module;
    private readonly uint _self = (uint)Environment.ProcessId;
    private AcrylicBackdrop? _glass;
    private readonly AfterFirstFrame _drawn = new();
    private nint _hwnd, _before;
    private Rect _monitor;
    private double _scale = 1;
    private DispatcherTimer? _watch;
    private bool _pressed;

    public SpotlightWindow(CommandBarModule module)
    {
        _module = module;
        Title = "Spotlight";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        View = new SpotlightView(module, new SpotlightPalette(ThemeManager.IsLight, blurred: false))
        {
            Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 24, Direction = 270, Opacity = 0.45, Color = Colors.Black },
        };
        _canvas.Children.Add(View);
        Content = _canvas;
        View.Done += giveBack => Dismiss(giveBack);
        View.SizeChanged += (_, _) => PlaceGlass();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = (long)GetWindowLongPtr(_hwnd, -20);
            SetWindowLongPtr(_hwnd, -20, (nint)((ex | 0x80) & ~0x40000)); // WS_EX_TOOLWINDOW, not WS_EX_APPWINDOW
        };
        Deactivated += (_, _) =>
        {
            GetWindowThreadProcessId(GetForegroundWindow(), out uint owner);
            if (owner != _self)
                Dismiss(giveBack: false);
        };
        ThemeManager.ThemeChanged += OnTheme;
        module.Changed += OnSettings;
        Closed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnTheme;
            module.Changed -= OnSettings;
            _watch?.Stop();
            _glass?.Dispose();
        };
    }

    public SpotlightView View { get; }

    public bool IsOpen { get; private set; }

    /// <summary>When it last closed under a press outside: the bar's Search icon pressed while it showed closes it, not reopens it.</summary>
    public long? ClosedByPressAt { get; private set; }

    /// <summary>The window that was in front when it opened: where a pasted copy or an inserted snippet goes.</summary>
    public PasteTarget? Target { get; private set; }

    /// <summary>Opens on the display under the pointer with <paramref name="text"/> typed, or the empty field.</summary>
    public void Open(string? text)
    {
        var timer = Stopwatch.StartNew();
        if (IsOpen)
        {
            if (text is not null)
                View.Type(text);
            return;
        }
        if (!GetCursorPos(out var cursor) || Area(MonitorFromPoint(cursor, 2)) is not { } area)
            return;
        (_monitor, _scale) = area;
        _before = GetForegroundWindow();
        GetWindowThreadProcessId(_before, out uint pid);
        Target = _before == 0 || pid == _self ? null : new PasteTarget(_before, pid);
        _glass ??= AcrylicBackdrop.Create(ThemeManager.IsLight, "Chippi Spotlight glass");
        View.SetPalette(new SpotlightPalette(ThemeManager.IsLight, _glass is not null));
        IsOpen = true;
        View.Open(text);
        Place();
        // The first frame is the pop's (clear and a little small; whole with reduced motion), set while hidden, with the glass placed but
        // hidden and shown with the window (the last open's fade held the view at 1, so a reopen showed it whole for a frame).
        StartPop(View, Motion.IsReduced, _glass is not null);
        new WindowInteropHelper(this).EnsureHandle();
        // The glass takes the height just measured: the view's laid-out height is still the last open's until the window lays it out.
        _glass?.Place(_hwnd, OpeningFrame(_monitor, _scale, View), SpotlightView.Radius * _scale, show: false);
        // With the glass the content is whole from the start, never faded: a fade over the glass is a blank box. The window's first drawn frame
        // stays invisible, since a reopen drew the panel once with its new rows not yet in place (Lux's frame 006, #403); the filled panel
        // shows on the next, and the glass a frame after it, so it never sits blank behind it.
        Opacity = _glass is null ? 1 : 0;
        Show();
        if (_glass is not null)
            _drawn.Run(() =>
            {
                if (!IsOpen)
                    return;
                Opacity = 1;
                _drawn.Run(() => { if (IsOpen) { PlaceGlass(); _glass?.Reveal(); } });
            });
        if (_hwnd != 0 && ForegroundRight.Take(_hwnd))
            Activate();
        View.Field.Focus();
        Keyboard.Focus(View.Field);
        StartWatch();
        if (_glass is null)
            Pop();
        Log.Info($"Spotlight: opened in {timer.Elapsed.TotalMilliseconds:0} ms");
    }

    /// <summary>The window covers the widest frame and its room to grow; the frame sits centred at its top.</summary>
    private void Place()
    {
        double width = SpotlightView.AppsWidth + 2 * Room;
        double height = MaxHeight640 + 2 * Room;
        double left = _monitor.Left + (_monitor.Width - width * _scale) / 2;
        double top = _monitor.Top + (FromTop - Room) * _scale;
        Left = left / _scale;
        Top = top / _scale;
        Width = width;
        Height = height;
        _canvas.Width = width;
        _canvas.Height = height;
        MeasureFresh(View);
        Canvas.SetLeft(View, (width - View.FrameWidth) / 2);
        Canvas.SetTop(View, Room);
    }

    /// <summary>The frame's rectangle in physical pixels.</summary>
    private Rect FrameRect() => Frame(_monitor, _scale, View.FrameWidth, View.ActualHeight > 0 ? View.ActualHeight : View.DesiredSize.Height);

    /// <summary>
    /// Lays out the view's new results while the window is hidden. A changed row marks only itself until a layout pass, so a plain measure of
    /// the view keeps the last open's height (Quinn, #403); the pass brings its size and laid-out height up to date before the glass is placed.
    /// </summary>
    internal static void MeasureFresh(SpotlightView view)
    {
        view.Measure(new Size(view.FrameWidth, double.PositiveInfinity));
        view.UpdateLayout();
    }

    /// <summary>The frame's rectangle as it opens, from the height just measured (tests: never the last open's laid-out height).</summary>
    internal static Rect OpeningFrame(Rect monitor, double scale, SpotlightView view) => Frame(monitor, scale, view.FrameWidth, view.DesiredSize.Height);

    private static Rect Frame(Rect monitor, double scale, double frameWidth, double height)
    {
        double width = SpotlightView.AppsWidth + 2 * Room;
        double left = monitor.Left + (monitor.Width - width * scale) / 2 + (width - frameWidth) / 2 * scale;
        double top = monitor.Top + FromTop * scale;
        return new Rect(left, top, frameWidth * scale, height * scale);
    }

    private void PlaceGlass()
    {
        if (!IsOpen)
            return;
        Canvas.SetLeft(View, (SpotlightView.AppsWidth + 2 * Room - View.FrameWidth) / 2);
        // Never shows the glass: a layout during Show would reveal it before the window; Open reveals it with the window.
        _glass?.Place(_hwnd, FrameRect(), SpotlightView.Radius * _scale, show: false);
    }

    /// <summary>The pop's first frame, before the window shows: the last fade taken off, clear and at 97% (whole with reduced motion).</summary>
    internal static void StartPop(UIElement view, bool reduced, bool glass) => StartPop(view, reduced || glass);

    internal static void StartPop(UIElement view, bool reduced)
    {
        view.BeginAnimation(OpacityProperty, null);
        if (reduced)
        {
            view.Opacity = 1;
            view.RenderTransform = Transform.Identity;
            return;
        }
        view.Opacity = 0;
        view.RenderTransformOrigin = new Point(0.5, 0.2);
        view.RenderTransform = new ScaleTransform(0.97, 0.97);
    }

    /// <summary>The pop: in and up to full size; never over the glass, which can neither fade nor grow with it (whole from the first frame).</summary>
    private void Pop()
    {
        PlaceGlass();
        if (Motion.IsReduced || View.RenderTransform is not ScaleTransform scale)
            return;
        var duration = TimeSpan.FromMilliseconds(PopMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        View.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleXProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
        scale.BeginAnimation(ScaleTransform.ScaleYProperty, new DoubleAnimation(0.97, 1, duration) { EasingFunction = ease });
    }

    /// <summary>A press outside the frame (the desktop, the dock, the bar) closes it.</summary>
    private void StartWatch()
    {
        _pressed = Pressing();
        _watch?.Stop();
        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, (_, _) =>
        {
            bool pressing = Pressing();
            if (pressing && !_pressed && IsOpen && GetCursorPos(out var at) && !FrameRect().Contains(new Point(at.X, at.Y)))
            {
                Dismiss(giveBack: false);
                ClosedByPressAt = Environment.TickCount64;
            }
            _pressed = pressing;
        }, Dispatcher);
        _watch.Start();
    }

    private static bool Pressing() => (GetAsyncKeyState(0x01) & 0x8000) != 0 || (GetAsyncKeyState(0x02) & 0x8000) != 0;

    /// <summary>
    /// Closes. With <paramref name="giveBack"/> (Esc, the shortcut again) the app that was in front gets the keyboard back
    /// while this still holds it; not after a press elsewhere or a row run, which gave it on.
    /// </summary>
    public void Dismiss(bool giveBack)
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        ClosedByPressAt = null; // a press outside sets it again just after
        _watch?.Stop();
        _drawn.Cancel();
        View.Close();
        if (giveBack && _before != 0 && GetForegroundWindow() == _hwnd)
            SetForegroundWindow(_before);
        _glass?.Hide();
        Hide();
        // The hidden window keeps its last frame and Windows would show it again on the next open: cleared.
        RetainedFrame.Clear(_hwnd);
        Target = null;
    }

    private void OnTheme(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        bool blurred = _glass?.SetTint(ThemeManager.IsLight) == true;
        View.SetPalette(new SpotlightPalette(ThemeManager.IsLight, blurred));
    });

    private void OnSettings() => Dispatcher.BeginInvoke(() =>
    {
        if (IsOpen)
            View.Refresh();
    });

    private static (Rect Monitor, double Scale)? Area(nint monitor)
    {
        if (monitor == 0)
            return null;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info))
            return null;
        double scale = GetDpiForMonitor(monitor, 0, out uint dpi, out _) == 0 ? dpi / 96.0 : 1.0;
        return (new Rect(info.Monitor.Left, info.Monitor.Top, info.Monitor.Right - info.Monitor.Left, info.Monitor.Bottom - info.Monitor.Top), scale);
    }

    [StructLayout(LayoutKind.Sequential)] private struct NativePoint { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct NativeRect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public NativeRect Monitor, Work; public uint Flags; }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetCursorPos(out NativePoint point);
    [DllImport("user32.dll")] private static extern nint MonitorFromPoint(NativePoint point, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)][return: MarshalAs(UnmanagedType.Bool)] private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out uint x, out uint y);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")] private static extern nint GetWindowLongPtr(nint window, int index);
    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")] private static extern nint SetWindowLongPtr(nint window, int index, nint value);
}
