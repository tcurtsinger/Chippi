// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Globalization;
using System.IO;
using Chippi.Features.Clock.Engine;

namespace Chippi.Features.Clock.Tests;

/// <summary>A clock that only moves when the test moves it, in a fixed zone.</summary>
internal sealed class FakeTime(DateTimeOffset now, TimeZoneInfo zone) : TimeProvider
{
    public DateTimeOffset Utc { get; set; } = now.ToUniversalTime();
    public override DateTimeOffset GetUtcNow() => Utc;
    public override TimeZoneInfo LocalTimeZone => zone;
    public void Advance(TimeSpan by) => Utc += by;

    public static TimeZoneInfo Denver => TimeZoneInfo.FindSystemTimeZoneById("America/Denver");

    /// <summary>A Wednesday morning in Denver (2026-12-02 06:00 local).</summary>
    public static FakeTime Morning() => new(new DateTimeOffset(2026, 12, 2, 6, 0, 0, TimeSpan.FromHours(-7)), Denver);
}

public sealed class EngineTests
{
    private static (ClockEngine Engine, FakeTime Time, List<string> Said, List<Ringing> Rang) Make(ClockState? state = null, FakeTime? time = null)
    {
        time ??= FakeTime.Morning();
        var engine = new ClockEngine(time, state);
        var said = new List<string>();
        var rang = new List<Ringing>();
        engine.Announce += (title, _) => said.Add(title);
        engine.Rang += rang.Add;
        return (engine, time, said, rang);
    }

    [Fact]
    public void A_timer_runs_pauses_resumes_and_rings_at_its_end()
    {
        var (engine, time, _, rang) = Make();
        var timer = engine.StartTimer(TimeSpan.FromMinutes(10), "Pasta");
        Assert.Equal(time.Utc + TimeSpan.FromMinutes(10), engine.NextDue());
        time.Advance(TimeSpan.FromMinutes(4));
        engine.Pause(timer.Id);
        Assert.Equal(TimeSpan.FromMinutes(6), engine.Left(engine.State.Timers[0]));
        time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(TimeSpan.FromMinutes(6), engine.Left(engine.State.Timers[0])); // paused, nothing moves
        Assert.Null(engine.NextDue());
        engine.Resume(timer.Id);
        time.Advance(TimeSpan.FromMinutes(6));
        engine.Check();
        var ring = Assert.Single(rang);
        Assert.Equal("Pasta", ring.Label);
        Assert.False(ring.CanSnooze);
        engine.Stop(ring.Id);
        Assert.Empty(engine.State.Timers);
        Assert.Empty(engine.RingingNow);
        Assert.Equal(new RecentTimer("Pasta", TimeSpan.FromMinutes(10)), Assert.Single(engine.State.Recent));
    }

    [Fact]
    public void Several_timers_run_and_the_soonest_is_the_notchs()
    {
        var (engine, _, _, _) = Make();
        engine.StartTimer(TimeSpan.FromMinutes(10), "Pasta");
        var tea = engine.StartTimer(TimeSpan.FromMinutes(4), "Tea");
        Assert.Equal(tea.Id, engine.Soonest!.Id);
        Assert.Equal(2, engine.State.Recent.Count);
        engine.StartTimer(TimeSpan.FromMinutes(10), "Pasta");
        Assert.Equal(["Pasta", "Tea"], engine.State.Recent.Select(r => r.Label)); // a repeat moves to the front, once
    }

    [Fact]
    public void A_restart_puts_running_timers_back_by_their_end_and_rings_one_that_ended_while_quit()
    {
        var (engine, time, _, _) = Make();
        engine.StartTimer(TimeSpan.FromMinutes(10), "Pasta");
        engine.StartTimer(TimeSpan.FromMinutes(30), "Laundry");
        var saved = engine.State;
        time.Advance(TimeSpan.FromMinutes(15)); // Chippi was quit for 15 minutes
        var (again, _, _, rang) = Make(saved, time);
        Assert.Equal(TimeSpan.FromMinutes(15), again.Left(again.State.Timers.Single(t => t.Label == "Laundry")));
        again.Check();
        Assert.Equal("Pasta", Assert.Single(rang).Label);
    }

