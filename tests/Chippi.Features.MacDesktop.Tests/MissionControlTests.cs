// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Core.Input;
using MouseButton = Chippi.Core.Input.MouseButton;
using Chippi.Features.MacDesktop.MissionControl;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// Mission Control and the hot corners without the desktop: the layout and the corners are pure, the model runs over a fake
/// PC, the filter is fed by hand, and the view is laid out at 1920 × 1080 in an unshown source. Nothing is read from, moved
/// on, locked or slept on the PC. With CHIPPI_ISLAND_SHOTS it saves mission-control-*.png; CHIPPI_MISSION_TIMINGS names a
/// report of opening with 12 and 50 windows and a keystroke.
/// </summary>
public sealed class MissionControlTests
{
    private static readonly Size Display = new(1920, 1080);
    private static readonly Rect Area = new(64, 200, 1792, 784);

    // ----- The layout -----

    [Fact]
    public void Windows_never_overlap_and_stay_inside_the_area()
    {
        var random = new Random(7);
        for (int run = 0; run < 60; run++)
        {
            int count = 1 + run % 50;
            var windows = Enumerable.Range(0, count).Select(_ =>
            {
                double w = random.Next(300, 1920), h = random.Next(200, 1080);
                return new Rect(random.Next(-200, 1800), random.Next(-100, 1000), w, h);
            }).ToArray();
            var pictures = MissionLayout.Place(windows, Display, Area);
            Assert.Equal(count, pictures.Count);
            Assert.False(MissionLayout.Overlaps(pictures), $"run {run}: overlap");
            Assert.True(MissionLayout.Inside(pictures, Area), $"run {run}: outside");
            for (int i = 0; i < count; i++)
            {
                var original = new Rect(0, 0, Math.Min(windows[i].Width, Display.Width), Math.Min(windows[i].Height, Display.Height));
                Assert.Equal(original.Width / original.Height, pictures[i].Width / pictures[i].Height, 2);
            }
        }
    }

    [Fact]
    public void Each_window_keeps_roughly_its_place()
    {
        // Four windows in the display's four quarters stay in the same quarters relative to each other.
        Rect[] windows = [new(40, 40, 800, 450), new(1080, 60, 800, 450), new(60, 580, 800, 450), new(1060, 600, 800, 450)];
        var p = MissionLayout.Place(windows, Display, Area);
        static Point Middle(Rect r) => new(r.X + r.Width / 2, r.Y + r.Height / 2);
        Assert.True(Middle(p[0]).X < Middle(p[1]).X && Middle(p[2]).X < Middle(p[3]).X);
        Assert.True(Middle(p[0]).Y < Middle(p[2]).Y && Middle(p[1]).Y < Middle(p[3]).Y);
        // Sizes keep their order: a bigger window stays bigger.
        var q = MissionLayout.Place([new Rect(100, 100, 1200, 800), new Rect(1400, 200, 400, 300)], Display, Area);
        Assert.True(q[0].Width > q[1].Width * 2);
    }

    [Fact]
    public void A_lone_window_is_centred_and_never_drawn_past_its_real_size()
    {
        var p = MissionLayout.Place([new Rect(500, 300, 640, 400)], Display, Area);
        Assert.True(p[0].Width <= 640.5 && p[0].Height <= 400.5);
        Assert.Equal(Area.X + Area.Width / 2, p[0].X + p[0].Width / 2, 0);
    }

    [Fact]
    public void Arrows_move_to_the_nearest_window_that_way()
    {
        Rect[] pictures = [new(100, 100, 200, 120), new(500, 100, 200, 120), new(100, 400, 200, 120), new(500, 420, 200, 120)];
        Assert.Equal(0, MissionLayout.Next(pictures, -1, 1, 0));
        Assert.Equal(1, MissionLayout.Next(pictures, 0, 1, 0));
        Assert.Equal(2, MissionLayout.Next(pictures, 0, 0, 1));
        Assert.Equal(3, MissionLayout.Next(pictures, 1, 0, 1));
        Assert.Equal(0, MissionLayout.Next(pictures, 0, -1, 0)); // nothing that way: stays
    }

    // ----- The desktops -----

