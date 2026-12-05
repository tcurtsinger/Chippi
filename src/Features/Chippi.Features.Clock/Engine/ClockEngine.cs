// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.Clock.Engine;

/// <summary>Days an alarm repeats on; none rings once.</summary>
[Flags]
public enum AlarmDays
{
    None = 0,
    Sunday = 1, Monday = 2, Tuesday = 4, Wednesday = 8, Thursday = 16, Friday = 32, Saturday = 64,
    Weekdays = Monday | Tuesday | Wednesday | Thursday | Friday,
    Weekend = Saturday | Sunday,
    Every = Weekdays | Weekend,
}

/// <summary>An alarm: its time of day (this PC's), label, repeat days, sound and snooze, and whether it's on.</summary>
public sealed record Alarm(Guid Id, int Hour, int Minute)
{
    public string Label { get; init; } = "Alarm";
    public AlarmDays Days { get; init; }
    public string Sound { get; init; } = ClockSounds.Default;
    public bool Snooze { get; init; } = true;
    public bool On { get; init; } = true;
}

/// <summary>A timer: running (<see cref="EndsAt"/>) or paused (<see cref="Left"/>). Saved by its end time, so a restart puts it back.</summary>
public sealed record ClockTimer(Guid Id, string Label, TimeSpan Duration)
{
    public DateTimeOffset? EndsAt { get; init; }
    public TimeSpan? Left { get; init; }
    public bool Running => EndsAt is not null;
}

/// <summary>A timer started before, offered again under the picker.</summary>
public sealed record RecentTimer(string Label, TimeSpan Duration);

/// <summary>The stopwatch: its running start, the time banked before it, and its laps (oldest first).</summary>
public sealed record StopwatchState
{
    public DateTimeOffset? StartedAt { get; init; }
    public TimeSpan Banked { get; init; }
    public IReadOnlyList<TimeSpan> Laps { get; init; } = [];
}

public enum PomodoroPhase { Focus, Break }

/// <summary>
/// Pomodoro: focus and break rounds (Focus 25 and Break 5 minutes by default, four rounds). <see cref="EndsAt"/> while it runs,
/// <see cref="Left"/> while paused; neither when it's off. The island's Timer page shows it; the Clock window doesn't.
/// </summary>
public sealed record PomodoroState
{
    public const int Rounds = 4;
    public TimeSpan Focus { get; init; } = TimeSpan.FromMinutes(25);
    public TimeSpan Break { get; init; } = TimeSpan.FromMinutes(5);
    public PomodoroPhase Phase { get; init; }
    /// <summary>1 to <see cref="Rounds"/>.</summary>
    public int Round { get; init; } = 1;
    public DateTimeOffset? EndsAt { get; init; }
    public TimeSpan? Left { get; init; }
    public bool On => EndsAt is not null || Left is not null;
    public bool Running => EndsAt is not null;
    public TimeSpan Length => Phase == PomodoroPhase.Focus ? Focus : Break;
}

/// <summary>What's ringing: an alarm (with Snooze if it allows it) or a timer, since when.</summary>
public sealed record Ringing(Guid Id, bool IsAlarm, string Time, string Label, bool CanSnooze, string Sound, DateTimeOffset Since);

/// <summary>Everything the engine keeps between runs: alarms, timers, recent timers, the stopwatch, and when it last looked.</summary>
public sealed record ClockState
{
    public IReadOnlyList<Alarm> Alarms { get; init; } = [];
    public IReadOnlyList<ClockTimer> Timers { get; init; } = [];
    public IReadOnlyList<RecentTimer> Recent { get; init; } = [];
    public StopwatchState Stopwatch { get; init; } = new();
    public PomodoroState Pomodoro { get; init; } = new();

    /// <summary>Snoozed alarms and when each rings again.</summary>
    public IReadOnlyDictionary<Guid, DateTimeOffset> Snoozed { get; init; } = new Dictionary<Guid, DateTimeOffset>();

    /// <summary>When the engine last checked: an alarm due between this and the next check that's later than its grace was missed.</summary>
    public DateTimeOffset? Checked { get; init; }
}

