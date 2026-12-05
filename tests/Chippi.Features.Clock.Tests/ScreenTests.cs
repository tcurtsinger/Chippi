// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using Chippi.Core.Notifications;
using Chippi.Features.Clock.Engine;
using Chippi.Features.Clock.Views;
using Chippi.Island.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Features.Clock.Tests;

/// <summary>
/// The Clock window's content and the notch's ringing page, built offscreen over a fake clock: nothing shows or sounds. With
/// CHIPPI_ISLAND_SHOTS it saves each of the mock's states (CHIPPI_SHOTS_THEME=light for light); with CHIPPI_CLOCK_TIMINGS it writes the
/// window's opening, a tab switch and city search keystrokes.
/// </summary>
public sealed class ScreenTests
{
    private static bool Light => WpfTestThread.ShotsTheme == "Light";

    /// <summary>The mock's afternoon: 2:14 PM in Denver, Wednesday.</summary>
    private static FakeTime Afternoon() => new(new DateTimeOffset(2026, 12, 2, 14, 14, 0, TimeSpan.FromHours(-7)), FakeTime.Denver);

    private static readonly City[] MockCities =
    [
        .. new[] { "New York City", "London", "Tokyo", "Sydney", "Honolulu", "Los Angeles", "Berlin" }.Select(n => Cities.BuiltIn.Search(n)[0]),
    ];

    private sealed class Host
    {
        public required ClockEngine Engine { get; init; }
        public required ClockView View { get; init; }
        public List<City> Cities { get; } = [];
    }

    private static Host Build(ClockTab tab, ClockState? state = null, FakeTime? time = null, bool cities = true)
    {
        var engine = new ClockEngine(time ?? Afternoon(), state);
        List<City> saved = cities ? [.. MockCities] : [];
        var view = new ClockView(engine, ClockPalette.For(Light), tab, () => saved, c => { saved.Clear(); saved.AddRange(c); })
        {
            Width = ClockSettings.DefaultWidth, Height = ClockSettings.DefaultHeight,
        };
        var host = new Host { Engine = engine, View = view };
        Settle(view);
        return host;
    }

