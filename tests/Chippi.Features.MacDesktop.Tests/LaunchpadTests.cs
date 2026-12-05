// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Features.MacDesktop.Launchpad;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// Launchpad (Shared/spotlight-launchpad-brief.md) without a window: the order, paging and search, the model over a fake PC
/// (nothing launches, runs as admin, pins or uninstalls), and the view laid out offscreen. With CHIPPI_ISLAND_SHOTS its
/// states are saved as launchpad-*.png; CHIPPI_LAUNCHPAD_TIMINGS names a report of its opening and page changes over 300 apps.
/// </summary>
public sealed class LaunchpadTests
{
    private static readonly string[] Names =
    [
        "Calculator", "Calendar", "Camera", "Clock", "Discord", "Excel", "Figma", "Firefox", "GitHub Desktop", "Mail", "Media Player",
        "Microsoft Edge", "Notepad", "OBS Studio", "OneDrive", "Outlook", "Paint", "Photos", "PowerShell", "Settings", "Spotify",
        "Teams", "Terminal", "Visual Studio Code", "Word", "Xbox", "Zoom", "7-Zip", "Audacity", "Blender", "Docker", "WhatsApp",
        "Notes", "Chippi", "Snipping Tool", "Task Manager", "Steam", "VLC media player",
    ];

    private static IReadOnlyList<LaunchpadApp> Apps(int extra = 0) =>
    [
        .. Names.Select((n, i) => new LaunchpadApp(n, i % 5 == 0 ? $"Fixture.{i}_8wekyb3d8bbwe!App" : $"Fixture.App{i}", $@"C:\Program Files\Fixture\{i}.exe")),
        .. Enumerable.Range(1, extra).Select(i => new LaunchpadApp($"Tool {i:000}", $"Fixture.Tool{i}")),
    ];

    // ----- The layout -----

    [Fact]
    public void Apps_go_a_to_z_until_arranged_then_new_ones_at_the_end_and_removed_ones_drop_out()
    {
        var apps = Apps();
        var az = LaunchpadLayout.Order(apps, null);
        Assert.Equal(apps.Select(a => a.Name).Order(StringComparer.CurrentCultureIgnoreCase), az.Select(a => a.Name));

        string terminal = apps.Single(a => a.Name == "Terminal").Key, zoom = apps.Single(a => a.Name == "Zoom").Key;
        var arranged = LaunchpadLayout.Order(apps, [zoom, "Gone.App", terminal]);
        Assert.Equal(["Zoom", "Terminal"], arranged.Take(2).Select(a => a.Name));
        Assert.Equal(apps.Count, arranged.Count);
        Assert.Equal(az.Where(a => a.Key != zoom && a.Key != terminal).Select(a => a.Name), arranged.Skip(2).Select(a => a.Name));
    }

    [Fact]
    public void A_search_keeps_apps_with_a_word_starting_with_each_word_typed()
    {
        var az = LaunchpadLayout.Order(Apps(), null);
        Assert.Equal(["Calculator", "Calendar", "Camera"], LaunchpadLayout.Filter(az, "ca").Select(a => a.Name));
        Assert.Equal(["Media Player", "VLC media player"], LaunchpadLayout.Filter(az, "media p").Select(a => a.Name));
        Assert.Equal(["Visual Studio Code"], LaunchpadLayout.Filter(az, "code").Select(a => a.Name));
        Assert.Empty(LaunchpadLayout.Filter(az, "zzz"));
    }

    [Fact]
    public void Pages_hold_35_and_uninstallers_and_duplicates_never_show()
    {
        Assert.Equal(1, LaunchpadLayout.Pages(0));
        Assert.Equal(1, LaunchpadLayout.Pages(35));
        Assert.Equal(9, LaunchpadLayout.Pages(300));
        var apps = LaunchpadLayout.From([
            new CatalogApp("Paint", "Microsoft.Paint!App", ""),
            new CatalogApp("Paint", "Microsoft.Paint!App", ""),
            new CatalogApp("Uninstall Foo", "Foo.Uninstall", @"C:\Foo\uninst.exe"),
            new CatalogApp("Foo", "Foo.Remove", @"C:\Foo\unins000.exe"),
            new CatalogApp("No id", "", @"C:\x.exe"),
            new CatalogApp("Foo", "Foo.App", @"C:\Foo\foo.exe"),
        ]);
        Assert.Equal(["Paint", "Foo"], apps.Select(a => a.Name));
    }