    [Fact]
    public void An_alarm_rings_on_time_and_snoozes_nine_minutes()
    {
        var (engine, time, said, rang) = Make();
        var alarm = new Alarm(Guid.NewGuid(), 6, 30) { Label = "Wake up", Days = AlarmDays.Weekdays };
        engine.SaveAlarm(alarm);
        engine.Check();
        Assert.Equal(time.Utc + TimeSpan.FromMinutes(30), engine.NextDue());
        time.Advance(TimeSpan.FromMinutes(30));
        engine.Check();
        var ring = Assert.Single(rang);
        Assert.True(ring.CanSnooze);
        Assert.Equal(new DateTime(2026, 12, 2, 6, 30, 0).ToString("t", CultureInfo.CurrentCulture), ring.Time);
        engine.Snooze(ring.Id);
        Assert.Equal(time.Utc + ClockEngine.SnoozeFor, engine.NextDue());
        time.Advance(ClockEngine.SnoozeFor);
        engine.Check();
        Assert.Equal(2, rang.Count);
        engine.Stop(alarm.Id);
        engine.Check();
        Assert.Equal(2, rang.Count); // stopped: it doesn't come back today
        Assert.True(engine.State.Alarms[0].On); // a repeating alarm stays on
        Assert.Equal(new DateTimeOffset(2026, 12, 3, 6, 30, 0, TimeSpan.FromHours(-7)), engine.NextRing(engine.State.Alarms[0], time.Utc));
        Assert.Empty(said);
    }

    [Fact]
    public void A_snoozed_one_off_alarm_rings_again_at_its_snooze_even_after_a_restart_then_stays_off()
    {
        var (engine, time, said, rang) = Make();
        var alarm = new Alarm(Guid.NewGuid(), 6, 30) { Label = "Flight" };
        engine.SaveAlarm(alarm);
        engine.Check();
        time.Advance(TimeSpan.FromMinutes(30));
        engine.Check();
        engine.Snooze(Assert.Single(rang).Id);
        Assert.False(engine.State.Alarms[0].On); // a one-off turns off at its first ring
        Assert.Equal(time.Utc + ClockEngine.SnoozeFor, engine.NextDue());
        var saved = engine.State;
        var (later, _, laterSaid, laterRang) = Make(saved, time);
        later.Check();
        Assert.Empty(laterRang);
        Assert.Equal(time.Utc + ClockEngine.SnoozeFor, later.NextDue());
        time.Advance(ClockEngine.SnoozeFor);
        later.Check();
        Assert.Equal("Flight", Assert.Single(laterRang).Label);
        later.Stop(alarm.Id);
        time.Advance(TimeSpan.FromDays(2));
        later.Check();
        Assert.Single(laterRang);
        Assert.False(later.State.Alarms[0].On);
        Assert.Null(later.NextDue());
        Assert.Empty(said);
        Assert.Empty(laterSaid);
    }

    [Fact]
    public void A_missed_day_is_announced_and_todays_alarm_still_rings_on_time()
    {
        // Quit Monday evening, started Wednesday at 7:00: Tuesday's 7:00 was missed, Wednesday's rings.
        var monday = new FakeTime(new DateTimeOffset(2026, 11, 30, 19, 0, 0, TimeSpan.FromHours(-7)), FakeTime.Denver);
        var (engine, time, _, _) = Make(time: monday);
        engine.SaveAlarm(new Alarm(Guid.NewGuid(), 7, 0) { Label = "Gym", Days = AlarmDays.Weekdays });
        engine.Check();
        var saved = engine.State;
        time.Utc = new DateTimeOffset(2026, 12, 2, 7, 0, 0, TimeSpan.FromHours(-7)).ToUniversalTime();
        var (later, _, said, rang) = Make(saved, time);
        later.Check();
        Assert.Equal("Gym", Assert.Single(rang).Label);
        Assert.Equal($"Missed {new DateTime(2026, 12, 1, 7, 0, 0).ToString("t", CultureInfo.CurrentCulture)} alarm", Assert.Single(said));
        time.Advance(TimeSpan.FromSeconds(20));
        later.Check();
        Assert.Single(rang);
        Assert.Single(said);
    }

