// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using Chippi.Core.Notifications;
using Chippi.Features.Clock.Engine;
using Chippi.Features.Clock.Views;
using Chippi.UI.Controls;
using Microsoft.Win32;

namespace Chippi.Features.Clock;

/// <summary>
/// Clock: the macOS shell's clock (Shared/clock-brief.md). The engine runs here, not in the window: alarms and timers ring with the window
/// closed. One UI timer is set for the next thing due, rechecked on Windows' time-changed and resume events; nothing wakes the PC. A
/// running timer or stopwatch shows in the notch; a ring grows the notch to its page with Snooze and Stop, without taking the keyboard.
/// </summary>
public sealed class ClockModule : IFeatureModule
{
    public const string Id = "clock";

    /// <summary>Brings the window to the front, or opens it.</summary>
    public const string OpenCommand = "clock/open";

    /// <summary>The window's AppUserModelID.</summary>
    public const string AppId = "Chippi.Clock";

    /// <summary>The notch's ringing page (not on the island's home).</summary>
    public const string RingingTile = "clock/ringing";

    /// <summary>The notch's at-rest line for a running timer or the stopwatch.</summary>
    public const string ActivityKey = "clock/running";

    public const string NoticeKind = "alarms";

    private static readonly TimeSpan SaveChecked = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time;
    private readonly Func<IClockSound> _sound;
    private ModuleContext? _context;
    private ClockSettings _settings = new();
    private ClockEngine? _engine;
    private IClockSound? _player;
    private DispatcherTimer? _due, _second;
    private ClockWindow? _window;
    private RingingView? _ringing;
    private DateTimeOffset _savedChecked;
    private bool _openedRinging;

    public ClockModule() : this(TimeProvider.System, () => new WindowsClockSound()) { }

    /// <param name="time">The clock; tests pass a fake.</param>
    /// <param name="sound">What rings: dev profiles and tests pass a silent one.</param>
    public ClockModule(TimeProvider time, Func<IClockSound> sound)
    {
        _time = time;
        _sound = sound;
    }

    public FeatureDescriptor Descriptor { get; } = new(Id, "Clock", "World clock, alarms, stopwatch and timers", FeatureGroup.Desktop)
    {
        Icon = nameof(LucideIcons.Clock),
        Presets = PresetMembership.PowerUser,
    };

    public bool IsRunning => _context is not null;

    internal ClockEngine? Engine => _engine;

    internal ClockSettings Settings => _settings;

    internal RingingView? Ringing => _ringing;

