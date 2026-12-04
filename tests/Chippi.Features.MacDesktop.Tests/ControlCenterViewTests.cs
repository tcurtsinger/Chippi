// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Text;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Core.Modules;
using Chippi.Features.MacDesktop.ControlCenter;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// Control Center's panel and list, laid out and shot offscreen on fakes (Designs/macos-control-center): nothing switches a
/// radio, the theme or an output, and no window shows. With CHIPPI_ISLAND_SHOTS the states are saved as cc-*.png over a
/// wallpaper, light with CHIPPI_SHOTS_THEME=light; CHIPPI_CC_TIMINGS names a report of the panel's and the list's fill and
/// layout times.
/// </summary>
public sealed class ControlCenterViewTests
{
    internal sealed class Rig
    {
        public readonly FakeRadios Radios = new();
        public readonly FakeWifi Wifi = new();
        public readonly FakeBluetooth Bluetooth = new();
        public readonly MemoryTheme Theme = new();
        public readonly List<string> Ran = [];
        public readonly List<string> Opened = [];
        public readonly List<double> Volumes = [];
        public readonly List<string> Gestures = [];
        public bool Awake = true, Muted;
        public IReadOnlyList<string>? Saved;
        public bool Outputs = true;
        public string Output = "Speakers";
        public CcModel Model = null!;

        public Rig()
        {
            var sources = new CcSources
            {
                KeepAwake = () => new CcSwitch(Awake, Awake ? "1 hr left" : null, () => { Awake = !Awake; return Task.CompletedTask; }),
                Mic = () => new CcSwitch(!Muted, null, () => { Muted = !Muted; return Task.CompletedTask; }),
                Sound = () => new IslandTileVolume(() => 0.55, Volumes.Add) { Begin = () => Gestures.Add("begin"), End = () => Gestures.Add("end") },
                Display = () => new IslandTileVolume(() => 0.7, _ => { }),
                NowPlaying = NowPlayingRow,
            };
            sources.Outputs = () => Outputs
                ? [new("a", "Speakers", Output == "Speakers"), new("b", "INZONE Buds", Output == "INZONE Buds"), new("c", "LG UltraGear", Output == "LG UltraGear")]
                : [];
            sources.UseOutput = id =>
            {
                Output = id switch { "a" => "Speakers", "b" => "INZONE Buds", _ => "LG UltraGear" };
                return Task.FromResult(true);
            };
            Model = new CcModel(new CcSystem(Radios, Wifi, Bluetooth, Theme), sources, _ => true, () => Saved)
            {
                RunCommand = key => { Ran.Add(key); return Task.CompletedTask; },
                OpenPage = key => Ran.Add("page:" + key),
                OpenAddress = Opened.Add,
            };
        }
    }

