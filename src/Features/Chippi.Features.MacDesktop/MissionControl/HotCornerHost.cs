// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Core.Input;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Displays;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>
/// The hot corners on the UI thread: the filter in the shell's input hub (only while a corner runs something), the rest
/// timer, the corner's glow while it waits, and the action when it fires. A fullscreen app on the corner's display holds it
/// (<see cref="FullscreenHolds"/>, as the bar does).
/// </summary>
internal sealed class HotCornerHost : IDisposable
{
    private readonly IInputHub _hub;
    private readonly Dispatcher _ui;
    private readonly Action<CornerSpot> _fire;
    private readonly HotCornerFilter _filter;
    private readonly CornerRest _rest = new();
    private readonly FullscreenHolds _holds = new();
    private readonly DispatcherTimer _timer;
    private IInputRegistration? _registration;
    private readonly Func<IEnumerable<CornerDisplay>> _displays;
    private readonly Func<long> _clock;
    private readonly Func<bool> _ctrl;
    private readonly Func<nint, bool> _fullscreen;
    private readonly bool _glows;
    private CornerSpot[] _spots = [];
    private CornerGlow? _glow;
    private bool _disposed;

    /// <param name="displays">The displays' corners; tests pass their own, with a clock, Ctrl, a fullscreen rule and no glow.</param>
    public HotCornerHost(IInputHub hub, Dispatcher ui, Action<CornerSpot> fire, Func<IEnumerable<CornerDisplay>>? displays = null,
        Func<long>? clock = null, Func<bool>? ctrl = null, Func<nint, bool>? fullscreen = null)
    {
        _hub = hub;
        _ui = ui;
        _fire = fire;
        _displays = displays ?? Displays;
        _clock = clock ?? (() => Stopwatch.GetTimestamp() * TimeSpan.TicksPerSecond / Stopwatch.Frequency);
        _ctrl = ctrl ?? (() => (Native.GetAsyncKeyState(0x11 /* VK_CONTROL */) & 0x8000) != 0);
        _fullscreen = fullscreen ?? FullscreenOn;
        _glows = displays is null;
        _filter = new HotCornerFilter(spot => _ui.BeginInvoke(DispatcherPriority.Input, () => Changed(spot)));
        _timer = new DispatcherTimer(TimeSpan.FromMilliseconds(15), DispatcherPriority.Input, (_, _) => Tick(), ui) { IsEnabled = false };
    }

    /// <summary>The corners as the settings and displays are now. Puts the filter in or takes it out.</summary>
    public void Apply(MacDesktopSettings settings)
    {
        if (_disposed)
            return;
        _rest.Delay = TimeSpan.FromMilliseconds(settings.CornerDelay);
        _rest.CtrlOnly = settings.CornerCtrl;
        var spots = settings.IsMac && settings.HotCorners is { Count: > 0 } corners
            ? CornerGeometry.Spots(_displays(), id => corners.TryGetValue(id, out var set) ? set : null) : [];
        _spots = spots;
        _filter.SetSpots(spots);
        // A rest on a corner that changed (cleared, another action, its display gone) ends: it never fires the old action.
        if (_rest.Resting is { } resting && !spots.Contains(resting))
            Changed(null);
        if (spots.Length == 0)
        {
            _registration?.Dispose();
            _registration = null;
            Changed(null);
            return;
        }
        try
        {
            if (_registration is null)
                _registration = _hub.Add(_filter);
            else
                _registration.Refresh();
        }
        catch (Exception ex)
        {
            Log.Warn("Hot corners: the input hub refused the filter", ex);
            _registration = null;
        }
    }

    private static IEnumerable<CornerDisplay> Displays()
    {
        foreach (var display in DisplayCatalog.Connected())
            if (Native.Area(display.Handle) is { } area)
                yield return new CornerDisplay((int)area.Monitor.Left, (int)area.Monitor.Top, (int)area.Monitor.Right, (int)area.Monitor.Bottom,
                    area.Scale, display.Handle, display.Id);
    }

    /// <summary>The pointer entered a corner (or left, null), as the filter posted it. An entry queued before the corners changed is dropped.</summary>
    internal void Changed(CornerSpot? spot)
    {
        if (_disposed)
            return;
        if (spot is { } s)
        {
            if (!_spots.Contains(s))
                return;
            _rest.Entered(s, _clock());
            _fullscreen(s.Monitor); // a fullscreen app in front now holds its display while it covers it
            _timer.Start();
            Tick();
        }
        else
        {
            _rest.Left();
            _timer.Stop();
            _glow?.Hide();
        }
    }