/// <summary>Windows' own alarm sounds (C:\Windows\Media\Alarm01–10.wav), by name.</summary>
public static class ClockSounds
{
    public const string Default = "Alarm01";

    public static IReadOnlyList<string> All { get; } = [.. Enumerable.Range(1, 10).Select(i => $"Alarm{i:00}")];

    /// <summary>"Alarm01" as the sheet shows it: "Alarm 01".</summary>
    public static string Name(string sound) => sound.StartsWith("Alarm", StringComparison.Ordinal) && sound.Length == 7 ? "Alarm " + sound[5..] : sound;
}

/// <summary>
/// Clock's engine (Shared/clock-brief.md): timers, the stopwatch and alarms on an injected clock, with no window and no timer of its own.
/// Whoever runs it calls <see cref="Check"/> at <see cref="NextDue"/> (one UI timer) and again after Windows' time-changed, resume and
/// time-zone events. An alarm due within <see cref="Grace"/> rings; one found later (the PC slept, Chippi was quit, the clock jumped)
/// is missed and announced once. Timers ring however late. A ringing sound stops after <see cref="RingFor"/>, leaving a notification.
/// </summary>
public sealed class ClockEngine
{
    public static readonly TimeSpan Grace = TimeSpan.FromMinutes(1);
    public static readonly TimeSpan RingFor = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan SnoozeFor = TimeSpan.FromMinutes(9);
    public const int MaxRecent = 6;

    private readonly TimeProvider _time;
    private readonly List<Ringing> _ringing = [];
    private ClockState _state;

    public ClockEngine(TimeProvider time, ClockState? state = null)
    {
        _time = time;
        _state = Validated(state ?? new ClockState());
    }

    public ClockState State => _state;

    public IReadOnlyList<Ringing> RingingNow => _ringing;

    public DateTimeOffset Now => _time.GetUtcNow();

    public TimeZoneInfo Zone => _time.LocalTimeZone;

    /// <summary>The state changed (save it, redraw).</summary>
    public event Action? Changed;

    /// <summary>Something started ringing: play its sound, grow the notch.</summary>
    public event Action<Ringing>? Rang;

    /// <summary>A ring ended (Stop, Snooze or its minute running out): stop its sound.</summary>
    public event Action<Ringing>? Hushed;

    /// <summary>A notification to leave: a missed alarm ("Missed 7:00 alarm") or a ring nobody answered.</summary>
    public event Action<string, string?>? Announce;

    // ---------- Alarms ----------

    public void SaveAlarm(Alarm alarm)
    {
        var alarms = _state.Alarms.ToList();
        int at = alarms.FindIndex(a => a.Id == alarm.Id);
        if (at >= 0)
            alarms[at] = alarm;
        else
            alarms.Add(alarm);
        Set(_state with { Alarms = [.. alarms.OrderBy(a => a.Hour * 60 + a.Minute)], Snoozed = Without(alarm.Id) });
    }

    public void DeleteAlarm(Guid id)
    {
        Hush(id);
        Set(_state with { Alarms = [.. _state.Alarms.Where(a => a.Id != id)], Snoozed = Without(id) });
    }

    public void Toggle(Guid id, bool on)
    {
        if (_state.Alarms.FirstOrDefault(a => a.Id == id) is { } alarm)
            SaveAlarm(alarm with { On = on });
    }

    /// <summary>When <paramref name="alarm"/> rings next after <paramref name="after"/>, in this PC's zone; null when it's off.</summary>
    public DateTimeOffset? NextRing(Alarm alarm, DateTimeOffset after)
    {
        if (_state.Snoozed.TryGetValue(alarm.Id, out var snoozed))
            return snoozed; // a snoozed one-off is off since its first ring, and still due
        return alarm.On ? Scheduled(alarm, after) : null;
    }