    /// <summary>Stands in for opening the notch page (tests): true as if it opened.</summary>
    internal Func<string, bool>? OpenPageForTests { get; set; }

    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _context = context;
        _settings = context.Settings.Get<ClockSettings>().Validated();
        _player = _sound();
        var engine = _engine = new ClockEngine(_time, _settings.State);
        _savedChecked = _settings.State.Checked ?? DateTimeOffset.MinValue;
        context.Notifier.Declare([new NoticeKind(NoticeKind, "Alarms", NoticePlaces.Windows)]);
        _ringing = new RingingView(r => engine.Snooze(r.Id), r => engine.Stop(r.Id));
        context.Ui.AddIslandTile(new IslandTileSpec(RingingTile, "Clock", nameof(LucideIcons.Clock), 995, 0, () => _ringing!) { OnHome = false });
        context.Ui.AddCommands(() =>
        [
            new ChippiCommand(OpenCommand, "Clock", nameof(LucideIcons.Clock), () => { Open(); return Task.CompletedTask; })
                { Words = "clock alarm timer stopwatch world time", Detail = "App" },
        ]);
        engine.Changed += OnChanged;
        engine.Rang += OnRang;
        engine.Hushed += OnHushed;
        engine.Announce += (title, body) => context.Notifier.Show(new Notice(NoticeKind, title) { Body = body });
        _due = new DispatcherTimer { IsEnabled = false };
        _due.Tick += (_, _) => Check();
        _second = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _second.Tick += (_, _) => Running();
        SystemEvents.TimeChanged += OnTimeChanged;
        SystemEvents.PowerModeChanged += OnPower;
        Check(); // at start: missed alarms from while Chippi was quit, timers that ended
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        SystemEvents.TimeChanged -= OnTimeChanged;
        SystemEvents.PowerModeChanged -= OnPower;
        _due?.Stop();
        _second?.Stop();
        _player?.Stop();
        if (_engine is { } engine)
        {
            engine.Changed -= OnChanged;
            engine.Rang -= OnRang;
            engine.Hushed -= OnHushed;
            Save(_settings with { State = engine.State });
        }
        _window?.Close();
        _window = null;
        _context?.Island.Clear(ActivityKey);
        _context = null;
        _engine = null;
        return Task.CompletedTask;
    }

    /// <summary>The command: the window to the front, or a new one, on <paramref name="tab"/> when given.</summary>
    public void Open(ClockTab? tab = null)
    {
        if (_context is null || _engine is not { } engine)
            return;
        if (_window is { } shown)
        {
            if (shown.WindowState == WindowState.Minimized)
                shown.WindowState = WindowState.Normal;
            if (tab is { } t)
                shown.ShowTab(t);
            shown.Activate();
            return;
        }
        if (tab is { } first)
            _settings = _settings with { Tab = first };
        var window = _window = new ClockWindow(engine, () => _settings, Save);
        window.SourceInitialized += (_, _) => WindowAppId.Set(new WindowInteropHelper(window).Handle, AppId);
        window.Closed += (_, _) =>
        {
            if (_window == window)
                _window = null;
        };
        window.Show();
        window.Activate();
    }

    private void OnTimeChanged(object? sender, EventArgs e)
    {
        TimeZoneInfo.ClearCachedData(); // a new zone takes effect for the next ring
        Dispatch(Check);
    }

    private void OnPower(object? sender, PowerModeChangedEventArgs e)
    {
        if (e.Mode == PowerModes.Resume)
            Dispatch(Check);
    }

    private void Dispatch(Action action)
    {
        if (_due?.Dispatcher is { } dispatcher)
            dispatcher.BeginInvoke(() => { if (_engine is not null) action(); });
    }

    /// <summary>Rings what's due, then sets the one timer for the next thing.</summary>
    internal void Check()
    {
        if (_engine is not { } engine)
            return;
        engine.Check();
        if (engine.State.Checked is { } at && at - _savedChecked >= SaveChecked)
            Save(_settings with { State = engine.State });
        Arm();
    }

    private void Arm()
    {
        if (_engine is not { } engine || _due is null || _second is null)
            return;
        _due.Stop();
        if (engine.NextDue() is { } next)
        {
            var wait = next - engine.Now;
            // At most an hour at a time: a long wait is rechecked, so a clock that drifted can't make it late.
            _due.Interval = wait < TimeSpan.FromMilliseconds(20) ? TimeSpan.FromMilliseconds(20) : wait > TimeSpan.FromHours(1) ? TimeSpan.FromHours(1) : wait;
            _due.Start();
        }
        bool running = engine.Soonest is not null || engine.StopwatchRunning || engine.State.Pomodoro.Running;
        if (running && !_second.IsEnabled)
            _second.Start();
        else if (!running)
            _second.Stop();
        Running();
    }

    /// <summary>The notch at rest: the time left on the timer (or Pomodoro phase) that ends first, else the running stopwatch.</summary>
    private void Running()
    {
        if (_context is not { } context || _engine is not { } engine)
            return;
        if (engine.State.Pomodoro is { EndsAt: { } phaseEnd } pomodoro && (engine.Soonest?.EndsAt is not { } timerEnd || phaseEnd <= timerEnd))
            context.Island.Publish(new IslandActivity(ActivityKey, IslandActivityKind.Timer, ClockParts.Span(engine.PomodoroLeft), pomodoro.Phase.ToString())
            {
                Icon = nameof(LucideIcons.Timer),
                Progress = 1 - engine.PomodoroLeft.TotalMilliseconds / pomodoro.Length.TotalMilliseconds,
            });
        else if (engine.Soonest is { } timer)
            context.Island.Publish(new IslandActivity(ActivityKey, IslandActivityKind.Timer, ClockParts.Span(engine.Left(timer)), timer.Label)
            {
                Icon = nameof(LucideIcons.Timer),
                Progress = 1 - engine.Left(timer).TotalMilliseconds / timer.Duration.TotalMilliseconds,
                Clicked = () => Open(ClockTab.Timers),
            });
        else if (engine.StopwatchRunning)
            context.Island.Publish(new IslandActivity(ActivityKey, IslandActivityKind.Timer, ClockParts.Span(engine.Elapsed).TrimStart('0', ':') is { Length: > 0 } t ? ClockParts.Span(engine.Elapsed) : "00:00", "Stopwatch")
            {
                Icon = nameof(LucideIcons.Timer),
                Clicked = () => Open(ClockTab.Stopwatch),
            });
        else
            context.Island.Clear(ActivityKey);
    }

    private void OnChanged()
    {
        if (_engine is { } engine)
        {
            Save(_settings with { State = engine.State });
            Arm();
        }
    }

    private void OnRang(Ringing ring)
    {
        _player?.Play(ring.Sound);
        _ringing?.Show(ring);
        bool opened = OpenPageForTests?.Invoke(RingingTile) ?? _context?.TryOpenIslandPage(RingingTile) == true;
        _openedRinging |= opened;
        if (!opened)
            Log.Info("Clock: the notch couldn't show the ring; its notification follows when it ends");
    }

    private void OnHushed(Ringing ring)
    {
        if (_engine is not { } engine)
            return;
        if (engine.RingingNow.FirstOrDefault() is { } next)
        {
            _player?.Play(next.Sound);
            _ringing?.Show(next);
            return;
        }
        _player?.Stop();
        if (_openedRinging)
        {
            _openedRinging = false;
            if (OpenPageForTests is null)
                _context?.CloseIsland();
        }
    }

    private void Save(ClockSettings settings)
    {
        _settings = settings;
        if (settings.State.Checked is { } at)
            _savedChecked = at;
        try { _context?.Settings.Save(settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn("Clock: saving failed", ex);
        }
    }
}