    [Fact]
    public void A_snooze_that_ran_out_while_quit_is_missed_and_the_next_days_alarm_still_rings()
    {
        // Tuesday's 7:00 rang and was snoozed; Chippi was quit before 7:09 and started Wednesday at 7:00.
        var tuesday = new FakeTime(new DateTimeOffset(2026, 12, 1, 6, 59, 0, TimeSpan.FromHours(-7)), FakeTime.Denver);
        var (engine, time, _, rang) = Make(time: tuesday);
        var alarm = new Alarm(Guid.NewGuid(), 7, 0) { Label = "Gym", Days = AlarmDays.Weekdays };
        engine.SaveAlarm(alarm);
        engine.Check();
        time.Advance(TimeSpan.FromMinutes(1));
        engine.Check();
        engine.Snooze(Assert.Single(rang).Id);
        time.Advance(TimeSpan.FromMinutes(3));
        engine.Check();
        var saved = engine.State;
        time.Utc = new DateTimeOffset(2026, 12, 2, 7, 0, 0, TimeSpan.FromHours(-7)).ToUniversalTime();
        var (later, _, said, laterRang) = Make(saved, time);
        later.Check();
        Assert.Equal("Gym", Assert.Single(laterRang).Label);
        Assert.Equal($"Missed {new DateTime(2026, 12, 1, 7, 9, 0).ToString("t", CultureInfo.CurrentCulture)} alarm", Assert.Single(said));
        Assert.Empty(later.State.Snoozed);
        time.Advance(TimeSpan.FromSeconds(20));
        later.Check();
        Assert.Single(laterRang);
        Assert.Single(said);
    }

    [Fact]
    public void A_one_off_alarm_turns_off_after_ringing_and_repeat_days_skip_the_weekend()
    {
        var (engine, time, _, rang) = Make();
        var once = new Alarm(Guid.NewGuid(), 7, 0) { Label = "Once" };
        engine.SaveAlarm(once);
        Assert.Equal("Today", engine.RepeatText(once));
        time.Advance(TimeSpan.FromHours(1));
        engine.Check();
        Assert.Single(rang);
        Assert.False(engine.State.Alarms[0].On);
        // Friday 9:00 → a weekday alarm's next ring is Monday.
        var weekday = new Alarm(Guid.NewGuid(), 9, 0) { Days = AlarmDays.Weekdays };
        var friday = new DateTimeOffset(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(-7));
        Assert.Equal(new DateTimeOffset(2026, 12, 7, 9, 0, 0, TimeSpan.FromHours(-7)), engine.NextRing(weekday, friday));
        Assert.Equal("Mon, Wed, Fri", engine.RepeatText(weekday with { Days = AlarmDays.Monday | AlarmDays.Wednesday | AlarmDays.Friday }));
    }

    [Fact]
    public void An_alarm_due_while_the_pc_slept_is_missed_once_not_rung()
    {
        var (engine, time, said, rang) = Make();
        engine.SaveAlarm(new Alarm(Guid.NewGuid(), 6, 30) { Label = "Wake up", Days = AlarmDays.Every });
        engine.Check();
        time.Advance(TimeSpan.FromDays(3)); // asleep over three 6:30s
        engine.Check();
        Assert.Empty(rang);
        Assert.Equal($"Missed {new DateTime(2026, 12, 2, 6, 30, 0).ToString("t", CultureInfo.CurrentCulture)} alarm", Assert.Single(said));
        engine.Check();
        Assert.Single(said);
    }

