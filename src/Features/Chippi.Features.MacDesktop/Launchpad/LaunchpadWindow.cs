// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Actions;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.Launchpad;

/// <summary>
/// Launchpad on a screen: the whole display under the pointer over Windows' acrylic (the dock's backdrop; a dense tint with
/// transparency effects off). It fades in over 220 ms, at once with reduced motion; the blur itself doesn't animate. It
/// takes the keyboard, and closes on Esc, a press on empty space, the shortcut or tile again, another app coming forward, or
/// an app opened. Shows a window, so it's checked only on a screen (an away session or the Sandbox).
/// </summary>
internal sealed class LaunchpadWindow : Window
{
    public const double FadeMs = 220;

    private readonly uint _self = (uint)Environment.ProcessId;
    private DockBackdrop? _glass;
    private nint _hwnd, _before;

    public LaunchpadWindow(LaunchpadModel model, Func<LaunchpadApp, int, Task<ImageSource?>> icon)
    {
        Title = "Launchpad";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        View = new LaunchpadView(model, icon, blurred: false);
        Content = View;
        View.Dismissed += () => Dismiss(giveBack: true);
        model.Done += () => Dismiss(giveBack: false);
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GwlExStyle);
            Native.SetWindowLongPtr(_hwnd, Native.GwlExStyle, (nint)((ex | Native.WsExToolWindow) & ~Native.WsExAppWindow));
        };
        Deactivated += (_, _) =>
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint owner);
            if (owner != _self && !View.MenuOpen)
                Dismiss(giveBack: false);
        };
        Closed += (_, _) => _glass?.Dispose();
    }

    public LaunchpadView View { get; }

    public bool IsOpen { get; private set; }

    public void Toggle()
    {
        if (IsOpen)
            Dismiss(giveBack: true);
        else
            Open();
    }

    /// <summary>
    /// Makes the window's handle and its glass ahead of the first open (the module's start, the pointer on the tile), so a cold open takes the
    /// warm path: made on the press, the glass came a sample after the grid (Lux's cold opens, #403). Nothing shows.
    /// </summary>
    public void Prepare()
    {
        _glass ??= DockBackdrop.Create(ThemeManager.IsLight);
        View.SetBlurred(_glass is not null);
        new WindowInteropHelper(this).EnsureHandle();
    }

    /// <summary>Once the first frame is drawn (invisible), the grid and its glass in the same step: no frame shows one without the other.</summary>
    internal static void RevealTogether(Chippi.UI.Controls.AfterFirstFrame drawn, Func<bool> open, Action grid, Action glass) =>
        drawn.Run(() =>
        {
            if (!open())
                return;
            glass();
            grid();
        });

    /// <summary>The glass exists (tests: made before the first open). False also with transparency effects off.</summary>
    internal bool HasGlass => _glass is not null;

    /// <summary>Opens on the display under the pointer, already filled.</summary>
    private readonly Chippi.UI.Controls.AfterFirstFrame _drawn = new();

    public void Open()
    {
        var timer = Stopwatch.StartNew();
        var at = Native.Cursor();
        if (Native.Area(Native.MonitorFromPoint(new Native.Point { X = (int)at.X, Y = (int)at.Y }, 2)) is not { } area)
            return;
        _before = Native.GetForegroundWindow();
        Prepare();
        Left = area.Monitor.Left / area.Scale;
        Top = area.Monitor.Top / area.Scale;
        Width = area.Monitor.Width / area.Scale;
        Height = area.Monitor.Height / area.Scale;
        IsOpen = true;
        View.Opened();
        // Everything the first frame shows is set while it's hidden (Travis, 2026-12-04: it flashed before it opened). Over the glass the grid is
        // whole from that frame and the glass shows once it's drawn: shown with the window, or under a grid still fading in, the glass was a
        // blank light screen (Lux's Sandbox recording, #403). Without the glass the grid fades in.
        bool fades = !Motion.IsReduced && _glass is null;
        StartFade(View, Motion.IsReduced, _glass is not null);
        new WindowInteropHelper(this).EnsureHandle();
        _glass?.Place(_hwnd, area.Monitor, 0, show: false);
        // The first drawn frame stays invisible (a cold one is slow), then the grid and the glass show together, never the grid over the desktop
        // without its glass (Lux's cold opens, #403).
        Opacity = _glass is null ? 1 : 0;
        Show();
        if (_glass is { } glass)
            RevealTogether(_drawn, () => IsOpen, () => Opacity = 1, glass.Reveal);
        if (_hwnd != 0 && ForegroundRight.Take(_hwnd))
            Activate();
        View.Field.Focus();
        Keyboard.Focus(View.Field);
        if (fades)
            View.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(FadeMs)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Log.Info($"Launchpad: opened in {timer.Elapsed.TotalMilliseconds:0} ms");
    }

    /// <summary>The fade's first frame: the last open's animation (which holds 1) taken off, clear; shown at once with reduced motion.</summary>
    internal static void StartFade(UIElement view, bool reduced, bool glass) => StartFade(view, reduced || glass);

    internal static void StartFade(UIElement view, bool reduced)
    {
        view.BeginAnimation(OpacityProperty, null);
        view.Opacity = reduced ? 1 : 0;
    }

    public void Dismiss(bool giveBack)
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        _drawn.Cancel();
        if (giveBack && _before != 0 && Native.GetForegroundWindow() == _hwnd)
            Native.SetForegroundWindow(_before);
        _glass?.Hide();
        Hide();
        // The hidden window keeps its last frame and Windows would show it again on the next open: cleared.
        Chippi.UI.Controls.RetainedFrame.Clear(_hwnd);
    }
}