    // Its days and time alone, snooze aside.
    private DateTimeOffset? Scheduled(Alarm alarm, DateTimeOffset after)
    {
        var local = TimeZoneInfo.ConvertTime(after, Zone);
        for (int day = 0; day <= 7; day++)
        {
            var date = local.Date.AddDays(day);
            if (alarm.Days != AlarmDays.None && (alarm.Days & DayFlag(date.DayOfWeek)) == 0)
                continue;
            var wall = date.AddHours(alarm.Hour).AddMinutes(alarm.Minute);
            if (Zone.IsInvalidTime(wall))
                wall = wall.AddHours(1); // in the hour a clock change skips: when the clock comes back
            var at = new DateTimeOffset(wall, Zone.GetUtcOffset(wall));
            if (at > after)
                return at;
        }
        return null;
    }

    /// <summary>"Weekdays", "Mon, Wed, Fri", "Every day", or for a one-off "Today"/"Tomorrow".</summary>
    public string RepeatText(Alarm alarm)
    {
        if (alarm.Days == AlarmDays.Every)
            return "Every day";
        if (alarm.Days == AlarmDays.Weekdays)
            return "Weekdays";
        if (alarm.Days == AlarmDays.Weekend)
            return "Sat, Sun";
        if (alarm.Days == AlarmDays.None)
        {
            if (NextRing(alarm with { On = true }, Now) is not { } next)
                return "";
            var day = TimeZoneInfo.ConvertTime(next, Zone).Date;
            return day == TimeZoneInfo.ConvertTime(Now, Zone).Date ? "Today" : "Tomorrow";
        }
        DayOfWeek[] order = [DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday, DayOfWeek.Sunday];
        return string.Join(", ", order.Where(d => (alarm.Days & DayFlag(d)) != 0).Select(d => d.ToString()[..3]));
    }

    public static AlarmDays DayFlag(DayOfWeek day) => (AlarmDays)(1 << (int)day);

    // ---------- Timers ----------

    public ClockTimer StartTimer(TimeSpan duration, string? label = null)
    {
        label = string.IsNullOrWhiteSpace(label) ? "Timer" : label.Trim();
        var timer = new ClockTimer(Guid.NewGuid(), label, duration) { EndsAt = Now + duration };
        var recent = _state.Recent.Where(r => r != new RecentTimer(label, duration)).Prepend(new RecentTimer(label, duration)).Take(MaxRecent);
        Set(_state with { Timers = [.. _state.Timers, timer], Recent = [.. recent] });
        return timer;
    }

    public void Pause(Guid id) => Update(id, t => t.EndsAt is { } end ? t with { EndsAt = null, Left = Max(end - Now) } : t);

    public void Resume(Guid id) => Update(id, t => t.EndsAt is null ? t with { EndsAt = Now + (t.Left ?? t.Duration), Left = null } : t);

    public void Cancel(Guid id)
    {
        Hush(id);
        Set(_state with { Timers = [.. _state.Timers.Where(t => t.Id != id)] });
    }

    /// <summary>What's left on <paramref name="timer"/>, now.</summary>
    public TimeSpan Left(ClockTimer timer) => timer.EndsAt is { } end ? Max(end - Now) : timer.Left ?? timer.Duration;

    /// <summary>The running timer that ends first (the notch shows it).</summary>
    public ClockTimer? Soonest => _state.Timers.Where(t => t.Running).OrderBy(t => t.EndsAt).FirstOrDefault();

    // ---------- Stopwatch ----------

    public TimeSpan Elapsed => _state.Stopwatch.Banked + (_state.Stopwatch.StartedAt is { } start ? Max(Now - start) : TimeSpan.Zero);

    public bool StopwatchRunning => _state.Stopwatch.StartedAt is not null;

    public void StartStop()
    {
        var sw = _state.Stopwatch;
        Set(_state with
        {
            Stopwatch = sw.StartedAt is { } start ? sw with { StartedAt = null, Banked = sw.Banked + Max(Now - start) } : sw with { StartedAt = Now },
        });
    }

    /// <summary>Lap while running; Reset while stopped (the button's two faces).</summary>
    public void LapReset()
    {
        var sw = _state.Stopwatch;
        if (sw.StartedAt is null)
        {
            Set(_state with { Stopwatch = new StopwatchState() });
            return;
        }
        var lap = Elapsed - sw.Laps.Aggregate(TimeSpan.Zero, (a, b) => a + b);
        Set(_state with { Stopwatch = sw with { Laps = [.. sw.Laps, lap] } });
    }