    [Fact]
    public void An_alarm_missed_while_chippi_was_quit_is_announced_at_the_next_start()
    {
        var (engine, time, _, _) = Make();
        engine.SaveAlarm(new Alarm(Guid.NewGuid(), 6, 30) { Label = "Wake up" });
        engine.Check();
        var saved = engine.State;
        time.Advance(TimeSpan.FromHours(2));
        var (again, _, said, rang) = Make(saved, time);
        again.Check();
        Assert.Empty(rang);
        Assert.Single(said);
        Assert.False(again.State.Alarms[0].On);
    }

    [Fact]
    public void A_clock_jumping_forward_past_an_alarm_misses_it_and_back_rings_nothing_twice()
    {
        var (engine, time, said, rang) = Make();
        engine.SaveAlarm(new Alarm(Guid.NewGuid(), 6, 10) { Days = AlarmDays.Every });
        engine.Check();
        time.Advance(TimeSpan.FromMinutes(30)); // Windows' time changed by half an hour
        engine.Check();
        Assert.Single(said);
        time.Advance(TimeSpan.FromMinutes(-30)); // and back
        engine.Check();
        time.Advance(TimeSpan.FromMinutes(10));
        engine.Check();
        Assert.Single(rang); // back at 6:10 it rings, once
        engine.Check();
        Assert.Single(rang);
    }

    [Fact]
    public void A_ring_nobody_answers_stops_after_a_minute_and_leaves_a_notification()
    {
        var (engine, time, said, rang) = Make();
        var hushed = new List<Ringing>();
        engine.Hushed += hushed.Add;
        engine.StartTimer(TimeSpan.FromMinutes(4), "Tea");
        time.Advance(TimeSpan.FromMinutes(4));
        engine.Check();
        Assert.Single(rang);
        Assert.Equal(time.Utc + ClockEngine.RingFor, engine.NextDue());
        time.Advance(ClockEngine.RingFor);
        engine.Check();
        Assert.Single(hushed);
        Assert.Equal("Tea done", Assert.Single(said));
        Assert.Empty(engine.State.Timers);
    }

    [Fact]
    public void Alarms_follow_daylight_saving_in_this_pcs_zone()
    {
        // 2027-03-14: Denver springs forward at 2:00. A 2:30 alarm rings at 3:00 MDT; a 7:00 alarm keeps its wall time.
        var time = new FakeTime(new DateTimeOffset(2027, 3, 14, 0, 0, 0, TimeSpan.FromHours(-7)), FakeTime.Denver);
        var (engine, _, _, _) = Make(time: time);
        Assert.Equal(new DateTimeOffset(2027, 3, 14, 3, 30, 0, TimeSpan.FromHours(-6)), engine.NextRing(new Alarm(Guid.NewGuid(), 2, 30), time.Utc));
        Assert.Equal(new DateTimeOffset(2027, 3, 14, 7, 0, 0, TimeSpan.FromHours(-6)), engine.NextRing(new Alarm(Guid.NewGuid(), 7, 0), time.Utc));
    }

    [Fact]
    public void The_stopwatch_laps_and_resets()
    {
        var (engine, time, _, _) = Make();
        engine.StartStop();
        time.Advance(TimeSpan.FromSeconds(47.33));
        engine.LapReset();
        time.Advance(TimeSpan.FromSeconds(41.18));
        engine.LapReset();
        Assert.Equal([TimeSpan.FromSeconds(47.33), TimeSpan.FromSeconds(41.18)], engine.State.Stopwatch.Laps);
        time.Advance(TimeSpan.FromSeconds(5));
        Assert.Equal(TimeSpan.FromSeconds(5), engine.CurrentLap);
        engine.StartStop();
        time.Advance(TimeSpan.FromHours(1));
        Assert.Equal(TimeSpan.FromSeconds(93.51), engine.Elapsed);
        engine.LapReset(); // stopped: Reset
        Assert.Equal(TimeSpan.Zero, engine.Elapsed);
        Assert.Empty(engine.State.Stopwatch.Laps);
    }