    [Fact]
    public async Task Icons_are_read_through_the_start_menu_entry_not_the_bare_id()
    {
        var asked = new List<string>();
        var app = new LaunchpadApp("Terminal", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App");
        await MacDesktopModule.LaunchpadIcon(app, 144, (path, _) => { asked.Add(path); return Task.FromResult<BitmapSource?>(null); });
        Assert.Equal([@"shell:AppsFolder\Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"], asked);
    }

    [Fact]
    public void Chippis_own_apps_show_while_their_feature_runs_and_draw_their_icon() => IconStyleTests.OnSta(() =>
    {
        Assert.Empty(BundledApps.Running(_ => false));
        var running = BundledApps.Running(feature => feature == BundledApps.ActivityMonitorFeature);
        var monitor = Assert.Single(running);
        Assert.Equal("Activity Monitor", monitor.Name);
        Assert.Equal(BundledApps.ActivityMonitorCommand, monitor.Command);
        Assert.False(monitor.IsStore);
        var apps = LaunchpadLayout.From([new CatalogApp("Paint", "Microsoft.Paint!App", "")], running);
        Assert.Equal(["Activity Monitor", "Paint"], apps.Select(a => a.Name));
        Assert.Equal(["Activity Monitor", "Paint"], LaunchpadLayout.Order(apps, null).Select(a => a.Name));
        var icon = BundledApps.Icon(monitor, 96);
        Assert.NotNull(icon);
        Assert.Equal(96, icon!.PixelWidth);
        Assert.Null(BundledApps.Icon(apps[1], 96));
        var clock = Assert.Single(BundledApps.Running(feature => feature == BundledApps.ClockFeature));
        Assert.Equal("Clock", clock.Name);
        Assert.Equal(48, BundledApps.Icon(clock, 48)!.PixelWidth);
        var calculator = Assert.Single(BundledApps.Running(feature => feature == BundledApps.CalculatorFeature));
        Assert.Equal("Calculator", calculator.Name);
        Assert.Equal(48, BundledApps.Icon(calculator, 48)!.PixelWidth);
    });

    [Fact]
    public void Run_as_admin_keeps_each_entry_s_own_arguments_when_two_share_a_program()
    {
        const string proxy = @"C:\Program Files\Google\Chrome\Application\chrome_proxy.exe";
        var apps = LaunchpadLayout.From([
            new CatalogApp("Gmail", "Chrome._crx_gmail", proxy, "--profile-directory=Default --app-id=gmail"),
            new CatalogApp("YouTube", "Chrome._crx_youtube", proxy, "--profile-directory=Default --app-id=youtube"),
            new CatalogApp("Settings", "windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel", ""),
        ]);
        Assert.Equal((proxy, "--profile-directory=Default --app-id=gmail"), LaunchpadLayout.Elevation(apps[0]));
        Assert.Equal((proxy, "--profile-directory=Default --app-id=youtube"), LaunchpadLayout.Elevation(apps[1]));
        Assert.Equal((@"shell:AppsFolder\" + apps[2].Key, ""), LaunchpadLayout.Elevation(apps[2]));
    }

    [Fact]
    public void The_shortcut_is_held_only_while_the_macos_shell_is_on() => IconStyleTests.OnSta(() =>
    {
        var keys = new Chippi.Core.Shortcuts.KeyShortcut(Chippi.Core.Shortcuts.ShortcutModifiers.Control | Chippi.Core.Shortcuts.ShortcutModifiers.Alt, 0x4C);
        var registrar = new Registrar();
        var settings = new MemorySettings { Value = new MacDesktopSettings { Style = DesktopStyle.Windows, MenuBar = false, Dock = false, LaunchpadShortcut = keys, ForceQuitShortcut = null } };
        var module = new MacDesktopModule(canTakeTaskbar: () => false);
        module.StartAsync(new Chippi.Core.Modules.ModuleContext(MacDesktopModule.Id, settings, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            new Chippi.Core.Island.IslandActivityHub().CreatePublisher(MacDesktopModule.Id), new Ui())
        { Shortcuts = new Chippi.Core.Shortcuts.ShortcutService(registrar) }, default).GetAwaiter().GetResult();
        try
        {
            Assert.Null(module.LaunchpadHeld);
            Assert.Empty(registrar.Held);

            module.ApplyAsync(settings.Value with { Style = DesktopStyle.MacStyle }).GetAwaiter().GetResult();
            Assert.Equal(keys, module.LaunchpadHeld);
            Assert.Single(registrar.Held);

            module.ApplyAsync(settings.Value with { Style = DesktopStyle.Windows }).GetAwaiter().GetResult();
            Assert.Null(module.LaunchpadHeld);
            Assert.Empty(registrar.Held);
            Assert.Equal(keys, settings.Value.LaunchpadShortcut); // still saved

            module.ApplyAsync(settings.Value with { Style = DesktopStyle.MacStyle }).GetAwaiter().GetResult();
            Assert.Equal(keys, module.LaunchpadHeld);
        }
        finally { module.StopAsync(default).GetAwaiter().GetResult(); }
    });

    internal sealed class Registrar : Chippi.Core.Shortcuts.IHotkeyRegistrar
    {
        public HashSet<int> Held { get; } = [];
        public bool Register(int id, Chippi.Core.Shortcuts.KeyShortcut shortcut) => Held.Add(id) || true;
        public void Unregister(int id) => Held.Remove(id);
        public event Action<int>? Pressed { add { } remove { } }
    }

    internal sealed class MemorySettings : Chippi.Core.Modules.IModuleSettings
    {
        public MacDesktopSettings Value { get; set; } = new();
        public T Get<T>() where T : class, new() => (T)(object)Value;
        public void Save<T>(T value) where T : class => Value = (MacDesktopSettings)(object)value;
    }

    internal sealed class Ui : Chippi.Core.Modules.IModuleUi
    {
        public List<Chippi.Core.Modules.IslandTileSpec> Tiles { get; } = [];

        public Chippi.Core.Modules.IIslandTile AddIslandTile(Chippi.Core.Modules.IslandTileSpec spec)
        {
            Tiles.Add(spec); // the Assistant's notch page
            return new Chippi.Core.Modules.IslandTileContribution(MacDesktopModule.Id, spec);
        }
        public void SetSettingsPage(Func<string?, object> createView) { }
    }

    // ----- The model -----

    [Fact]
    public void Enter_opens_the_first_app_the_search_keeps_and_closes() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig();
        int done = 0;
        rig.Model.Done += () => done++;
        rig.Model.Type("ca");
        Assert.Equal(3, rig.Model.Shown.Count);
        rig.Model.OpenSelected();
        Assert.Equal(["Calculator"], rig.Pc.Opened);
        Assert.Equal(1, done);
    });

    [Fact]
    public void Arrows_cross_onto_the_next_page() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig(extra: 40);
        rig.Model.Move(1, 0); // the first arrow selects the first app
        Assert.Equal(0, rig.Model.Selected);
        for (int i = 0; i < LaunchpadLayout.Columns * LaunchpadLayout.Rows; i++)
            rig.Model.Move(1, 0);
        Assert.Equal(1, rig.Model.Page);
        Assert.Equal(LaunchpadLayout.PerPage, rig.Model.Selected);
    });

    [Fact]
    public void Arranging_saves_the_new_order_and_typing_leaves_arrange() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig();
        Assert.False(rig.Model.Reorder(0, 3)); // only in Arrange
        rig.Model.Arrange(true);
        string first = rig.Model.Apps[0].Key;
        Assert.True(rig.Model.Reorder(0, 3));
        Assert.Equal(first, rig.Saved![3]);
        Assert.Equal(first, rig.Model.Apps[3].Key);
        rig.Model.Type("ca");
        Assert.False(rig.Model.Arranging);
    });

    [Fact]
    public void A_failed_save_says_so_and_keeps_the_order() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig { SaveFails = true };
        rig.Model.Arrange(true);
        var before = rig.Model.Apps.Select(a => a.Key).ToList();
        Assert.False(rig.Model.Reorder(0, 3));
        Assert.Equal("Save failed", rig.Model.Status);
        Assert.Equal(before, rig.Model.Apps.Select(a => a.Key));
    });

    [Fact]
    public void A_store_app_has_no_run_as_admin_and_uninstall_goes_through_search() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig();
        var store = rig.Model.Apps.First(a => a.IsStore);
        var desktop = rig.Model.Apps.First(a => !a.IsStore);
        Assert.Equal(["Open", "Keep in Dock", "Show in Finder", "Uninstall", "", "Edit"], rig.View.MenuOf(store).Select(i => i.Text));
        Assert.Equal(["Open", "Run as admin", "Keep in Dock", "Show in Finder", "Uninstall", "", "Edit"], rig.View.MenuOf(desktop).Select(i => i.Text));
        rig.View.MenuOf(desktop).Single(i => i.Text == "Uninstall").Run!();
        Assert.Equal([desktop.Name], rig.Pc.Uninstalled);
        rig.Model.RunAsAdmin(store);
        Assert.Empty(rig.Pc.Elevated);
    });

    [Fact]
    public void A_failed_open_says_so_and_stays_open() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig();
        int done = 0;
        rig.Model.Done += () => done++;
        rig.Pc.Fail = true;
        rig.Model.Open(rig.Model.Apps[0]);
        Assert.Equal(0, done);
        Assert.Equal("Open failed", rig.Model.Status);
    });

    // ----- The view -----

    [Fact]
    public void The_view_draws_a_page_of_35_with_its_dots_and_wiggles_only_with_motion() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig(extra: 40);
        Assert.Equal(LaunchpadLayout.PerPage, rig.View.Drawn.Count);
        rig.Key(Key.PageDown);
        Assert.Equal(1, rig.Model.Page);
        Assert.Equal(rig.Model.Apps[LaunchpadLayout.PerPage], rig.View.Drawn[0]);
        Motion.Override = false;
        try
        {
            rig.Model.Arrange(true);
            Assert.True(rig.View.Wiggling);
            rig.Model.Arrange(false);
            Motion.Override = true;
            rig.Model.Arrange(true);
            Assert.False(rig.View.Wiggling);
        }
        finally { Motion.Override = null; }
        rig.Key(Key.Escape);
        Assert.False(rig.Model.Arranging);
    });

    // ----- Shots and timings -----

    [Fact]
    public void Shots() => IconStyleTests.OnSta(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        Motion.Override = true; // still frames: no slide or wiggle mid-way
        try
        {
            var rig = new Rig(extra: 40);
            Save(Path.Combine(folder, "launchpad-grid.png"), rig.View);
            rig.View.Field.Text = "ca";
            rig.Lay();
            Save(Path.Combine(folder, "launchpad-search.png"), rig.View);
            rig.View.Field.Text = "";
            rig.Model.Arrange(true);
            rig.Lay();
            Save(Path.Combine(folder, "launchpad-arrange.png"), rig.View);
            rig.Model.Arrange(false);
            rig.View.SetBlurred(false);
            rig.Lay();
            Save(Path.Combine(folder, "launchpad-solid.png"), rig.View);
        }
        finally { Motion.Override = null; }
    });

    [Fact]
    public void Timings() => IconStyleTests.OnSta(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_LAUNCHPAD_TIMINGS") is not { Length: > 0 } report)
            return;
        Motion.Override = true;
        try
        {
            var lines = new StringBuilder("Launchpad over 300 apps, fixture icons, laid out at 1920 x 1080" + Environment.NewLine);
            var cold = Stopwatch.StartNew();
            var rig = new Rig(extra: 300 - Names.Length);
            lines.AppendLine($"open cold (model, view, first page): {cold.Elapsed.TotalMilliseconds:0.0} ms");
            var warm = new List<double>();
            for (int i = 0; i < 11; i++)
            {
                var timer = Stopwatch.StartNew();
                rig.View.Opened();
                rig.Lay();
                warm.Add(timer.Elapsed.TotalMilliseconds);
            }
            lines.AppendLine($"open warm: median {warm.Order().ElementAt(5):0.0} ms, max {warm.Max():0.0} ms");
            var pages = new List<double>();
            for (int i = 0; i < 8; i++)
            {
                var timer = Stopwatch.StartNew();
                rig.Key(Key.PageDown);
                pages.Add(timer.Elapsed.TotalMilliseconds);
            }
            lines.AppendLine($"page change: median {pages.Order().ElementAt(4):0.0} ms, max {pages.Max():0.0} ms");
            var search = Stopwatch.StartNew();
            rig.View.Field.Text = "to";
            rig.Lay();
            lines.AppendLine($"search keystroke: {search.Elapsed.TotalMilliseconds:0.0} ms");
            File.AppendAllText(report, lines.ToString());
        }
        finally { Motion.Override = null; }
    });

    private static void Save(string path, FrameworkElement view)
    {
        double width = view.ActualWidth, height = view.ActualHeight;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            // A wallpaper as the acrylic would blur it.
            dc.DrawRectangle(new LinearGradientBrush([new GradientStop(Color.FromRgb(0x1C, 0x2B, 0x4A), 0), new GradientStop(Color.FromRgb(0x4A, 0x2A, 0x5C), 0.6), new GradientStop(Color.FromRgb(0x12, 0x3A, 0x3A), 1)], 35), null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(view), null, new Rect(0, 0, width, height));
        }
        var bitmap = new RenderTargetBitmap((int)width, (int)height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }

    private sealed class Rig
    {
        private readonly System.Windows.Interop.HwndSource _source;
        public FakePc Pc { get; } = new();
        public IReadOnlyList<string>? Saved { get; private set; }
        public bool SaveFails { get; set; }
        public LaunchpadModel Model { get; }
        public LaunchpadView View { get; }

        public Rig(int extra = 0)
        {
            Model = new LaunchpadModel(Pc, () => Saved, keys =>
            {
                if (SaveFails)
                    return "Save failed";
                Saved = keys;
                return null;
            });
            Model.SetApps(Apps(extra));
            View = new LaunchpadView(Model, (_, _) => Task.FromResult<ImageSource?>(null), blurred: true);
            _source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("launchpad-test") { Width = 1, Height = 1, WindowStyle = 0 }) { RootVisual = View };
            View.Opened();
            Lay();
        }

        public void Lay()
        {
            View.Measure(new Size(1920, 1080));
            View.Arrange(new Rect(0, 0, 1920, 1080));
            View.UpdateLayout();
        }

        public void Key(Key key)
        {
            View.Field.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Lay();
        }
    }

    private sealed class FakePc : ILaunchpadPc
    {
        public List<string> Opened { get; } = [];
        public List<string> Elevated { get; } = [];
        public List<string> Uninstalled { get; } = [];
        public bool Fail { get; set; }

        public void Open(LaunchpadApp app)
        {
            if (Fail)
                throw new InvalidOperationException("Refused");
            Opened.Add(app.Name);
        }

        public void RunAsAdmin(LaunchpadApp app) => Elevated.Add(app.Name);
        public bool CanReveal(LaunchpadApp app) => true;
        public void Reveal(LaunchpadApp app) { }
        public void KeepInDock(LaunchpadApp app) { }
        public void Uninstall(LaunchpadApp app) => Uninstalled.Add(app.Name);
    }
}