    /// <summary>The lap running now (since the last Lap).</summary>
    public TimeSpan CurrentLap => Elapsed - _state.Stopwatch.Laps.Aggregate(TimeSpan.Zero, (a, b) => a + b);

    // ---------- Pomodoro ----------

    /// <summary>The id a Pomodoro ring carries.</summary>
    public static readonly Guid PomodoroId = new("5c0a1d0e-7a3b-4f0e-9c1d-506f6d6f646f");

    /// <summary>Focus, round 1, from now.</summary>
    public void StartPomodoro()
    {
        var p = _state.Pomodoro;
        Hush(PomodoroId);
        Set(_state with { Pomodoro = p with { Phase = PomodoroPhase.Focus, Round = 1, EndsAt = Now + p.Focus, Left = null } });
    }

    public void PausePomodoro()
    {
        if (_state.Pomodoro is { EndsAt: { } end } p)
            Set(_state with { Pomodoro = p with { EndsAt = null, Left = Max(end - Now) } });
    }

    public void ResumePomodoro()
    {
        if (_state.Pomodoro is { EndsAt: null, Left: { } left } p)
            Set(_state with { Pomodoro = p with { EndsAt = Now + left, Left = null } });
    }

    /// <summary>The next phase from now, without ringing; after the last focus, off.</summary>
    public void SkipPomodoro()
    {
        if (!_state.Pomodoro.On)
            return;
        Hush(PomodoroId);
        var next = Advance(_state.Pomodoro, Now);
        if (!_state.Pomodoro.Running && next.On)
            next = next with { EndsAt = null, Left = next.Length }; // paused stays paused
        Set(_state with { Pomodoro = next });
    }

    public void StopPomodoro()
    {
        Hush(PomodoroId);
        Set(_state with { Pomodoro = _state.Pomodoro with { Phase = PomodoroPhase.Focus, Round = 1, EndsAt = null, Left = null } });
    }

    /// <summary>Focus and Break lengths (1–120 min); a running phase keeps its own.</summary>
    public void SetPomodoroLengths(TimeSpan focus, TimeSpan brk) =>
        Set(_state with { Pomodoro = _state.Pomodoro with { Focus = Length(focus, 25), Break = Length(brk, 5) } });

    public TimeSpan PomodoroLeft => _state.Pomodoro is { EndsAt: { } end } ? Max(end - Now) : _state.Pomodoro.Left ?? _state.Pomodoro.Focus;

    /// <summary>The phase after this one and its length ("Break 5 min next"); null after the last focus or when off.</summary>
    public (PomodoroPhase Phase, TimeSpan Length)? PomodoroNext => _state.Pomodoro switch
    {
        { On: false } => null,
        { Phase: PomodoroPhase.Focus, Round: PomodoroState.Rounds } => null,
        { Phase: PomodoroPhase.Focus } p => (PomodoroPhase.Break, p.Break),
        var p => (PomodoroPhase.Focus, p.Focus),
    };

    // Focus n → Break n → Focus n+1; the last focus ends it. The next phase starts at `from`.
    private static PomodoroState Advance(PomodoroState p, DateTimeOffset from) => p switch
    {
        { Phase: PomodoroPhase.Focus, Round: >= PomodoroState.Rounds } => p with { Phase = PomodoroPhase.Focus, Round = 1, EndsAt = null, Left = null },
        { Phase: PomodoroPhase.Focus } => p with { Phase = PomodoroPhase.Break, EndsAt = from + p.Break, Left = null },
        _ => p with { Phase = PomodoroPhase.Focus, Round = p.Round + 1, EndsAt = from + p.Focus, Left = null },
    };

    private static TimeSpan Length(TimeSpan span, int fallback) =>
        span >= TimeSpan.FromMinutes(1) && span <= TimeSpan.FromMinutes(120) ? span : TimeSpan.FromMinutes(fallback);

    // ---------- Ringing ----------