    [Fact]
    public void Pomodoro_runs_four_focus_rounds_with_breaks_between_and_rings_each_end()
    {
        var (engine, time, said, rang) = Make();
        engine.StartPomodoro();
        Assert.Equal((PomodoroPhase.Focus, 1), (engine.State.Pomodoro.Phase, engine.State.Pomodoro.Round));
        Assert.Equal((PomodoroPhase.Break, TimeSpan.FromMinutes(5)), engine.PomodoroNext);
        Assert.Equal(time.Utc + TimeSpan.FromMinutes(25), engine.NextDue());
        var labels = new List<string>();
        for (int round = 1; round <= 4; round++)
        {
            time.Advance(TimeSpan.FromMinutes(25));
            engine.Check();
            labels.Add(rang[^1].Label);
            engine.Stop(ClockEngine.PomodoroId);
            if (round == 4)
                break;
            Assert.Equal((PomodoroPhase.Break, round), (engine.State.Pomodoro.Phase, engine.State.Pomodoro.Round));
            Assert.Equal(TimeSpan.FromMinutes(5), engine.PomodoroLeft); // the break starts at the focus's end
            time.Advance(TimeSpan.FromMinutes(5));
            engine.Check();
            labels.Add(rang[^1].Label);
            engine.Stop(ClockEngine.PomodoroId);
            Assert.Equal((PomodoroPhase.Focus, round + 1), (engine.State.Pomodoro.Phase, engine.State.Pomodoro.Round));
        }
        Assert.Equal(["Focus done", "Break done", "Focus done", "Break done", "Focus done", "Break done", "Pomodoro done"], labels);
        Assert.False(engine.State.Pomodoro.On);
        Assert.Null(engine.NextDue());
        Assert.Empty(said);
        Assert.All(rang, r => Assert.False(r.CanSnooze));
    }

    [Fact]
    public void Pomodoro_pauses_skips_and_stops()
    {
        var (engine, time, _, rang) = Make();
        engine.SetPomodoroLengths(TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(10));
        engine.StartPomodoro();
        time.Advance(TimeSpan.FromMinutes(20));
        engine.PausePomodoro();
        time.Advance(TimeSpan.FromHours(2));
        Assert.Equal(TimeSpan.FromMinutes(30), engine.PomodoroLeft);
        Assert.Null(engine.NextDue());
        engine.SkipPomodoro(); // paused stays paused, on the break's full length
        Assert.Equal((PomodoroPhase.Break, 1), (engine.State.Pomodoro.Phase, engine.State.Pomodoro.Round));
        Assert.Equal(TimeSpan.FromMinutes(10), engine.PomodoroLeft);
        Assert.False(engine.State.Pomodoro.Running);
        engine.ResumePomodoro();
        engine.SkipPomodoro();
        Assert.Equal((PomodoroPhase.Focus, 2), (engine.State.Pomodoro.Phase, engine.State.Pomodoro.Round));
        Assert.Equal(time.Utc + TimeSpan.FromMinutes(50), engine.NextDue());
        Assert.Empty(rang); // Skip never rings
        engine.StopPomodoro();
        Assert.False(engine.State.Pomodoro.On);
        Assert.Equal(TimeSpan.FromMinutes(50), engine.State.Pomodoro.Focus); // lengths stay
        engine.SetPomodoroLengths(TimeSpan.Zero, TimeSpan.FromHours(5));
        Assert.Equal((TimeSpan.FromMinutes(25), TimeSpan.FromMinutes(5)), (engine.State.Pomodoro.Focus, engine.State.Pomodoro.Break));
    }

    [Fact]
    public void Pomodoro_phases_that_ended_while_quit_pass_silently_and_it_carries_on_in_step()
    {
        var (engine, time, _, _) = Make();
        engine.StartPomodoro();
        var state = engine.State;
        time.Advance(TimeSpan.FromMinutes(25 + 5 + 10)); // round 1's focus and break are over; round 2's focus is 10 minutes in
        var (later, _, said, rang) = Make(state, time);
        later.Check();
        Assert.Empty(rang);
        Assert.Empty(said);
        Assert.Equal((PomodoroPhase.Focus, 2), (later.State.Pomodoro.Phase, later.State.Pomodoro.Round));
        Assert.Equal(TimeSpan.FromMinutes(15), later.PomodoroLeft);
        time.Advance(TimeSpan.FromMinutes(15) + TimeSpan.FromSeconds(30)); // within the grace: it still rings
        later.Check();
        Assert.Equal("Focus done", Assert.Single(rang).Label);
        time.Advance(ClockEngine.RingFor);
        later.Check();
        Assert.Equal("Focus done", Assert.Single(said)); // its notification, not "Focus done done"
    }