    internal void Tick()
    {
        long now = _clock();
        if (_rest.Resting is not { } spot)
        {
            _timer.Stop();
            _glow?.Hide();
            return;
        }
        if (_glows && _rest.Progress(now) is { } progress && !_fullscreen(spot.Monitor))
        {
            _glow ??= new CornerGlow();
            _glow.Show(spot, progress);
        }
        if (_rest.Due(now, _ctrl(), _fullscreen) is not { } due)
        {
            if (_rest.Resting is null)
            {
                _timer.Stop();
                _glow?.Hide();
            }
            return;
        }
        _timer.Stop();
        _glow?.Hide();
        Log.Info($"Hot corners: {due.Corner} fired {due.Action}");
        try { _fire(due); }
        catch (Exception ex) { Log.Warn($"Hot corners: {due.Action} failed", ex); }
    }

    /// <summary>Whether a fullscreen app holds <paramref name="monitor"/>'s display: the bar's own rule.</summary>
    private bool FullscreenOn(nint monitor)
    {
        nint front = Native.GetForegroundWindow();
        Native.GetWindowThreadProcessId(front, out uint pid);
        bool ordinary = front != 0 && pid != (uint)Environment.ProcessId && !FullscreenCheck.IsShell(front) && !ForegroundApp.PassesOver(Native.ClassOf(front));
        bool fullscreen = ordinary && FullscreenCheck.IsFullscreen(front);
        nint display = front == 0 ? 0 : Native.MonitorFromWindow(front, Native.MonitorDefaultToNearest);
        return _holds.Update(front, fullscreen, display, ordinary, FullscreenCheck.CoversMonitor).Contains(monitor);
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        _timer.Stop();
        _registration?.Dispose();
        _registration = null;
        _glow?.Close();
        _glow = null;
    }
}

/// <summary>
/// The corner's glow while the pointer rests there: Chippi's lilac from the corner, growing over the delay. Click-through,
/// never activated, never in Alt+Tab.
/// </summary>
internal sealed class CornerGlow : Window
{
    public const double Size = 56;

    private readonly Border _fill = new() { Width = Size, Height = Size };
    private nint _hwnd;
    private Corner? _corner;

    public CornerGlow()
    {
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        IsHitTestVisible = false;
        Width = Height = Size;
        Content = _fill;
        SourceInitialized += (_, _) =>
        {
            _hwnd = Native.MakeNoActivate(this);
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GwlExStyle);
            Native.SetWindowLongPtr(_hwnd, Native.GwlExStyle, (nint)(ex | Native.WsExTransparent | Native.WsExLayered));
        };
    }

    /// <summary>The gradient from <paramref name="corner"/>'s point, as the mock draws it (pure, for the shots).</summary>
    internal static Brush Fill(Corner corner)
    {
        var origin = corner switch
        {
            Corner.TopLeft => new Point(0, 0),
            Corner.TopRight => new Point(1, 0),
            Corner.BottomLeft => new Point(0, 1),
            _ => new Point(1, 1),
        };
        var brush = new RadialGradientBrush(Color.FromArgb(0xBF, 0xB7, 0x9C, 0xFF), Color.FromArgb(0, 0xB7, 0x9C, 0xFF))
        {
            Center = origin, GradientOrigin = origin, RadiusX = 1, RadiusY = 1,
        };
        brush.Freeze();
        return brush;
    }

    public void Show(CornerSpot spot, double progress)
    {
        if (_corner != spot.Corner)
        {
            _corner = spot.Corner;
            _fill.Background = Fill(spot.Corner);
        }
        _fill.Opacity = 0.25 + 0.75 * progress;
        if (!IsVisible)
            base.Show();
        if (Native.Area(spot.Monitor) is not { } area)
            return;
        double side = Size * area.Scale;
        double left = spot.Corner is Corner.TopLeft or Corner.BottomLeft ? area.Monitor.Left : area.Monitor.Right - side;
        double top = spot.Corner is Corner.TopLeft or Corner.TopRight ? area.Monitor.Top : area.Monitor.Bottom - side;
        Native.Place(_hwnd, new Rect(left, top, side, side));
    }
}