    /// <summary>Snoozes an alarm that's ringing, for 9 minutes.</summary>
    public void Snooze(Guid id)
    {
        if (_ringing.FirstOrDefault(r => r.Id == id) is not { CanSnooze: true } ring)
            return;
        Hush(id);
        var snoozed = new Dictionary<Guid, DateTimeOffset>(_state.Snoozed) { [id] = Now + SnoozeFor };
        Set(_state with { Snoozed = snoozed });
    }

    /// <summary>Stops what's ringing: an alarm until its next day, a timer for good.</summary>
    public void Stop(Guid id)
    {
        if (_ringing.All(r => r.Id != id))
            return;
        Hush(id);
        Set(_state with { Timers = [.. _state.Timers.Where(t => t.Id != id)] });
    }

    /// <summary>When <see cref="Check"/> should next run: the next timer end, alarm, snooze or a ring's minute running out.</summary>
    public DateTimeOffset? NextDue()
    {
        var now = Now;
        var times = _state.Timers.Where(t => t.EndsAt is not null && _ringing.All(r => r.Id != t.Id)).Select(t => t.EndsAt!.Value)
            .Concat(_state.Alarms.Select(a => NextRing(a, now)).OfType<DateTimeOffset>())
            .Concat(_ringing.Select(r => r.Since + RingFor))
            .Concat(_state.Pomodoro.EndsAt is { } pomodoro ? [pomodoro] : []);
        return times.Any() ? times.Min() : null;
    }

    /// <summary>
    /// Rings what's due, announces alarms missed since the last check, ends rings past their minute. Call at <see cref="NextDue"/>, at start
    /// and after Windows' time-changed, resume and time-zone events.
    /// </summary>
    public void Check()
    {
        var now = Now;
        var since = _state.Checked ?? now - Grace; // the first check: an alarm of the last minute still rings
        if (since > now)
            since = now - Grace; // the clock went back: look at the last minute only
        bool changed = _state.Checked != now;

        foreach (var ring in _ringing.Where(r => now - r.Since >= RingFor).ToList())
        {
            Hush(ring.Id);
            Announce?.Invoke(ring.IsAlarm ? $"{ring.Time} alarm" : ring.Id == PomodoroId ? ring.Label : $"{ring.Label} done", ring.IsAlarm ? ring.Label : null);
            if (!ring.IsAlarm)
                _state = _state with { Timers = [.. _state.Timers.Where(t => t.Id != ring.Id)] };
            changed = true;
        }

        foreach (var timer in _state.Timers.Where(t => t.EndsAt is { } end && end <= now && _ringing.All(r => r.Id != t.Id)).ToList())
        {
            changed = true;
            Ring(new Ringing(timer.Id, false, "00:00", timer.Label, false, ClockSounds.Default, now));
        }

        if (_state.Pomodoro is { EndsAt: { } phaseEnd } pomodoro && phaseEnd <= now)
        {
            // Phases that ended while the PC slept or Chippi was quit pass silently, each from the last one's end; only one that ended
            // within the grace rings.
            changed = true;
            var ended = pomodoro;
            var p = pomodoro;
            while (p.EndsAt is { } end && end <= now)
            {
                ended = p;
                p = Advance(p, end);
            }
            _state = _state with { Pomodoro = p };
            if (now - ended.EndsAt!.Value <= Grace)
            {
                Hush(PomodoroId);
                string label = !p.On ? "Pomodoro done" : ended.Phase == PomodoroPhase.Focus ? "Focus done" : "Break done";
                Ring(new Ringing(PomodoroId, false, "00:00", label, false, ClockSounds.Default, now));
            }
        }

        var snoozed = new Dictionary<Guid, DateTimeOffset>(_state.Snoozed);
        var alarms = _state.Alarms.ToList();
        for (int i = 0; i < alarms.Count; i++)
        {
            var alarm = alarms[i];
            bool isSnoozed = snoozed.TryGetValue(alarm.Id, out var s);
            if ((!alarm.On && !isSnoozed) || _ringing.Any(r => r.Id == alarm.Id))
                continue;
            if (isSnoozed && now - s > Grace && alarm.Days != AlarmDays.None)
            {
                // A snooze that ran out while the PC slept or Chippi was quit is missed on its own; the days still ring.
                snoozed.Remove(alarm.Id);
                changed = true;
                Announce?.Invoke($"Missed {Time(s)} alarm", alarm.Label);
                isSnoozed = false;
                if (!alarm.On)
                    continue;
            }
            DateTimeOffset? due = isSnoozed ? s : Scheduled(alarm, since);
            if (due is not { } at || at > now)
                continue;
            // Every occurrence since the last check: only the latest counts, so a missed day never swallows today's on-time ring.
            DateTimeOffset? missed = null;
            if (!isSnoozed && alarm.Days != AlarmDays.None)
                while (Scheduled(alarm, at) is { } later && later <= now)
                {
                    missed = at;
                    at = later;
                }
            snoozed.Remove(alarm.Id);
            changed = true;
            if (alarm.Days == AlarmDays.None)
                alarms[i] = alarm with { On = false }; // a one-off rings once
            string time = Time(at);
            if (now - at <= Grace)
            {
                if (missed is { } earlier)
                    Announce?.Invoke($"Missed {Time(earlier)} alarm", alarm.Label);
                Ring(new Ringing(alarm.Id, true, time, alarm.Label, alarm.Snooze, alarm.Sound, now));
            }
            else
                Announce?.Invoke($"Missed {time} alarm", alarm.Label);
        }
        _state = _state with { Alarms = alarms, Snoozed = snoozed, Checked = now };
        if (changed)
            Changed?.Invoke();
    }