    [Fact]
    public void A_hand_edited_state_is_cleaned()
    {
        var (engine, _, _, _) = Make(new ClockState
        {
            Alarms = [new Alarm(Guid.NewGuid(), 25, 0), new Alarm(Guid.NewGuid(), 7, 0) { Sound = "nope" }],
            Timers = [new ClockTimer(Guid.NewGuid(), "x", TimeSpan.FromSeconds(-1))],
        });
        Assert.Equal(ClockSounds.Default, Assert.Single(engine.State.Alarms).Sound);
        Assert.Empty(engine.State.Timers);
    }

    [Fact]
    public void Cities_are_found_by_any_word_biggest_first_and_every_zone_is_known()
    {
        var cities = Cities.BuiltIn;
        Assert.InRange(cities.Count, 5000, 8000);
        Assert.Equal("New York City", cities.Search("new y")[0].Name);
        Assert.Equal("America/Denver", cities.Search("denver")[0].Zone);
        Assert.Contains(cities.Search("sao paulo"), c => c.Name == "São Paulo");
        Assert.Equal("Tokyo", cities.Search("tokyo japan")[0].Name);
        Assert.Empty(cities.Search("zzzz"));
        var unknown = cities.All.Select(c => c.Zone).Distinct().Where(z => WorldTime.Zone(z) is null).ToList();
        Assert.True(unknown.Count == 0, string.Join(", ", unknown));
    }

    [Fact]
    public void World_labels_say_the_day_and_offset()
    {
        var now = new DateTimeOffset(2026, 12, 2, 12, 14, 0, TimeSpan.FromHours(-7)); // noon in Denver
        var here = FakeTime.Denver;
        Assert.Equal("Today, +2 h", WorldTime.Label(WorldTime.Zone("America/New_York")!, here, now));
        Assert.Equal("Tomorrow, +16 h", WorldTime.Label(WorldTime.Zone("Asia/Tokyo")!, here, now));
        Assert.Equal("Today, −3 h", WorldTime.Label(WorldTime.Zone("Pacific/Honolulu")!, here, now));
        Assert.Equal("Tomorrow, +12:30 h", WorldTime.Label(WorldTime.Zone("Asia/Kolkata")!, here, now));
        Assert.Equal("Today, same time", WorldTime.Label(here, here, now));
        Assert.True(WorldTime.Night(WorldTime.In(WorldTime.Zone("Asia/Tokyo")!, now)));
    }

    [Fact]
    public void City_search_is_quick_over_the_whole_list()
    {
        var cities = Cities.BuiltIn;
        var watch = Stopwatch.StartNew();
        foreach (var query in new[] { "s", "sa", "san", "san ", "san f", "san fr", "l", "lo", "lon", "lond" })
            cities.Search(query);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"{watch.Elapsed.TotalMilliseconds} ms for 10 keystrokes");
        if (Environment.GetEnvironmentVariable("CHIPPI_CLOCK_TIMINGS") is { Length: > 0 } report)
        {
            var times = new List<double>();
            foreach (var query in new[] { "s", "sa", "san", "san ", "san f", "san fr", "l", "lo", "lon", "lond", "t", "to", "tok", "toky" })
            {
                watch.Restart();
                cities.Search(query);
                times.Add(watch.Elapsed.TotalMilliseconds);
            }
            File.AppendAllLines(report, [$"City search over {cities.Count} cities, 14 keystrokes: median {times.Order().ElementAt(7):0.00} ms, max {times.Max():0.00} ms"]);
        }
    }
}