    [Fact]
    public void Desktops_are_named_in_order_with_the_current_one()
    {
        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), c = Guid.NewGuid();
        byte[] ids = [.. a.ToByteArray(), .. b.ToByteArray(), .. c.ToByteArray()];
        var strip = VirtualDesktops.Parse(ids, b.ToByteArray(), id => id == a ? "Work" : id == c ? " " : null);
        Assert.Equal(["Work", "Desktop 2", "Desktop 3"], strip.Names);
        Assert.Equal(1, strip.Current);
        Assert.Equal(["Desktop 1"], VirtualDesktops.Parse(null, null, _ => null).Names); // Windows writes no list for one desktop
        Assert.Equal(0, VirtualDesktops.Parse(ids, [1, 2, 3], _ => null).Current); // unreadable current: the first
    }

    // ----- The model -----

    [Fact]
    public void Typing_filters_by_title_or_app_and_Enter_switches()
    {
        var pc = new FakePc(Windows(6));
        var model = new MissionModel(pc);
        int done = 0;
        model.Done += () => done++;
        model.Open(1, desktops: true);
        Assert.Equal(6, model.Shown.Count);
        Assert.Equal(-1, model.Selected);
        Assert.NotNull(model.Desktops);
        model.Type("te");
        Assert.Equal(["Teams", "Notes"], model.Shown.Select(w => w.App).ToArray()); // both names hold "te"
        Assert.Equal(0, model.Selected);
        model.SwitchSelected();
        Assert.Equal(["Teams"], pc.Switched);
        Assert.Equal(1, done);
        model.Open(1, desktops: false);
        Assert.Null(model.Desktops);
        Assert.Equal("", model.Query);
    }

    [Fact]
    public void A_refused_switch_stays_open_and_says_so()
    {
        var pc = new FakePc(Windows(3)) { Fail = true };
        var model = new MissionModel(pc);
        int done = 0;
        model.Done += () => done++;
        model.Open(1, desktops: false);
        model.Switch(model.Shown[1]);
        Assert.Equal(0, done);
        Assert.Equal("Switch failed", model.Status);
        model.Type("x");
        Assert.Null(model.Status);
    }

    // ----- Hot corners -----

    private static readonly CornerDisplay Main = new(0, 0, 3840, 2160, 2, 1, "main");
    private static readonly CornerDisplay Side = new(3840, 0, 5760, 1080, 1, 2, "side");

    [Fact]
    public void Each_set_corner_is_a_square_at_its_display_corner()
    {
        var spots = CornerGeometry.Spots([Main, Side], id => id == "main"
            ? new CornerSet(TopLeft: CornerAction.MissionControl, BottomRight: CornerAction.ShowDesktop) : null);
        Assert.Equal(2, spots.Length);
        Assert.Equal(new CornerSpot(0, 0, 12, 12, 1, Corner.TopLeft, CornerAction.MissionControl), spots[0]); // 6 DIPs at 200%
        Assert.Equal(new CornerSpot(3828, 2148, 3840, 2160, 1, Corner.BottomRight, CornerAction.ShowDesktop), spots[1]);
        Assert.Empty(CornerGeometry.Spots([Main], _ => new CornerSet()));
    }

    [Fact]
    public void The_filter_only_listens_and_reports_a_change_of_corner()
    {
        var reports = new List<CornerSpot?>();
        var filter = new HotCornerFilter(reports.Add);
        Assert.Equal(InputDevices.None, filter.Devices); // no corner set: no hook
        filter.SetSpots(CornerGeometry.Spots([Main], _ => new CornerSet(TopLeft: CornerAction.Launchpad)));
        Assert.Equal(InputDevices.Mouse, filter.Devices);
        Assert.Equal(InputOrder.HotCorners, filter.Order);

        Assert.False(filter.Mouse(Move(500, 500)));
        Assert.False(filter.Mouse(Move(3, 4)));
        Assert.False(filter.Mouse(Move(5, 5))); // still in it: nothing new
        Assert.False(filter.Mouse(Move(40, 40)));
        Assert.Equal(2, reports.Count);
        Assert.Equal(Corner.TopLeft, reports[0]!.Value.Corner);
        Assert.Null(reports[1]);

        // A press there (the bar's Chippi menu sits in that corner) uses it up until the pointer leaves.
        reports.Clear();
        filter.Mouse(Move(1, 1));
        Assert.False(filter.Mouse(new MouseInput(MouseKind.Down, MouseButton.Left, 1, 1, 0, false, 0)));
        filter.Mouse(new MouseInput(MouseKind.Up, MouseButton.Left, 1, 1, 0, false, 0));
        filter.Mouse(Move(2, 2));
        Assert.Equal(2, reports.Count);
        Assert.Null(reports[1]);

        // A drag that reaches the corner never arms it.
        reports.Clear();
        filter.Mouse(Move(400, 400));
        filter.Mouse(new MouseInput(MouseKind.Down, MouseButton.Left, 400, 400, 0, false, 0));
        filter.Mouse(Move(0, 0));
        Assert.Empty(reports);
        filter.Mouse(new MouseInput(MouseKind.Up, MouseButton.Left, 0, 0, 0, false, 0));
        filter.Mouse(Move(300, 300));
        filter.Mouse(Move(0, 0));
        Assert.Single(reports);
    }

    private static MouseInput Move(int x, int y) => new(MouseKind.Move, MouseButton.None, x, y, 0, false, 0);

    [Fact]
    public void A_corner_fires_once_after_the_rest()
    {
        var spot = new CornerSpot(0, 0, 6, 6, 1, Corner.TopLeft, CornerAction.MissionControl);
        var rest = new CornerRest { Delay = TimeSpan.FromMilliseconds(250) };
        long ms = TimeSpan.TicksPerMillisecond;
        rest.Entered(spot, 0);
        Assert.Null(rest.Due(200 * ms, ctrl: false, _ => false));
        Assert.Equal(0.8, rest.Progress(200 * ms)!.Value, 3);
        Assert.Equal(spot, rest.Due(250 * ms, ctrl: false, _ => false));
        Assert.Null(rest.Due(900 * ms, ctrl: false, _ => false)); // once a visit
        rest.Left();
        rest.Entered(spot, 1000 * ms);
        Assert.Equal(spot, rest.Due(1300 * ms, ctrl: false, _ => false));
    }

    [Fact]
    public void Ctrl_only_waits_for_Ctrl_and_a_fullscreen_display_never_fires()
    {
        var spot = new CornerSpot(0, 0, 6, 6, 1, Corner.TopLeft, CornerAction.Spotlight);
        long ms = TimeSpan.TicksPerMillisecond;
        var rest = new CornerRest { CtrlOnly = true };
        rest.Entered(spot, 0);
        Assert.Null(rest.Due(400 * ms, ctrl: false, _ => false));
        Assert.Equal(spot, rest.Due(600 * ms, ctrl: true, _ => false)); // Ctrl went down while resting
        var film = new CornerRest();
        film.Entered(spot, 0);
        Assert.Null(film.Due(300 * ms, ctrl: false, monitor => monitor == 1));
        Assert.Null(film.Resting); // spent: it doesn't fire later in the same visit
    }

    [Fact]
    public void The_hub_holds_the_filter_only_while_a_corner_runs_something() => IconStyleTests.OnSta(() =>
    {
        var hub = new FakeHub();
        var host = new HotCornerHost(hub, System.Windows.Threading.Dispatcher.CurrentDispatcher, _ => { });
        var displays = Chippi.UI.Displays.DisplayCatalog.Connected();
        var corners = displays.ToDictionary(d => d.Id, _ => new CornerSet(TopRight: CornerAction.LockScreen));
        host.Apply(new MacDesktopSettings { Style = DesktopStyle.MacStyle, HotCorners = corners });
        Assert.Equal(displays.Count > 0 ? 1 : 0, hub.Filters.Count);
        host.Apply(new MacDesktopSettings { Style = DesktopStyle.Windows, HotCorners = corners }); // the shell off: none
        Assert.Empty(hub.Filters);
        host.Apply(new MacDesktopSettings { Style = DesktopStyle.MacStyle });
        Assert.Empty(hub.Filters);
        host.Dispose();
    });

    [Fact]
    public void A_corner_removed_mid_rest_never_fires_its_old_action() => IconStyleTests.OnSta(() =>
    {
        long now = 0;
        var fired = new List<CornerAction>();
        var host = new HotCornerHost(new FakeHub(), System.Windows.Threading.Dispatcher.CurrentDispatcher, spot => fired.Add(spot.Action),
            displays: () => [Main], clock: () => now, ctrl: () => false, fullscreen: _ => false);
        var both = new MacDesktopSettings
        {
            Style = DesktopStyle.MacStyle,
            HotCorners = new Dictionary<string, CornerSet> { ["main"] = new(TopLeft: CornerAction.LockScreen, TopRight: CornerAction.Launchpad) },
        };
        host.Apply(both);
        var lockCorner = CornerGeometry.Spots([Main], _ => both.HotCorners["main"])[0];
        host.Changed(lockCorner);
        now += TimeSpan.FromMilliseconds(100).Ticks;
        // Top left is cleared while the pointer rests there; top right stays set.
        host.Apply(both with { HotCorners = new Dictionary<string, CornerSet> { ["main"] = new(TopRight: CornerAction.Launchpad) } });
        now += TimeSpan.FromMilliseconds(500).Ticks;
        host.Tick();
        host.Changed(lockCorner); // an entry the filter posted before the change
        now += TimeSpan.FromMilliseconds(500).Ticks;
        host.Tick();
        Assert.Empty(fired);
        // Another action on the same corner counts as a change too.
        host.Apply(both);
        host.Changed(lockCorner);
        host.Apply(both with { HotCorners = new Dictionary<string, CornerSet> { ["main"] = new(TopLeft: CornerAction.ShowDesktop, TopRight: CornerAction.Launchpad) } });
        now += TimeSpan.FromMilliseconds(500).Ticks;
        host.Tick();
        Assert.Empty(fired);
        // Unchanged, the same rest fires.
        host.Apply(both);
        host.Changed(lockCorner);
        now += TimeSpan.FromMilliseconds(300).Ticks;
        host.Tick();
        Assert.Equal([CornerAction.LockScreen], fired);
        host.Dispose();
    });

    [Fact]
    public void Settings_check_the_delay_and_compare_the_corners()
    {
        Assert.Throws<ArgumentException>(() => new MacDesktopSettings { CornerDelay = 5000 }.Validate());
        Assert.Throws<ArgumentException>(() => new MacDesktopSettings { HotCorners = new Dictionary<string, CornerSet> { ["a"] = new((CornerAction)99) } }.Validate());
        var one = new MacDesktopSettings { HotCorners = new Dictionary<string, CornerSet> { ["a"] = new(TopLeft: CornerAction.MissionControl) } };
        var same = new MacDesktopSettings { HotCorners = new Dictionary<string, CornerSet> { ["a"] = new(TopLeft: CornerAction.MissionControl) } };
        Assert.Equal(one, same);
        Assert.NotEqual(one, new MacDesktopSettings());
        Assert.NotEqual(new MacDesktopSettings(), new MacDesktopSettings { MissionDesktops = false });
        Assert.NotEqual(new MacDesktopSettings(), new MacDesktopSettings { CornerCtrl = true });
        Assert.Equal(MacDesktopRows.CornerNames.Length, Enum.GetValues<CornerAction>().Length);
        Assert.Contains(250, MacDesktopRows.CornerDelays);
    }

    [Fact]
    public void The_shortcut_is_held_only_while_the_macos_shell_is_on() => IconStyleTests.OnSta(() =>
    {
        var keys = new Chippi.Core.Shortcuts.KeyShortcut(Chippi.Core.Shortcuts.ShortcutModifiers.Control | Chippi.Core.Shortcuts.ShortcutModifiers.Alt, 0x4D);
        var registrar = new LaunchpadTests.Registrar();
        var settings = new LaunchpadTests.MemorySettings { Value = new MacDesktopSettings { Style = DesktopStyle.Windows, MenuBar = false, Dock = false, MissionShortcut = keys, ForceQuitShortcut = null } };
        var module = new MacDesktopModule(canTakeTaskbar: () => false);
        module.StartAsync(new Chippi.Core.Modules.ModuleContext(MacDesktopModule.Id, settings, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            new Chippi.Core.Island.IslandActivityHub().CreatePublisher(MacDesktopModule.Id), new LaunchpadTests.Ui())
        { Shortcuts = new Chippi.Core.Shortcuts.ShortcutService(registrar) }, default).GetAwaiter().GetResult();
        try
        {
            Assert.Null(module.MissionHeld);
            module.ApplyAsync(settings.Value with { Style = DesktopStyle.MacStyle }).GetAwaiter().GetResult();
            Assert.Equal(keys, module.MissionHeld);
            Assert.Single(registrar.Held);
            module.ApplyAsync(settings.Value with { Style = DesktopStyle.Windows }).GetAwaiter().GetResult();
            Assert.Null(module.MissionHeld);
            Assert.Empty(registrar.Held);
            Assert.Equal(keys, settings.Value.MissionShortcut);
        }
        finally { module.StopAsync(default).GetAwaiter().GetResult(); }
    });

    // ----- The view -----

    [Fact]
    public void The_view_lays_out_every_window_under_the_desktops() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig(12);
        Assert.Equal(12, rig.View.Pictures.Count);
        Assert.False(MissionLayout.Overlaps(rig.View.Pictures));
        Assert.Equal(["Work", "Personal"], rig.View.DesktopNames);
        double stripBottom = MissionView.StripTop + MissionView.TileHeight;
        Assert.All(rig.View.Pictures, p => Assert.True(p.Top > stripBottom));
        rig.View.Field.Text = "te";
        rig.Lay();
        Assert.Equal(rig.Model.Shown.Count, rig.View.Pictures.Count);
        rig.Key(Key.Escape); // clears what was typed first
        Assert.Equal("", rig.View.Field.Text);
        int dismissed = 0;
        rig.View.Dismissed += () => dismissed++;
        rig.Key(Key.Escape);
        Assert.Equal(1, dismissed);
        rig.Key(Key.Right);
        Assert.Equal(0, rig.Model.Selected);
        rig.Key(Key.Enter);
        Assert.Single(rig.Pc.Switched);
    });

    [Fact]
    public void Without_desktops_the_windows_use_the_top_too() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig(4, desktops: false);
        Assert.Empty(rig.View.DesktopNames);
        Assert.True(rig.View.Area(Display).Top < MissionView.StripTop + MissionView.TileHeight);
    });

    [Fact]
    public void Shots() => IconStyleTests.OnSta(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is not { Length: > 0 } output)
            return;
        Directory.CreateDirectory(output);
        var rig = new Rig(6);
        Save(Path.Combine(output, "mission-control.png"), rig.View);
        rig.Key(Key.Right);
        Save(Path.Combine(output, "mission-control-selected.png"), rig.View);
        rig.View.Field.Text = "te";
        rig.Lay();
        Save(Path.Combine(output, "mission-control-typing.png"), rig.View);
        var many = new Rig(24);
        Save(Path.Combine(output, "mission-control-24.png"), many.View);
        var dense = new Rig(6, blurred: false);
        Save(Path.Combine(output, "mission-control-no-transparency.png"), dense.View);
        SaveGlow(Path.Combine(output, "hot-corner-glow.png"));
    });

    [Fact]
    public void Timings() => IconStyleTests.OnSta(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_MISSION_TIMINGS") is not { Length: > 0 } report)
            return;
        var lines = new StringBuilder("Mission Control, fixture windows (no live pictures), laid out at 1920 x 1080" + Environment.NewLine);
        foreach (int count in new[] { 12, 50 })
        {
            var cold = Stopwatch.StartNew();
            var rig = new Rig(count);
            lines.AppendLine($"{count} windows, open cold (model, view, layout): {cold.Elapsed.TotalMilliseconds:0.0} ms");
            var warm = new List<double>();
            for (int i = 0; i < 11; i++)
            {
                var timer = Stopwatch.StartNew();
                rig.Model.Open(1, desktops: true);
                rig.View.Opened();
                rig.Lay();
                warm.Add(timer.Elapsed.TotalMilliseconds);
            }
            lines.AppendLine($"{count} windows, open warm: median {warm.Order().ElementAt(5):0.0} ms, max {warm.Max():0.0} ms");
            var type = Stopwatch.StartNew();
            rig.View.Field.Text = "e";
            rig.Lay();
            lines.AppendLine($"{count} windows, keystroke: {type.Elapsed.TotalMilliseconds:0.0} ms");
            var layout = Stopwatch.StartNew();
            for (int i = 0; i < 20; i++)
                MissionLayout.Place([.. rig.Model.Windows.Select(w => w.Frame)], Display, Area);
            lines.AppendLine($"{count} windows, layout alone: {layout.Elapsed.TotalMilliseconds / 20:0.00} ms");
        }
        File.AppendAllText(report, lines.ToString());
    });

    // ----- Fixtures -----

    private static readonly (string App, string Title, bool Light)[] Apps =
    [
        ("Code", "dock.html — Chippi", false), ("Edge", "Pull requests · GitHub", true), ("PowerShell", "PowerShell", false),
        ("Teams", "Teams — Design review", false), ("Notes", "Notes", true), ("Spotify", "Spotify", false),
    ];

    private static IReadOnlyList<MissionWindow> Windows(int count)
    {
        Rect[] places = [new(140, 230, 980, 640), new(800, 250, 900, 620), new(1420, 300, 480, 560), new(200, 700, 700, 360), new(720, 720, 420, 330), new(1130, 660, 760, 400)];
        var random = new Random(3);
        return [.. Enumerable.Range(0, count).Select(i =>
        {
            var (app, title, _) = Apps[i % Apps.Length];
            var place = i < places.Length ? places[i] : new Rect(random.Next(0, 1400), random.Next(0, 700), random.Next(400, 1200), random.Next(300, 800));
            return new MissionWindow(i + 1, (uint)(100 + i), app, i < Apps.Length ? title : $"{title} {i / Apps.Length + 1}", "", app == "Spotify", place);
        })];
    }

    private static ImageSource Still(MissionWindow window)
    {
        bool light = Apps.First(a => a.App == window.App).Light;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(light ? Color.FromRgb(0xF4, 0xF4, 0xF6) : Color.FromRgb(0x1F, 0x1F, 0x25)), null, new Rect(0, 0, 320, 200));
            dc.DrawRectangle(new SolidColorBrush(light ? Color.FromRgb(0xE4, 0xE4, 0xEA) : Color.FromRgb(0x2A, 0x2A, 0x32)), null, new Rect(0, 0, 320, 18));
            var bar = new SolidColorBrush(Color.FromArgb(0x66, 0x7F, 0x7F, 0x8C));
            for (int i = 0; i < 6; i++)
                dc.DrawRoundedRectangle(bar, null, new Rect(16, 34 + i * 24, 180 + (i * 37 % 90), 8), 4, 4);
        }
        var bitmap = new RenderTargetBitmap(320, 200, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private static void Save(string path, FrameworkElement view)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush([new GradientStop(Color.FromRgb(0x1C, 0x2B, 0x4A), 0), new GradientStop(Color.FromRgb(0x4A, 0x2A, 0x5C), 0.6), new GradientStop(Color.FromRgb(0x12, 0x3A, 0x3A), 1)], 35), null, new Rect(Display));
            dc.DrawRectangle(new VisualBrush(view), null, new Rect(Display));
        }
        var bitmap = new RenderTargetBitmap((int)Display.Width, (int)Display.Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private static void SaveGlow(string path)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(0x1C, 0x1A, 0x2E)), null, new Rect(0, 0, 240, 160));
            dc.DrawRectangle(CornerGlow.Fill(Corner.TopLeft), null, new Rect(0, 0, CornerGlow.Size, CornerGlow.Size));
            dc.DrawRectangle(CornerGlow.Fill(Corner.BottomRight), null, new Rect(240 - CornerGlow.Size, 160 - CornerGlow.Size, CornerGlow.Size, CornerGlow.Size));
        }
        var bitmap = new RenderTargetBitmap(480, 320, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private sealed class Rig
    {
        private readonly System.Windows.Interop.HwndSource _source;
        public FakePc Pc { get; }
        public MissionModel Model { get; }
        public MissionView View { get; }

        public Rig(int count, bool desktops = true, bool blurred = true)
        {
            Pc = new FakePc(Windows(count));
            Model = new MissionModel(Pc);
            View = new MissionView(Model, (_, _) => Task.FromResult<ImageSource?>(null), blurred, Still);
            _source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("mission-test") { Width = 1, Height = 1, WindowStyle = 0 }) { RootVisual = View };
            Model.Open(1, desktops);
            View.Opened();
            Lay();
        }

        public void Lay()
        {
            View.Measure(Display);
            View.Arrange(new Rect(Display));
            View.UpdateLayout();
        }

        public void Key(Key key)
        {
            View.Field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Lay();
        }
    }

    private sealed class FakePc(IReadOnlyList<MissionWindow> windows) : IMissionPc
    {
        public List<string> Switched { get; } = [];
        public bool Fail { get; set; }
        public IReadOnlyList<MissionWindow> Windows(nint monitor) => windows;
        public DesktopStrip Desktops() => new(["Work", "Personal"], 0);

        public void Switch(MissionWindow window)
        {
            if (Fail)
                throw new InvalidOperationException("Refused");
            Switched.Add(window.App);
        }
    }

    private sealed class FakeHub : IInputHub
    {
        public List<IInputFilter> Filters { get; } = [];
        public bool Paused => false;
        public bool FullscreenInFront => false;
        public event Action? PauseChanged { add { } remove { } }

        public IInputRegistration Add(IInputFilter filter)
        {
            Filters.Add(filter);
            return new Registration(this, filter);
        }

        private sealed class Registration(FakeHub hub, IInputFilter filter) : IInputRegistration
        {
            public void Refresh() { }
            public void HoldModifiers(uint heldBy, ReadOnlySpan<ushort> modifiers) { }
            public void Mask() { }
            public void Dispose() => hub.Filters.Remove(filter);
        }
    }
}