    /// <summary>"7:00 AM" in this PC's zone and the short time pattern of its culture.</summary>
    public string Time(DateTimeOffset at) => TimeZoneInfo.ConvertTime(at, Zone).ToString("t", System.Globalization.CultureInfo.CurrentCulture);

    private void Ring(Ringing ring)
    {
        _ringing.Add(ring);
        Rang?.Invoke(ring);
    }

    private void Hush(Guid id)
    {
        foreach (var ring in _ringing.Where(r => r.Id == id).ToList())
        {
            _ringing.Remove(ring);
            Hushed?.Invoke(ring);
        }
    }

    private void Update(Guid id, Func<ClockTimer, ClockTimer> change) =>
        Set(_state with { Timers = [.. _state.Timers.Select(t => t.Id == id ? change(t) : t)] });

    private IReadOnlyDictionary<Guid, DateTimeOffset> Without(Guid id) =>
        _state.Snoozed.Where(p => p.Key != id).ToDictionary(p => p.Key, p => p.Value);

    private void Set(ClockState state)
    {
        _state = state;
        Changed?.Invoke();
    }

    private static TimeSpan Max(TimeSpan span) => span < TimeSpan.Zero ? TimeSpan.Zero : span;

    // A hand-edited file can't break it: times in range, durations positive, at most 50 timers and 100 alarms.
    private static ClockState Validated(ClockState state) => state with
    {
        Alarms = [.. (state.Alarms ?? []).Where(a => a is not null && a.Hour is >= 0 and < 24 && a.Minute is >= 0 and < 60)
            .Select(a => a with { Label = a.Label ?? "Alarm", Sound = ClockSounds.All.Contains(a.Sound) ? a.Sound : ClockSounds.Default }).Take(100)],
        Timers = [.. (state.Timers ?? []).Where(t => t is not null && t.Duration > TimeSpan.Zero && t.Duration < TimeSpan.FromDays(1)).Take(50)],
        Recent = [.. (state.Recent ?? []).Where(r => r is not null && r.Duration > TimeSpan.Zero).Take(MaxRecent)],
        Stopwatch = state.Stopwatch ?? new StopwatchState(),
        Pomodoro = state.Pomodoro is { } p ? p with
        {
            Focus = Length(p.Focus, 25),
            Break = Length(p.Break, 5),
            Round = Math.Clamp(p.Round, 1, PomodoroState.Rounds),
            Phase = Enum.IsDefined(p.Phase) ? p.Phase : PomodoroPhase.Focus,
            Left = p.EndsAt is null && p.Left is { } l && l > TimeSpan.Zero && l <= TimeSpan.FromMinutes(120) ? l : null,
        } : new PomodoroState(),
        Snoozed = state.Snoozed ?? new Dictionary<Guid, DateTimeOffset>(),
    };
}