    /// <summary>A stand-in for the notch's media row (Chippi.App's), drawn as the mock draws it.</summary>
    private static FrameworkElement NowPlayingRow()
    {
        bool light = ShotsFolder.Light;
        var ink = new SolidColorBrush(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        var cover = new Border { Width = 44, Height = 44, CornerRadius = new CornerRadius(9), Background = new LinearGradientBrush(Color.FromRgb(0xFF, 0x8A, 0x5B), Color.FromRgb(0x7A, 0x4D, 0xFF), 45) };
        var words = new StackPanel { Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        words.Children.Add(new TextBlock { Text = "Night Drive", FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = ink });
        words.Children.Add(new TextBlock { Text = "Lumen Harbor", FontSize = 11, Foreground = ink, Opacity = 0.7 });
        var transport = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        foreach (var glyph in new[] { Chippi.UI.Controls.LucideIcons.SkipBack, Chippi.UI.Controls.LucideIcons.Pause, Chippi.UI.Controls.LucideIcons.SkipForward })
            transport.Children.Add(new Chippi.UI.Controls.LucideIcon { Data = glyph, Size = 13, Brush = ink, Margin = new Thickness(8, 0, 7, 0) });
        var row = new DockPanel();
        DockPanel.SetDock(cover, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(transport, System.Windows.Controls.Dock.Right);
        row.Children.Add(cover);
        row.Children.Add(transport);
        row.Children.Add(words);
        return new ContentControl { Content = row, Focusable = true };
    }

    internal static class ShotsFolder
    {
        public static string? Folder => Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is { Length: > 0 } dir ? dir : null;

        public static bool Light => Environment.GetEnvironmentVariable("CHIPPI_SHOTS_THEME") == "light";
    }

    internal static void OnUi(Func<Task> test)
    {
        Exception? error = null;
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            SynchronizationContext.SetSynchronizationContext(new DispatcherSynchronizationContext(dispatcher));
            dispatcher.BeginInvoke(async () =>
            {
                try { await test(); }
                catch (Exception ex) { error = ex; }
                finally { dispatcher.BeginInvokeShutdown(DispatcherPriority.Background); }
            });
            Dispatcher.Run();
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (error is not null)
            throw new InvalidOperationException(error.ToString(), error);
    }

    private static void Lay(FrameworkElement view)
    {
        view.Measure(new Size(view.Width, double.PositiveInfinity));
        view.Arrange(new Rect(view.DesiredSize));
        view.UpdateLayout();
    }

    private static async Task<ControlCenterView> Open(Rig rig, bool light = false)
    {
        var view = new ControlCenterView(rig.Model, new CcPalette(light, blurred: true));
        await view.RefreshAsync();
        Lay(view);
        return view;
    }

    private static string Caption(ControlCenterView view, string id) => ((ControlCenterView.WideView)view.ViewOf(id)!).Caption;

    [Fact]
    public void The_panel_is_the_mock_340_wide_in_six_rows_and_edit() => OnUi(async () =>
    {
        var view = await Open(new Rig());
        Assert.Equal(340, view.ActualWidth);
        Assert.Equal(CcTiles.Start, view.Tiles.Select(t => t.Id));
        Assert.Equal("Home 5G", Caption(view, "wifi"));
        Assert.Equal("2 devices", Caption(view, "bluetooth"));
        var wifi = view.ViewOf("wifi")!.Root;
        var bluetooth = view.ViewOf("bluetooth")!.Root;
        Assert.Equal(wifi.ActualWidth, bluetooth.ActualWidth, 1);
        Assert.InRange(wifi.ActualHeight, 56, 60);
        var squares = new[] { "mic", "capture", "record", "displays" }.Select(id => view.ViewOf(id)!.Root).ToList();
        Assert.All(squares, s => Assert.Equal(squares[0].ActualWidth, s.ActualWidth, 1));
        Assert.Equal(340 - 20 - 2, view.ViewOf("display")!.Root.ActualWidth, 1); // the whole row inside the padding and edge
    });

    [Fact]
    public void The_disc_lights_what_is_on_and_a_muted_mic_is_critical() => OnUi(async () =>
    {
        var rig = new Rig { Muted = true };
        rig.Radios.States[CcRadio.Bluetooth] = CcRadioState.Off;
        var view = await Open(rig);
        var palette = new CcPalette(false, true);
        Assert.Same(palette.Accent.GetType(), ((ControlCenterView.WideView)view.ViewOf("wifi")!).DiscFill!.GetType());
        Assert.IsType<SolidColorBrush>(((ControlCenterView.WideView)view.ViewOf("bluetooth")!).DiscFill);
        Assert.Equal(Color.FromRgb(0xC4, 0x2B, 0x1C), ((SolidColorBrush)((ControlCenterView.SquareView)view.ViewOf("mic")!).DiscFill!).Color);
        Assert.Equal("Muted", AutomationProperties.GetItemStatus(view.ViewOf("mic")!.Target));
    });

    [Fact]
    public void A_press_on_the_disc_switches_and_on_the_name_opens_the_list() => OnUi(async () =>
    {
        var rig = new Rig();
        var view = await Open(rig);
        string? listed = null;
        view.ListRequested += id => listed = id;
        Click(Descendants(view.ViewOf("wifi")!.Root).OfType<Button>().First()); // the disc
        await Settle();
        Assert.Equal(CcRadioState.Off, rig.Radios.States[CcRadio.WiFi]);
        Assert.Equal("Off", Caption(view, "wifi"));
        Click((Button)view.ViewOf("wifi")!.Target); // the name
        Assert.Equal("wifi", listed);
        Click((Button)view.ViewOf("dark-mode")!.Target); // a switch without a list switches on its name too
        await Settle();
        Assert.False(rig.Theme.Dark);
        Assert.Equal("Off", Caption(view, "dark-mode"));
    });

    [Fact]
    public void A_refused_switch_reads_failed_in_its_caption() => OnUi(async () =>
    {
        var rig = new Rig();
        var view = await Open(rig);
        rig.Radios.Refuse = true;
        Click(Descendants(view.ViewOf("bluetooth")!.Root).OfType<Button>().First());
        await Settle();
        Assert.Equal("Switch failed", Caption(view, "bluetooth"));
    });

    [Fact]
    public void A_square_runs_its_feature_and_the_panel_steps_aside() => OnUi(async () =>
    {
        var rig = new Rig();
        var view = await Open(rig);
        int done = 0;
        view.Done += () => done++;
        Click((Button)view.ViewOf("capture")!.Target);
        await Settle();
        Assert.Equal(["screen-capture/region"], rig.Ran);
        Assert.Equal(1, done);
        Click((Button)view.ViewOf("mic")!.Target); // the mic stays: it's a switch
        await Settle();
        Assert.True(rig.Muted);
        Assert.Equal(1, done);
    });

    [Fact]
    public void Arrow_keys_move_between_tiles_and_space_switches() => OnUi(async () =>
    {
        var rig = new Rig();
        var view = await Open(rig);
        var source = new HostSource(view);
        try
        {
            view.FocusFirst();
            Assert.True(view.ViewOf("wifi")!.Target.IsKeyboardFocused);
            Key(view, System.Windows.Input.Key.Right);
            Assert.True(view.ViewOf("bluetooth")!.Target.IsKeyboardFocused);
            Key(view, System.Windows.Input.Key.Down);
            Assert.True(view.ViewOf("dark-mode")!.Target.IsKeyboardFocused);
            Key(view, System.Windows.Input.Key.Space);
            await Settle();
            Assert.False(rig.Theme.Dark);
            Key(view, System.Windows.Input.Key.Down);
            Assert.True(view.ViewOf("display")!.Target.IsKeyboardFocused);
            Key(view, System.Windows.Input.Key.Right); // the level takes Left and Right
            Assert.True(view.ViewOf("display")!.Target.IsKeyboardFocused);
            Key(view, System.Windows.Input.Key.Up);
            Key(view, System.Windows.Input.Key.Up);
            Key(view, System.Windows.Input.Key.Left);
            Assert.True(view.ViewOf("wifi")!.Target.IsKeyboardFocused);
            string? listed = null;
            view.ListRequested += id => listed = id;
            Key(view, System.Windows.Input.Key.Enter);
            Assert.Equal("wifi", listed);
        }
        finally { source.Dispose(); }
    });

    [Fact]
    public void A_level_press_and_drag_is_one_gesture() => OnUi(async () =>
    {
        var rig = new Rig();
        var view = await Open(rig);
        var level = (ControlCenterView.LevelView)view.ViewOf("sound")!;
        Assert.Equal(55, level.Slider.Value);
        level.StartDrag();
        level.Slider.Value = 20;
        level.Slider.Value = 30;
        level.EndDrag();
        Assert.Equal(["begin", "end"], rig.Gestures);
        Assert.Equal([0.2, 0.3], rig.Volumes);
        level.Slider.Value = 35; // a key's step is a gesture of its own
        Assert.Equal(["begin", "end", "begin", "end"], rig.Gestures);
        Assert.True(level.ChevronShown); // Audio routing lists outputs
    });

    [Fact]
    public void Without_audio_routing_sound_has_no_chevron() => OnUi(async () =>
    {
        var rig = new Rig();
        rig.Model.Sources.Outputs = null;
        var view = await Open(rig);
        Assert.False(((ControlCenterView.LevelView)view.ViewOf("sound")!).ChevronShown);
    });

    [Fact]
    public void The_wifi_list_asks_a_new_network_for_its_password_and_joins() => OnUi(async () =>
    {
        var rig = new Rig();
        var list = new CcListView(rig.Model, new CcPalette(false, true));
        await list.ShowAsync("wifi");
        Lay(list);
        Assert.Equal(["Home 5G (Connected)", "Home", "Neighbor-2G", "Coffee guest", "Network settings"], list.Rows);
        Click(Row(list, "Neighbor-2G"));
        await Settle();
        Assert.Equal(["Home 5G (Connected)", "Home", "Neighbor-2G", "Password", "Coffee guest", "Network settings"], list.Rows);
        var box = Descendants(list).OfType<PasswordBox>().Single();
        var join = Descendants(list).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Join");
        box.Password = "short";
        Assert.False(join.IsEnabled);
        box.Password = "wrong password";
        Click(join);
        await Settle();
        Assert.Contains("Neighbor-2G (Failed)", list.Rows);
        Assert.Contains("Password", list.Rows); // asks again
        box = Descendants(list).OfType<PasswordBox>().Single();
        box.Password = rig.Wifi.Password;
        Click(Descendants(list).OfType<Button>().Single(b => AutomationProperties.GetName(b) == "Join"));
        await Settle();
        Assert.Equal(["Neighbor-2G (Connected)", "Home 5G", "Home", "Coffee guest", "Network settings"], list.Rows);
        Click(Row(list, "Network settings"));
        Assert.Equal([CcModel.NetworkSettings], rig.Opened);
    });

    [Fact]
    public void Without_location_access_the_list_opens_that_setting() => OnUi(async () =>
    {
        var rig = new Rig();
        rig.Wifi.LocationNeeded = true;
        var list = new CcListView(rig.Model, new CcPalette(false, true));
        int done = 0;
        list.Done += () => done++;
        await list.ShowAsync("wifi");
        Assert.Equal(["Location access", "Network settings"], list.Rows);
        Click(Row(list, "Location access"));
        Assert.Equal([CcModel.LocationSettings], rig.Opened);
        Assert.Equal(1, done);
    });

    [Fact]
    public void The_bluetooth_and_sound_lists() => OnUi(async () =>
    {
        var rig = new Rig();
        var list = new CcListView(rig.Model, new CcPalette(false, true));
        await list.ShowAsync("bluetooth");
        Assert.Equal(["INZONE Buds (Connected)", "MX Master 3S (Connected)", "Pixel Buds Pro", "Bluetooth settings"], list.Rows);
        Click(Row(list, "Pixel Buds Pro"));
        await Settle();
        Assert.Equal(["INZONE Buds (Connected)", "MX Master 3S (Connected)", "Pixel Buds Pro (Connected)", "Bluetooth settings"], list.Rows);
        await list.ShowAsync("sound");
        Assert.Equal(["Speakers (In use)", "INZONE Buds", "LG UltraGear", "Sound settings"], list.Rows);
        Click(Row(list, "INZONE Buds"));
        await Settle();
        Assert.Equal(["Speakers", "INZONE Buds (In use)", "LG UltraGear", "Sound settings"], list.Rows);
    });

    /// <summary>Radios whose Wi-Fi reads wait until the test answers each, in any order.</summary>
    private sealed class GatedRadios : IRadios
    {
        public readonly List<TaskCompletionSource<CcRadioState>> WiFi = [];

        public Task<CcRadioState> ReadAsync(CcRadio radio)
        {
            if (radio != CcRadio.WiFi)
                return Task.FromResult(CcRadioState.On);
            var read = new TaskCompletionSource<CcRadioState>();
            WiFi.Add(read);
            return read.Task;
        }

        public Task<bool> SetAsync(CcRadio radio, bool on) => Task.FromResult(true);
    }

    [Fact]
    public void An_older_read_that_comes_in_last_never_overwrites_a_newer_one() => OnUi(async () =>
    {
        var radios = new GatedRadios();
        var model = new CcModel(new CcSystem(radios, new FakeWifi(), new FakeBluetooth(), new MemoryTheme()), new CcSources(), _ => true, () => null);
        var view = new ControlCenterView(model, new CcPalette(false, true));
        var older = view.RefreshAsync(); // the first open's read, slow
        var newer = view.RefreshAsync(); // the reopen's
        radios.WiFi[1].SetResult(CcRadioState.Off);
        await newer;
        Assert.Equal("Off", Caption(view, "wifi"));
        radios.WiFi[0].SetResult(CcRadioState.On); // the old read comes in last
        await older;
        Assert.Equal("Off", Caption(view, "wifi"));
        Assert.False(view.Tiles.Single(t => t.Id == "wifi").On);
        // The model kept the newer state too: a press switches Wi-Fi on from Off.
        Assert.True(await model.PressAsync("wifi"));
        var again = view.RefreshAsync();
        radios.WiFi[2].SetResult(CcRadioState.On);
        await again;
        Assert.Equal("Home 5G", Caption(view, "wifi"));
    });

    [Fact]
    public void Panel_placement_hangs_under_the_bars_right_end()
    {
        var work = new Rect(0, 56, 3840, 2104 - 56); // 200%, under a 28-DIP bar
        var panel = CcPlacement.Panel(work, 2, 500);
        Assert.Equal(new Rect(3840 - 16 - 680, 56 + 8, 680, 1000), panel);
        var list = CcPlacement.List(panel, work, 2, 400);
        Assert.Equal(new Rect(panel.Left - 16 - 560, panel.Top, 560, 800), list);
        var narrow = new Rect(0, 28, 700, 600);
        var left = CcPlacement.List(CcPlacement.Panel(narrow, 1, 500), narrow, 1, 300);
        Assert.True(left.Left >= 0);
    }

    // ----- Shots -----

    [Fact]
    public void Shots() => OnUi(async () =>
    {
        if (ShotsFolder.Folder is not { } folder)
            return;
        Directory.CreateDirectory(folder);
        bool light = ShotsFolder.Light;
        string theme = light ? "light" : "dark";
        var report = new StringBuilder();

        // The first press in a fresh process, after the idle warm-up built the panel: the warm-up is a new panel filled and
        // laid out (paying for the first load), and the press refills and lays out that same panel.
        {
            var rig = new Rig();
            var timer = Stopwatch.StartNew();
            var view = new ControlCenterView(rig.Model, new CcPalette(light, true));
            await view.RefreshAsync();
            Lay(view);
            double warm = timer.Elapsed.TotalMilliseconds;
            timer.Restart();
            await view.RefreshAsync();
            Lay(view);
            report.AppendLine($"idle warm-up {warm:0.0} ms, then the first press {timer.Elapsed.TotalMilliseconds:0.0} ms");
        }


        async Task Panel(string name, Rig rig, Action<ControlCenterView>? after = null, string? list = null)
        {
            var timer = Stopwatch.StartNew();
            var view = new ControlCenterView(rig.Model, new CcPalette(light, blurred: true));
            await view.RefreshAsync();
            Lay(view);
            double opened = timer.Elapsed.TotalMilliseconds;
            after?.Invoke(view);
            await Settle();
            Lay(view);
            CcListView? side = null;
            double listed = 0;
            if (list is not null)
            {
                timer.Restart();
                side = new CcListView(rig.Model, new CcPalette(light, true));
                await side.ShowAsync(list, scan: false);
                Lay(side);
                listed = timer.Elapsed.TotalMilliseconds;
            }
            Save(Path.Combine(folder, $"cc-{name}-{theme}.png"), view, side, light);
            report.AppendLine($"{name}: panel {opened:0.0} ms{(list is null ? "" : $", {list} list {listed:0.0} ms")}");
        }

        await Panel("open", new Rig());
        await Panel("wifi-list", new Rig(), list: "wifi");
        var muted = new Rig { Muted = true };
        await Panel("mic-muted", muted);
        var off = new Rig { Awake = false };
        off.Radios.States[CcRadio.WiFi] = CcRadioState.Off;
        off.Radios.States[CcRadio.Bluetooth] = CcRadioState.Blocked;
        off.Theme.Set(false);
        await Panel("off-blocked", off);
        var failed = new Rig();
        await failed.Model.ReadAsync();
        failed.Radios.Refuse = true;
        await failed.Model.PressAsync("wifi");
        failed.Theme.Refuse = true;
        await failed.Model.PressAsync("dark-mode");
        await Panel("failed", failed);
        var location = new Rig();
        location.Wifi.LocationNeeded = true;
        await Panel("location", location, list: "wifi");
        await Panel("bluetooth-list", new Rig(), list: "bluetooth");
        await Panel("sound-list", new Rig(), list: "sound");
        await Panel("added", new Rig { Saved = [.. CcTiles.Start, "pick-color", "copy-text", "clipboard", "shelf"] });
        await Panel("focus", new Rig(), view =>
        {
            _ = new HostSource(view);
            view.FocusFirst();
            Key(view, System.Windows.Input.Key.Down);
        });

        // The password row, asked in the list.
        {
            var rig = new Rig();
            var view = new ControlCenterView(rig.Model, new CcPalette(light, true));
            await view.RefreshAsync();
            Lay(view);
            var side = new CcListView(rig.Model, new CcPalette(light, true));
            await side.ShowAsync("wifi", scan: false);
            Click(Row(side, "Neighbor-2G"));
            await Settle();
            Lay(side);
            Save(Path.Combine(folder, $"cc-wifi-password-{theme}.png"), view, side, light);
        }

        // Twenty opens, warm: the fill and layout a press waits on (the fakes answer at once; Windows' radios add their read).
        var times = new List<double>();
        for (int i = 0; i < 20; i++)
        {
            var timer = Stopwatch.StartNew();
            var view = new ControlCenterView(new Rig().Model, new CcPalette(light, true));
            await view.RefreshAsync();
            Lay(view);
            times.Add(timer.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        report.AppendLine($"open x20: median {times[10]:0.0} ms, max {times[^1]:0.0} ms (first {times[0]:0.0})");
        if (Environment.GetEnvironmentVariable("CHIPPI_CC_TIMINGS") is { Length: > 0 } timings)
            File.AppendAllText(timings, $"[{theme}]{Environment.NewLine}{report}");
    });

    /// <summary>The panel (and its list) over a wallpaper, at 1x and 2x, as on the screen: the list left of the panel, 8 apart.</summary>
    private static void Save(string path, ControlCenterView panel, CcListView? list, bool light)
    {
        const double margin = 24;
        double width = CcPlacement.Width + 2 * margin + (list is null ? 0 : CcPlacement.ListWidth + CcPlacement.Gap);
        double height = Math.Max(panel.ActualHeight, list?.ActualHeight ?? 0) + 2 * margin;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // A wallpaper with color under the glass, blurred as acrylic would show it.
            var wall = light
                ? new LinearGradientBrush([new GradientStop(Color.FromRgb(0xF3, 0xC9, 0xA8), 0), new GradientStop(Color.FromRgb(0xA8, 0xC8, 0xF0), 0.6), new GradientStop(Color.FromRgb(0xD9, 0xB8, 0xF5), 1)], 35)
                : new LinearGradientBrush([new GradientStop(Color.FromRgb(0x1C, 0x2B, 0x4A), 0), new GradientStop(Color.FromRgb(0x4A, 0x2A, 0x5C), 0.6), new GradientStop(Color.FromRgb(0x12, 0x3A, 0x3A), 1)], 35);
            dc.DrawRectangle(wall, null, new Rect(0, 0, width, height));
            double x = margin;
            if (list is not null)
            {
                dc.DrawRectangle(new VisualBrush(list), null, new Rect(x, margin, list.ActualWidth, list.ActualHeight));
                x += CcPlacement.ListWidth + CcPlacement.Gap;
            }
            dc.DrawRectangle(new VisualBrush(panel), null, new Rect(x, margin, panel.ActualWidth, panel.ActualHeight));
        }
        foreach (var (scale, suffix) in new[] { (1.0, ""), (2.0, "-2x") })
        {
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(width * scale), (int)Math.Ceiling(height * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(suffix.Length == 0 ? path : path.Replace(".png", suffix + ".png"));
            encoder.Save(stream);
        }
    }

    // ----- Helpers -----

    /// <summary>An offscreen source, so keyboard focus and key events work without showing anything.</summary>
    private sealed class HostSource : IDisposable
    {
        private readonly System.Windows.Interop.HwndSource _source;

        public HostSource(FrameworkElement root)
        {
            _source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("cc-test") { Width = 1, Height = 1, WindowStyle = 0 }) { RootVisual = root };
        }

        public void Dispose()
        {
            _source.RootVisual = null;
            _source.Dispose();
        }
    }

    private static void Key(FrameworkElement view, Key key)
    {
        var target = (IInputElement?)Keyboard.FocusedElement ?? view;
        var args = new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(args);
        if (!args.Handled)
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(view)!, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
    }

    private static void Click(Button button) =>
        button.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent, button));

    private static Button Row(CcListView list, string name) =>
        Descendants(list).OfType<Button>().First(b => AutomationProperties.GetName(b) == name);

    private static async Task Settle()
    {
        for (int i = 0; i < 4; i++)
            await Dispatcher.Yield(DispatcherPriority.Background);
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        int count = VisualTreeHelper.GetChildrenCount(root);
        if (count == 0 && root is ContentControl { Content: DependencyObject content })
        {
            foreach (var each in Descendants(content))
                yield return each;
            yield break;
        }
        if (count == 0 && root is Decorator { Child: { } child })
        {
            foreach (var each in Descendants(child))
                yield return each;
            yield break;
        }
        if (count == 0 && root is Panel panel)
        {
            foreach (UIElement each in panel.Children)
                foreach (var inner in Descendants(each))
                    yield return inner;
            yield break;
        }
        for (int i = 0; i < count; i++)
            foreach (var each in Descendants(VisualTreeHelper.GetChild(root, i)))
                yield return each;
    }
}
