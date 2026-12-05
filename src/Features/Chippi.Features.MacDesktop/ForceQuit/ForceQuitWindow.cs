// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Actions;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.ForceQuit;

/// <summary>
/// Force Quit on a screen: the panel near the top of the pointer's display, over Windows' acrylic (the dock's backdrop; a dense tint with
/// transparency effects off). It takes the keyboard, reads the apps again every 2 seconds while it shows (so Not responding comes and goes), and
/// closes on Esc, the shortcut again or another app coming forward, but never while an end is in flight (the admin helper's prompt takes the
/// foreground). Shows a window, so it's checked only on a screen (an away session or the Sandbox).
/// </summary>
internal sealed class ForceQuitWindow : Window
{
    private readonly ForceQuitModel _model;
    private readonly uint _self = (uint)Environment.ProcessId;
    private readonly DispatcherTimer _refresh = new() { Interval = TimeSpan.FromSeconds(2) };
    private DockBackdrop? _glass;
    private nint _hwnd;
    private double _scale = 1;

    public ForceQuitWindow(ForceQuitModel model, Func<string, int, Task<ImageSource?>> icon)
    {
        _model = model;
        Title = "Force Quit";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        View = new ForceQuitView(model, icon, blurred: false);
        Content = View;
        View.Dismissed += Dismiss;
        _refresh.Tick += (_, _) => _model.Refresh();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GwlExStyle);
            Native.SetWindowLongPtr(_hwnd, Native.GwlExStyle, (nint)((ex | Native.WsExToolWindow) & ~Native.WsExAppWindow));
        };
        Deactivated += (_, _) =>
        {
            if (_model.Busy)
                return;
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint owner);
            if (owner != _self)
                Dismiss();
        };
        SizeChanged += (_, _) => PlaceGlass();
        Closed += (_, _) =>
        {
            _refresh.Stop();
            _glass?.Dispose();
        };
    }

    public ForceQuitView View { get; }

    public bool IsOpen { get; private set; }

    public void Toggle(string? shortcut)
    {
        if (IsOpen)
            Dismiss();
        else
            Open(shortcut);
    }

    public void Open(string? shortcut)
    {
        var timer = Stopwatch.StartNew();
        var at = Native.Cursor();
        nint monitor = Native.MonitorFromPoint(new Native.Point { X = (int)at.X, Y = (int)at.Y }, Native.MonitorDefaultToNearest);
        if (Native.Area(monitor) is not { } area)
            return;
        _scale = area.Scale;
        _model.Open();
        View.SetShortcut(shortcut);
        _glass ??= DockBackdrop.Create(ThemeManager.IsLight);
        View.SetBlurred(_glass is not null);
        View.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        double width = View.DesiredSize.Width;
        Left = (area.Monitor.Left + area.Monitor.Width / 2) / area.Scale - width / 2;
        Top = (area.Monitor.Top + area.Monitor.Height * 0.24) / area.Scale;
        IsOpen = true;
        // The glass is placed while hidden and shows once the window's first frame is drawn: shown with the window it sat white, and larger
        // (the window's size before its first layout), until WPF drew the list (Lux's Sandbox recording, #403).
        new WindowInteropHelper(this).EnsureHandle();
        _glass?.Place(_hwnd, new Rect(Left * _scale, Top * _scale, width * _scale, View.DesiredSize.Height * _scale), ForceQuitView.Corner * _scale, show: false);
        Show();
        PlaceGlass();
        if (_glass is not null)
            _drawn.Run(() => { if (IsOpen) { PlaceGlass(); _glass?.Reveal(); } });
        if (_hwnd != 0 && ForegroundRight.Take(_hwnd))
            Activate();
        View.Focus();
        System.Windows.Input.Keyboard.Focus(View);
        _refresh.Start();
        Log.Info($"Force Quit: opened with {_model.Apps.Count} apps in {timer.Elapsed.TotalMilliseconds:0} ms");
    }

    private readonly Chippi.UI.Controls.AfterFirstFrame _drawn = new();

    private void PlaceGlass()
    {
        if (!IsOpen || _glass is null || _hwnd == 0 || !Native.GetWindowRect(_hwnd, out var r))
            return;
        // Never shows it: a layout during Show would, before the window's first frame.
        _glass.Place(_hwnd, new Rect(r.Left, r.Top, r.Right - r.Left, r.Bottom - r.Top), ForceQuitView.Corner * _scale, show: false);
    }

    public void Dismiss()
    {
        if (!IsOpen || _model.Busy)
            return;
        IsOpen = false;
        _refresh.Stop();
        _drawn.Cancel();
        _glass?.Hide();
        Hide();
        // The hidden window keeps its last frame (the last list) and Windows would show it again on the next open: cleared.
        Chippi.UI.Controls.RetainedFrame.Clear(_hwnd);
    }
}