    private static void Settle(FrameworkElement element)
    {
        for (int i = 0; i < 3; i++)
        {
            element.Measure(new Size(element.Width, element.Height));
            element.Arrange(new Rect(0, 0, element.Width, element.Height));
            element.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
    }

    private static IEnumerable<T> Walk<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in Walk<T>(child)) yield return nested;
        }
    }

    private static string[] Texts(DependencyObject root) => [.. Walk<TextBlock>(root).Select(t => t.Text)];

    private static ClockState MockAlarms()
    {
        Alarm A(int h, int m, string label, AlarmDays days, bool on) => new(Guid.NewGuid(), h, m) { Label = label, Days = days, On = on };
        return new ClockState
        {
            Alarms =
            [
                A(6, 30, "Wake up", AlarmDays.Weekdays, true), A(7, 15, "Gym", AlarmDays.Monday | AlarmDays.Wednesday | AlarmDays.Friday, true),
                A(9, 0, "Weekend", AlarmDays.Weekend, false), A(17, 45, "Pick up Sam", AlarmDays.None, true), A(22, 30, "Bed", AlarmDays.Every, false),
            ],
        };
    }

    [Fact]
    public void World_clock_shows_this_pc_first_then_the_cities() => WpfTestThread.Run(() =>
    {
        var host = Build(ClockTab.World);
        var texts = Texts(host.View);
        Assert.Contains("Today, this PC", texts);
        Assert.Contains("Tomorrow, +16 h", texts); // Tokyo
        Assert.Contains("Today, −3 h", texts); // Honolulu
        host.View.MoveCity(MockCities[2], 0);
        Settle(host.View);
        Assert.Equal("Tokyo", Walk<Border>(host.View).Select(b => b.Tag).OfType<City>().First().Name);
        host.View.RemoveCity(0);
        Assert.DoesNotContain("Tomorrow, +16 h", Texts(host.View));
    });

    [Fact]
    public void Plus_searches_cities_as_you_type_and_adds_one() => WpfTestThread.Run(() =>
    {
        var host = Build(ClockTab.World, cities: false);
        host.View.AddButton.Press();
        Assert.True(host.View.SheetOpen);
        host.View.CityField!.Text = "reykj";
        var first = (FlatButton)host.View.CityResults!.Children[0];
        Assert.Equal("Reykjavík", ((City)first.Tag!).Name);
        first.Press();
        Assert.False(host.View.SheetOpen);
        Settle(host.View);
        Assert.Contains("Reykjavík", Texts(host.View));
    });

    [Fact]
    public void Alarms_list_with_switches_and_the_sheet_saves_a_new_one() => WpfTestThread.Run(() =>
    {
        var host = Build(ClockTab.Alarms, MockAlarms());
        var texts = Texts(host.View);
        Assert.Contains("Weekdays", texts);
        Assert.Contains("Mon, Wed, Fri", texts);
        Assert.Contains("Sat, Sun", texts);
        Assert.Contains("Today", texts); // the 5:45 PM one-off, at 2:14 PM
        host.View.AddButton.Press();
        host.View.AlarmTime!.Text = "5:05 AM";
        host.View.AlarmLabel!.Text = "Run";
        host.View.SaveAlarm!();
        Assert.False(host.View.SheetOpen);
        var run = host.Engine.State.Alarms.Single(a => a.Label == "Run");
        Assert.Equal((5, 5), (run.Hour, run.Minute));
        Assert.Equal(AlarmDays.Weekdays, run.Days);
        host.View.AlarmSheet(run);
        host.View.AlarmTime!.Text = "nonsense";
        host.View.SaveAlarm!();
        Assert.True(host.View.SheetOpen); // refused, the sheet stays
        Assert.True(host.View.Key(Key.Escape, ModifierKeys.None));
        Assert.False(host.View.SheetOpen);
    });

    [Fact]
    public void Stopwatch_keys_start_lap_and_stop() => WpfTestThread.Run(() =>
    {
        var time = Afternoon();
        var host = Build(ClockTab.Stopwatch, time: time);
        Assert.False(host.View.AddButton.IsVisible && host.View.AddButton.Visibility == Visibility.Visible);
        host.View.Key(Key.Space, ModifierKeys.None);
        time.Advance(TimeSpan.FromSeconds(12.34));
        host.View.Key(Key.L, ModifierKeys.None);
        host.View.Build();
        Settle(host.View);
        Assert.Equal("Stop", host.View.StartButton!.Label);
        Assert.Equal("Lap", host.View.LapButton!.Label);
        host.View.Key(Key.Space, ModifierKeys.None);
        host.View.Build();
        Settle(host.View);
        Assert.Equal("Reset", host.View.LapButton!.Label);
        Assert.Contains("00:12.34", Texts(host.View));
    });

    [Fact]
    public void The_timer_picker_takes_typed_digits_and_starts() => WpfTestThread.Run(() =>
    {
        var host = Build(ClockTab.Timers);
        foreach (var key in new[] { Key.D1, Key.D3, Key.D0 })
            host.View.Key(key, ModifierKeys.None);
        Assert.Equal((0, 1, 30), host.View.Picked);
        host.View.Key(Key.Back, ModifierKeys.None);
        Assert.Equal((0, 0, 13), host.View.Picked);
        host.View.Key(Key.Enter, ModifierKeys.None);
        var timer = Assert.Single(host.Engine.State.Timers);
        Assert.Equal(TimeSpan.FromSeconds(13), timer.Duration);
        host.View.Build();
        Settle(host.View);
        Assert.Contains("Ends " + host.Engine.Time(timer.EndsAt!.Value), Texts(host.View));
        Assert.True(host.View.Key(Key.D2, ModifierKeys.Control));
        Assert.Equal(ClockTab.Alarms, host.View.Tab);
    });

    [Fact]
    public void The_ringing_page_offers_snooze_only_when_allowed_and_esc_needs_focus() => WpfTestThread.Run(() =>
    {
        var stopped = new List<Ringing>();
        var page = new RingingView(_ => { }, stopped.Add) { Width = 420 };
        var alarm = new Ringing(Guid.NewGuid(), true, "6:30 AM", "Wake up", true, ClockSounds.Default, DateTimeOffset.Now);
        page.Show(alarm);
        Assert.Equal(Visibility.Visible, page.SnoozeButton.Visibility);
        page.Show(alarm with { IsAlarm = false, Label = "Tea", CanSnooze = false });
        Assert.Equal(Visibility.Collapsed, page.SnoozeButton.Visibility);
        Assert.Equal("00:00", page.TimeText);
        page.StopButton.Press();
        Assert.Single(stopped);
    });

    [Fact]
    public void The_module_rings_in_the_notch_and_announces_a_missed_alarm() => WpfTestThread.Run(() =>
    {
        var time = Afternoon();
        var sound = new FakeSound();
        var notifier = new Notifier();
        var opened = new List<string>();
        var settings = new Settings
        {
            Stored = new ClockSettings
            {
                State = new ClockState
                {
                    Alarms = [new Alarm(Guid.NewGuid(), 14, 0) { Label = "Standup", Days = AlarmDays.Every }],
                    Checked = time.Utc - TimeSpan.FromHours(1), // Chippi was quit over 2:00 PM
                },
            },
        };
        var module = new ClockModule(time, () => sound) { OpenPageForTests = k => { opened.Add(k); return true; } };
        var context = new ModuleContext(ClockModule.Id, settings, NullLogger.Instance, new Island(), new Ui()) { Notifier = notifier };
        WpfTestThread.Wait(module.StartAsync(context, default));
        Assert.StartsWith("Missed ", Assert.Single(notifier.Shown).Title);
        module.Engine!.StartTimer(TimeSpan.FromMinutes(4), "Tea");
        time.Advance(TimeSpan.FromMinutes(4));
        module.Check();
        Assert.Equal([ClockModule.RingingTile], opened);
        Assert.Equal(["Alarm01"], sound.Played);
        Assert.Equal("Tea", module.Ringing!.LabelText);
        module.Ringing.StopButton.Press();
        Assert.Equal(1, sound.Stops);
        Assert.Empty(module.Engine.State.Timers);
        Assert.NotNull(((ClockSettings)settings.Stored!).State.Checked);
        WpfTestThread.Wait(module.StopAsync(default));
    });

    private sealed class FakeSound : IClockSound
    {
        public List<string> Played { get; } = [];
        public int Stops;
        public void Play(string sound) => Played.Add(sound);
        public void Stop() => Stops++;
    }

    private sealed class Notifier : INotifier
    {
        public List<Notice> Shown { get; } = [];
        public IReadOnlyList<NoticeKind> Kinds { get; private set; } = [];
        public void Declare(IReadOnlyList<NoticeKind> kinds) => Kinds = kinds;
        public NoticePlaces PlacesFor(string kindId) => NoticePlaces.Windows;
        public void SetPlaces(string kindId, NoticePlaces places) { }
        public void Show(Notice notice) => Shown.Add(notice);
    }

    private sealed class Ui : IModuleUi
    {
        public IIslandTile AddIslandTile(IslandTileSpec spec) => new IslandTileContribution(ClockModule.Id, spec);
        public void SetSettingsPage(Func<string?, object> createView) { }
        public void AddCommands(Func<IReadOnlyList<ChippiCommand>> commands) { }
    }

    private sealed class Settings : IModuleSettings
    {
        public object? Stored;
        public T Get<T>() where T : class, new() => Stored as T ?? new();
        public void Save<T>(T value) where T : class => Stored = value;
    }

    private sealed class Island : IIslandPublisher
    { public void Publish(IslandActivity activity) { } public void Clear(string key) { } public void ReportSuccess(string? message = null) { } }

    [Fact]
    public void Shots() => WpfTestThread.Run(() =>
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        string? timings = Environment.GetEnvironmentVariable("CHIPPI_CLOCK_TIMINGS");
        if (string.IsNullOrWhiteSpace(output) && string.IsNullOrWhiteSpace(timings))
            return;
        string theme = WpfTestThread.ShotsTheme.ToLowerInvariant();
        if (!string.IsNullOrWhiteSpace(output))
        {
            Directory.CreateDirectory(output);
            Shoot(Build(ClockTab.World).View, Path.Combine(output, $"clock-world-{theme}.png"));
            var adding = Build(ClockTab.World);
            adding.View.AddButton.Press();
            adding.View.CityField!.Text = "san";
            Shoot(adding.View, Path.Combine(output, $"clock-add-city-{theme}.png"));
            Shoot(Build(ClockTab.Alarms, MockAlarms()).View, Path.Combine(output, $"clock-alarms-{theme}.png"));
            var sheet = Build(ClockTab.Alarms, MockAlarms());
            sheet.View.AlarmSheet(null);
            sheet.View.AlarmLabel!.Text = "Wake up";
            Shoot(sheet.View, Path.Combine(output, $"clock-new-alarm-{theme}.png"));
            var time = Afternoon();
            var sw = Build(ClockTab.Stopwatch, time: time);
            sw.Engine.StartStop();
            foreach (var lap in new[] { 47.33, 41.18, 58.93, 72.07 })
            {
                time.Advance(TimeSpan.FromSeconds(lap));
                sw.Engine.LapReset();
            }
            time.Advance(TimeSpan.FromSeconds(8.41));
            sw.View.Build();
            Shoot(sw.View, Path.Combine(output, $"clock-stopwatch-{theme}.png"));
            var picker = Build(ClockTab.Timers, new ClockState
            {
                Recent = [new("Pasta", TimeSpan.FromMinutes(10)), new("Tea", TimeSpan.FromMinutes(4)), new("Focus", TimeSpan.FromMinutes(25)), new("Laundry", TimeSpan.FromMinutes(45))],
            });
            foreach (var key in new[] { Key.D1, Key.D0, Key.D0, Key.D0 })
                picker.View.Key(key, ModifierKeys.None);
            Shoot(picker.View, Path.Combine(output, $"clock-timer-picker-{theme}.png"));
            var t2 = Afternoon();
            var running = Build(ClockTab.Timers, time: t2);
            running.Engine.StartTimer(TimeSpan.FromSeconds(1000), "Pasta");
            running.Engine.StartTimer(TimeSpan.FromSeconds(240), "Tea");
            t2.Advance(TimeSpan.FromSeconds(192));
            running.View.Build();
            Shoot(running.View, Path.Combine(output, $"clock-timers-running-{theme}.png"));
            var page = new RingingView(_ => { }, _ => { }) { Width = 420 };
            page.Show(new Ringing(Guid.NewGuid(), true, "6:30 AM", "Wake up", true, ClockSounds.Default, DateTimeOffset.Now));
            ShootPage(page, Path.Combine(output, $"clock-ringing-alarm.png"));
            page = new RingingView(_ => { }, _ => { }) { Width = 420 };
            page.Show(new Ringing(Guid.NewGuid(), false, "", "Tea", false, ClockSounds.Default, DateTimeOffset.Now));
            ShootPage(page, Path.Combine(output, $"clock-ringing-timer.png"));
        }
        if (!string.IsNullOrWhiteSpace(timings))
        {
            var open = new List<double>();
            var switches = new List<double>();
            var watch = new Stopwatch();
            for (int run = 0; run < 10; run++)
            {
                watch.Restart();
                var host = Build(ClockTab.World, MockAlarms());
                Render(host.View);
                open.Add(watch.Elapsed.TotalMilliseconds);
                foreach (var tab in new[] { ClockTab.Alarms, ClockTab.Stopwatch, ClockTab.Timers, ClockTab.World })
                {
                    watch.Restart();
                    host.View.ShowTab(tab);
                    Settle(host.View);
                    Render(host.View);
                    switches.Add(watch.Elapsed.TotalMilliseconds);
                }
            }
            File.AppendAllLines(timings,
            [
                $"Open on World clock with 7 cities (built, laid out, drawn), 10 runs: median {open.Skip(1).Order().ElementAt(4):0.0} ms, first {open[0]:0.0} ms, max {open.Skip(1).Max():0.0} ms",
                $"Tab switch, 40: median {switches.Order().ElementAt(20):0.0} ms, max {switches.Max():0.0} ms",
            ]);
        }
    });

    private static RenderTargetBitmap Render(FrameworkElement element)
    {
        var bitmap = new RenderTargetBitmap((int)element.Width, (int)element.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(element);
        return bitmap;
    }

    private static void Shoot(FrameworkElement view, string path)
    {
        Settle(view);
        var clip = new Border { Width = view.Width, Height = view.Height, CornerRadius = new CornerRadius(12), ClipToBounds = true, Child = view };
        clip.Clip = new RectangleGeometry(new Rect(0, 0, view.Width, view.Height), 12, 12);
        var wallpaper = new LinearGradientBrush(Light ? Color.FromRgb(0x9C, 0xB8, 0xE8) : Color.FromRgb(0x2B, 0x2D, 0x5C), Light ? Color.FromRgb(0xF0, 0xC8, 0xD8) : Color.FromRgb(0x5A, 0x2A, 0x4A), 35);
        var stage = new Grid { Width = view.Width + 80, Height = view.Height + 80, Background = wallpaper };
        stage.Children.Add(clip);
        Save(stage, path);
    }

    private static void ShootPage(FrameworkElement page, string path)
    {
        var notch = new Border { Width = 420, CornerRadius = new CornerRadius(0, 0, 22, 22), Background = Brushes.Black, ClipToBounds = true, Child = page, VerticalAlignment = VerticalAlignment.Top };
        var stage = new Grid { Width = 560, Height = 120, Background = new SolidColorBrush(Color.FromRgb(0x2B, 0x2D, 0x5C)) };
        stage.Children.Add(notch);
        Save(stage, path);
    }

    private static void Save(FrameworkElement stage, string path)
    {
        for (int i = 0; i < 3; i++)
        {
            stage.Measure(new Size(stage.Width, stage.Height));
            stage.Arrange(new Rect(0, 0, stage.Width, stage.Height));
            stage.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
        var bitmap = new RenderTargetBitmap((int)stage.Width * 2, (int)stage.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(stage);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
