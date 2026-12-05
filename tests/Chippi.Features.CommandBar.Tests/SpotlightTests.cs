// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using Chippi.Core.Shortcuts;
using Chippi.Features.CommandBar.Search;
using Chippi.Features.CommandBar.Views.Spotlight;
using Chippi.Island.Tests;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Features.CommandBar.Tests;

/// <summary>
/// Spotlight (Shared/spotlight-launchpad-brief.md) without a window: the grouped search, the modes, the preview and the keys,
/// on a fake PC with fake apps, files and copies. Nothing launches, runs as admin or reads the clipboard; the view lays out
/// in an unshown source. With CHIPPI_ISLAND_SHOTS its states are saved as spotlight-*.png (light with
/// CHIPPI_SHOTS_THEME=light); CHIPPI_SPOTLIGHT_TIMINGS names a report of its opening and keystrokes over 300 apps.
/// </summary>
public sealed class SpotlightTests
{
    // ----- The grouped search -----

    [Fact]
    public void The_pop_starts_clear_and_small_before_the_window_shows_even_after_a_fade_that_held_it_whole() => WpfTestThread.Run(() =>
    {
        // Travis, 2026-12-04: windows flashed whole before opening. The last open's fade holds 1, which outranks a value set later.
        var view = new Border();
        view.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.Zero));
        SpotlightWindow.StartPop(view, reduced: false);
        Assert.Equal(0, view.Opacity);
        Assert.False(view.HasAnimatedProperties);
        var scale = Assert.IsType<ScaleTransform>(view.RenderTransform);
        Assert.Equal((0.97, 0.97), (scale.ScaleX, scale.ScaleY));
        SpotlightWindow.StartPop(view, reduced: true);
        Assert.Equal(1, view.Opacity);
        Assert.Same(Transform.Identity, view.RenderTransform);
    });

    [Fact]
    public void Over_the_glass_the_content_is_whole_before_the_window_shows_and_without_it_it_pops() => WpfTestThread.Run(() =>
    {
        // Quinn, #403: the glass shows after the first frame, so that frame must already hold the whole content, never a clear one.
        var view = new Border();
        view.BeginAnimation(UIElement.OpacityProperty, new System.Windows.Media.Animation.DoubleAnimation(0, 1, TimeSpan.Zero));
        SpotlightWindow.StartPop(view, reduced: false, glass: true);
        Assert.Equal(1, view.Opacity);
        Assert.False(view.HasAnimatedProperties);
        Assert.Same(Transform.Identity, view.RenderTransform);
        SpotlightWindow.StartPop(view, reduced: false, glass: false);
        Assert.Equal(0, view.Opacity);
        Assert.IsType<ScaleTransform>(view.RenderTransform);
    });

    [Fact]
    public void A_reopen_is_filled_before_any_layout_or_show() => WpfTestThread.Run(() =>
    {
        // Noor, #403: a page opens already filled. The rows, the chips and the preview are made by Open itself, before the window shows.
        using var rig = new Rig();
        rig.Type("vis");
        rig.View.Close();
        rig.View.Open();
        Assert.NotEmpty(rig.View.Shown);
        Assert.NotNull(rig.View.Selected);
        Assert.Contains(rig.View.Groups, g => g.Title == "Chippi");
    });

    [Fact]
    public void A_reopen_places_its_glass_at_the_new_height_not_the_last_open_s() => WpfTestThread.Run(() =>
    {
        // Quinn, #403: a plain measure of the hidden view kept the last open's height, and the glass took it.
        using var rig = new Rig();
        rig.Type("vis");
        double tall = rig.View.ActualHeight;
        rig.View.Close();
        // The preview column's fixed height would hold the reopen as tall: off, one row is short.
        Assert.True(rig.Module.SetSpotlightPreview(false));
        rig.View.Open("zzqx");
        SpotlightWindow.MeasureFresh(rig.View);
        double fresh = rig.View.DesiredSize.Height;
        Assert.True(fresh < tall, $"fixture: the reopen ({fresh}) should be shorter than the last open ({tall})");
        var first = SpotlightWindow.OpeningFrame(new Rect(0, 0, 2880, 1620), 1.5, rig.View);
        Assert.Equal(fresh * 1.5, first.Height, 3);
    });

    [Fact]
    public void Typing_groups_the_results_under_a_top_hit_and_their_kinds_with_the_web_last() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Type("vis");

        var titles = rig.View.Groups.Select(g => g.Title).ToList();
        Assert.Equal("Top hit", titles[0]);
        Assert.Equal("Visual Studio Code", rig.View.Groups[0].Rows.Single().Name);
        Assert.Equal("Web", titles[^1]);
        Assert.Contains("Windows", titles);
        Assert.Contains("Settings", titles);
        Assert.Equal(titles.Count, titles.Distinct().Count());
        Assert.DoesNotContain(rig.View.Groups.Skip(1).SelectMany(g => g.Rows), r => r.Name == "Visual Studio Code" && r.Kind == ResultKind.App);
    });

    [Fact]
    public void Each_heading_holds_eight_at_most() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig(apps: 40);
        rig.Type("app");

        var apps = rig.View.Groups.Single(g => g.Title == "Apps");
        Assert.Equal(CommandSearch.Rows, apps.Rows.Count);
    });

    [Fact]
    public void The_empty_field_shows_most_used_then_chippi() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Module.Search!.Picked("vis", Rig.Vsc(rig));
        rig.Open();

        Assert.Equal(["Most used", "Chippi"], rig.View.Groups.Select(g => g.Title));
        Assert.Equal("Visual Studio Code", rig.View.Groups[0].Rows[0].Name);
    });

    [Fact]
    public void A_sum_is_the_top_hit_and_the_preview_shows_the_answer() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Type("12*12");

        Assert.Equal(ResultKind.Answer, rig.View.Groups[0].Rows[0].Kind);
        Assert.Contains("144", rig.View.PreviewTexts);
    });

    [Fact]
    public void The_second_column_says_what_tells_a_row_apart_not_its_kind_again() => WpfTestThread.Run(() =>
    {
        var app = new Result("app:x", ResultKind.App, "Paint", "App", () => Task.CompletedTask);
        var setting = new Result("settings:ms-settings:easeofaccess-visualeffects", ResultKind.Settings, "Visual effects", "Windows Settings", () => Task.CompletedTask);
        var copy = new Result("chippi:clipboard/1", ResultKind.Clipboard, "visibility: hidden", "Copied today, 4:12 PM", () => Task.CompletedTask);

        Assert.Equal("", SpotlightView.Detail(app, "Apps"));
        Assert.Equal("App", SpotlightView.Detail(app, "Most used"));
        Assert.Equal("Accessibility", SpotlightView.Detail(setting, "Settings"));
        Assert.Equal("Today, 4:12 PM", SpotlightView.Detail(copy, "Clipboard"));
    });

    // ----- Modes -----

    [Fact]
    public void Ctrl_1_lists_every_app_a_to_z_and_typing_filters_them() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig(apps: 40);
        rig.Key(Key.D1, ModifierKeys.Control);

        Assert.Equal(SpotlightMode.Apps, rig.View.Mode);
        Assert.Equal(SpotlightView.AppsWidth, rig.View.FrameWidth);
        var all = rig.View.Shown;
        Assert.Equal(rig.Pc.Apps.Count, all.Count);
        Assert.All(all, r => Assert.Equal(ResultKind.App, r.Kind));
        Assert.Equal(all.OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).Select(r => r.Name), all.Select(r => r.Name));

        rig.Type("app 0");
        Assert.True(rig.View.Shown.Count > CommandSearch.Rows); // the grid isn't capped
        Assert.All(rig.View.Shown, r => Assert.Equal(ResultKind.App, r.Kind));
    });

    [Fact]
    public void A_mode_filters_its_kinds_and_backspace_on_the_empty_field_goes_back_to_all() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Key(Key.D3, ModifierKeys.Control);
        rig.Type("vis");
        Assert.Equal(SpotlightMode.Actions, rig.View.Mode);
        Assert.All(rig.View.Shown, r => Assert.Contains(r.Kind, new[] { ResultKind.Chippi, ResultKind.Settings, ResultKind.Value }));
        Assert.DoesNotContain(rig.View.Groups, g => g.Title is "Top hit" or "Web");

        rig.Type("");
        rig.Key(Key.Back);
        Assert.Equal(SpotlightMode.All, rig.View.Mode);
    });

    [Fact]
    public void Modes_off_in_settings_ignore_ctrl_numbers() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig(settings: new CommandBarSettings { SpotlightModes = false });
        rig.Key(Key.D2, ModifierKeys.Control);
        Assert.Equal(SpotlightMode.All, rig.View.Mode);
    });

    [Fact]
    public void The_files_mode_asks_windows_search_and_lists_only_files() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Key(Key.D2, ModifierKeys.Control);
        rig.Type("invoice");
        rig.View.FindFiles();
        Drain();

        Assert.Equal(["Files"], rig.View.Groups.Select(g => g.Title));
        Assert.Equal("Invoice-1182.pdf", rig.View.Selected!.Name);
        Assert.Contains("PDF · 214 KB · Today 09:12", rig.View.PreviewTexts);
    });

    // ----- The preview and the keys -----

    [Fact]
    public void An_app_offers_run_as_admin_and_show_in_finder_but_a_store_app_neither_unless_its_file_is_known() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Type("visual studio code");
        Assert.Equal(["Open", "Run as admin", "Show in Finder"], rig.View.Actions.Select(a => a.Name));

        rig.Type("terminal");
        Assert.Equal(["Open"], rig.View.Actions.Select(a => a.Name));
    });

    [Fact]
    public void A_copy_previews_its_whole_text() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Type("visibility");
        rig.Select(r => r.Kind == ResultKind.Clipboard);

        Assert.Contains(".hidden {\n  visibility: hidden;\n}", rig.View.PreviewTexts);
    });

    [Fact]
    public void Enter_opens_the_selection_and_ctrl_enter_shows_it_in_explorer_while_finder_is_off() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        int done = 0;
        rig.View.Done += _ => done++;
        rig.Key(Key.D2, ModifierKeys.Control);
        rig.Type("invoice");
        rig.View.FindFiles();
        Drain();

        rig.Key(Key.Enter, ModifierKeys.Control);
        Drain();
        Assert.Equal([Rig.Invoice], rig.Pc.Revealed);
        Assert.Empty(rig.Pc.Opened);
        Assert.Equal(1, done);

        rig.Open();
        rig.Key(Key.D2, ModifierKeys.Control);
        rig.Type("invoice");
        rig.View.FindFiles();
        Drain();
        rig.Key(Key.Enter);
        Drain();
        Assert.Equal([Rig.Invoice], rig.Pc.Opened);
        Assert.Equal(2, done);
    });

    [Fact]
    public void Tab_reaches_the_preview_actions_and_comes_back_to_the_field() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        rig.Type("visual studio code");
        rig.View.Field.Focus();

        rig.Key(Key.Tab);
        Assert.False(rig.View.Field.IsKeyboardFocusWithin);
        rig.Key(Key.Tab);
        rig.Key(Key.Tab);
        rig.Key(Key.Tab);
        Assert.True(rig.View.Field.IsKeyboardFocusWithin);
    });

    [Fact]
    public void A_failed_open_says_so_and_stays_open() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        int done = 0;
        rig.View.Done += _ => done++;
        rig.Pc.OpenError = new FileNotFoundException();
        rig.Type("visual studio code");
        rig.Key(Key.Enter);
        Drain();

        Assert.Equal(0, done);
        Assert.Equal("File not found", rig.View.StatusText);
    });

    [Fact]
    public void Esc_closes_and_gives_the_keyboard_back() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        bool? giveBack = null;
        rig.View.Done += back => giveBack = back;
        rig.Key(Key.Escape);
        Assert.True(giveBack);
    });

    [Fact]
    public void The_preview_pane_switch_hides_it() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig(settings: new CommandBarSettings { SpotlightPreview = false });
        rig.Type("visual studio code");
        Assert.Empty(rig.View.PreviewTexts);
    });

    // ----- The module -----

    [Fact]
    public void Outside_the_shell_search_keeps_its_island_page() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        Assert.True(rig.Module.SummonWith("port "));
        Assert.Equal([CommandBarModule.TileKey], rig.Summoned);
        Assert.Null(rig.Module.Spotlight);
    });

    [Fact]
    public void Only_a_press_outside_moments_ago_keeps_a_summon_from_reopening() => WpfTestThread.Run(() =>
    {
        // Esc (or a run) leaves no press: shortcut, Esc, shortcut opens it again, however early the clock reads.
        Assert.True(CommandBarModule.Reopens(null, 0));
        Assert.True(CommandBarModule.Reopens(null, long.MaxValue));
        // The bar's Search icon: its press closed Spotlight as a press outside a moment before the icon answers.
        Assert.False(CommandBarModule.Reopens(5_000, 5_000 + 120));
        Assert.True(CommandBarModule.Reopens(5_000, 5_000 + CommandBarModule.ToggleWindowMs + 1));
    });

    [Fact]
    public void Typing_while_an_action_runs_doesnt_lock_the_results_or_close_the_new_query() => WpfTestThread.Run(() =>
    {
        using var rig = new Rig();
        int done = 0, zooms = 0;
        rig.View.Done += _ => done++;
        var slow = new TaskCompletionSource();
        rig.Delay = () => slow.Task;
        rig.Zoom = () => { zooms++; return Task.CompletedTask; };
        rig.Type("delay");
        rig.Key(Key.Enter);
        rig.Type("zoom in");

        slow.SetResult();
        Drain();
        Assert.Equal(0, done); // the old action's end leaves the new query open

        rig.Key(Key.Enter);
        Drain();
        Assert.Equal(1, zooms);
        Assert.Equal(1, done);
    });

    [Fact]
    public void File_facts_read_as_kind_size_and_when() => WpfTestThread.Run(() =>
    {
        var now = new DateTime(2026, 12, 4, 15, 0, 0);
        Assert.Equal("PDF · 214 KB · Today 09:12", new FileFacts("PDF", 214_000, new DateTime(2026, 12, 4, 9, 12, 0), false).Line(now));
        Assert.Equal("ZIP · 1.5 MB · Yesterday 23:05", new FileFacts("ZIP", 1_500_000, new DateTime(2026, 12, 3, 23, 5, 0), false).Line(now));
        Assert.Equal("Folder · Nov 2", new FileFacts("Folder", 0, new DateTime(2026, 11, 2), true).Line(now));
    });

    // ----- Shots and timings -----

    [Fact]
    public void Shots() => WpfTestThread.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        bool light = Environment.GetEnvironmentVariable("CHIPPI_SHOTS_THEME") == "light";
        string theme = light ? "light" : "dark";
        using var rig = new Rig(light: light, apps: 30);
        rig.Module.Search!.Picked("", Rig.Vsc(rig));
        rig.Open();
        Save(Path.Combine(folder, $"spotlight-empty-{theme}.png"), rig.View, light);
        rig.Type("vis");
        rig.View.FindFiles();
        Drain();
        Save(Path.Combine(folder, $"spotlight-typed-{theme}.png"), rig.View, light);
        rig.Select(r => r.Kind == ResultKind.Clipboard);
        Save(Path.Combine(folder, $"spotlight-clipboard-{theme}.png"), rig.View, light);
        rig.Type("12*12");
        Save(Path.Combine(folder, $"spotlight-math-{theme}.png"), rig.View, light);
        rig.Type("");
        rig.Key(Key.D2, ModifierKeys.Control);
        rig.Type("invoice");
        rig.View.FindFiles();
        Drain();
        Save(Path.Combine(folder, $"spotlight-files-{theme}.png"), rig.View, light);
        rig.Type("");
        rig.Key(Key.D1, ModifierKeys.Control);
        Save(Path.Combine(folder, $"spotlight-apps-{theme}.png"), rig.View, light);
        rig.Key(Key.D1, ModifierKeys.Control);
        rig.Type("nothing like this");
        Save(Path.Combine(folder, $"spotlight-none-{theme}.png"), rig.View, light);
    });

    [Fact]
    public void Timings() => WpfTestThread.Run(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_SPOTLIGHT_TIMINGS") is not { Length: > 0 } report)
            return;
        using var rig = new Rig(apps: 300);
        var lines = new StringBuilder("Spotlight over 300 apps, fake PC (fixture icons), laid out at 680" + Environment.NewLine);
        var opens = new List<double>();
        for (int i = 0; i < 21; i++)
        {
            var timer = Stopwatch.StartNew();
            rig.Open();
            rig.Lay();
            opens.Add(timer.Elapsed.TotalMilliseconds);
        }
        lines.AppendLine($"open: first {opens[0]:0.0} ms, median {Median(opens.Skip(1)):0.0} ms, max {opens.Skip(1).Max():0.0} ms");
        var keys = new List<double>();
        foreach (string text in new[] { "v", "vi", "vis", "visu", "visua", "visual", "visual ", "visual s", "a", "ap", "app", "app 1", "app 12" })
        {
            var timer = Stopwatch.StartNew();
            rig.Type(text);
            keys.Add(timer.Elapsed.TotalMilliseconds);
        }
        lines.AppendLine($"keystroke: median {Median(keys):0.0} ms, max {keys.Max():0.0} ms ({keys.Count} keys)");
        rig.Type("");
        var timer2 = Stopwatch.StartNew();
        rig.Key(Key.D1, ModifierKeys.Control);
        lines.AppendLine($"apps grid (300): {timer2.Elapsed.TotalMilliseconds:0.0} ms");
        File.AppendAllText(report, lines.ToString());
    });

    private static double Median(IEnumerable<double> values)
    {
        var sorted = values.OrderBy(v => v).ToList();
        return sorted[sorted.Count / 2];
    }

    /// <summary>The frame over a wallpaper, at 1x and 2x, as it sits on the screen.</summary>
    private static void Save(string path, SpotlightView view, bool light)
    {
        view.UpdateLayout();
        const double margin = 40;
        double width = view.ActualWidth + 2 * margin, height = view.ActualHeight + 2 * margin;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var wall = light
                ? new LinearGradientBrush([new GradientStop(Color.FromRgb(0xF3, 0xC9, 0xA8), 0), new GradientStop(Color.FromRgb(0xA8, 0xC8, 0xF0), 0.6), new GradientStop(Color.FromRgb(0xD9, 0xB8, 0xF5), 1)], 35)
                : new LinearGradientBrush([new GradientStop(Color.FromRgb(0x1C, 0x2B, 0x4A), 0), new GradientStop(Color.FromRgb(0x4A, 0x2A, 0x5C), 0.6), new GradientStop(Color.FromRgb(0x12, 0x3A, 0x3A), 1)], 35);
            dc.DrawRectangle(wall, null, new Rect(0, 0, width, height));
            dc.DrawRectangle(new VisualBrush(view), null, new Rect(margin, margin, view.ActualWidth, view.ActualHeight));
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

    private static void Drain()
    {
        for (int i = 0; i < 3; i++)
        {
            var frame = new DispatcherFrame();
            Dispatcher.CurrentDispatcher.BeginInvoke(DispatcherPriority.ContextIdle, () => frame.Continue = false);
            Dispatcher.PushFrame(frame);
        }
    }

    // ----- The rig -----

    private sealed class Rig : IDisposable
    {
        public const string Invoice = @"C:\Users\fixture\Downloads\Invoice-1182.pdf";
        private readonly string _directory = Path.Combine(Path.GetTempPath(), "chippi-tests", "spotlight-" + Guid.NewGuid().ToString("N"));
        private readonly System.Windows.Interop.HwndSource _source;
        public FakePc Pc { get; }
        public FakeSettings Settings { get; } = new();
        public CommandBarModule Module { get; }
        public SpotlightView View { get; }
        public List<string> Summoned { get; } = [];
        public Func<Task> Zoom { get; set; } = () => Task.CompletedTask;
        public Func<Task> Delay { get; set; } = () => Task.CompletedTask;

        public Rig(CommandBarSettings? settings = null, bool light = false, int apps = 0)
        {
            Settings.Value = settings ?? new CommandBarSettings();
            Pc = new FakePc(apps);
            Module = new CommandBarModule(() => Pc, () => new FakeHotkey());
            Module.StartAsync(new ModuleContext(CommandBarModule.Id, Settings, NullLogger.Instance, new IslandActivityHub().CreatePublisher(CommandBarModule.Id), new FakeUi())
            {
                Commands = () =>
                [
                    new ChippiCommand("clipboard/open", "Clipboard", "Clipboard", () => Task.CompletedTask) { Kind = ChippiCommandKind.Page },
                    new ChippiCommand("shelf/open", "Shelf", "Inbox", () => Task.CompletedTask) { Kind = ChippiCommandKind.Page },
                    new ChippiCommand("system/open", "System", "Activity", () => Task.CompletedTask) { Kind = ChippiCommandKind.Page },
                    new ChippiCommand("magnifier/zoom", "Zoom in", "ZoomIn", () => Zoom()) { Words = "vision magnify", Detail = "Magnifier" },
                    new ChippiCommand("fixture/delay", "Delay", "Clock", () => Delay()) { Detail = "Fixture" },
                ],
                SearchCommands = text => text.Length >= 2 && "visibility: hidden".Contains(text, StringComparison.OrdinalIgnoreCase)
                    ? [new ChippiCommand("clipboard/7", "visibility: hidden", "Clipboard", () => Task.CompletedTask)
                        { Kind = ChippiCommandKind.Paste, Detail = "Copied today, 4:12 PM", Preview = ".hidden {\n  visibility: hidden;\n}" }]
                    : [],
                DataDirectory = _directory,
                SummonIslandPage = key => { Summoned.Add(key); return true; },
            }, default).GetAwaiter().GetResult();
            View = new SpotlightView(Module, new SpotlightPalette(light, blurred: true)) { Now = () => new DateTime(2026, 12, 4, 15, 0, 0) };
            _source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("spotlight-test") { Width = 1, Height = 1, WindowStyle = 0 }) { RootVisual = View };
            Open();
        }

        public static Result Vsc(Rig rig) => rig.Module.Search!.Groups("visual studio code", [], []).SelectMany(g => g.Rows).First(r => r.Kind == ResultKind.App);

        public void Open()
        {
            View.Open();
            Lay();
        }

        public void Lay()
        {
            View.Measure(new Size(View.FrameWidth, double.PositiveInfinity));
            View.Arrange(new Rect(View.DesiredSize));
            View.UpdateLayout();
        }

        public void Type(string text)
        {
            View.Field.Text = text;
            View.Field.CaretIndex = text.Length;
            Lay();
        }

        public void Select(Func<Result, bool> which)
        {
            int index = View.Shown.ToList().FindIndex(r => which(r));
            Assert.True(index >= 0);
            View.Field.Focus();
            for (int i = View.Shown.ToList().IndexOf(View.Selected!); i < index; i++)
                Key(System.Windows.Input.Key.Down);
            Assert.True(which(View.Selected!));
            Lay();
        }

        public void Key(Key key, ModifierKeys modifiers = ModifierKeys.None)
        {
            View.Modifiers = () => modifiers;
            var target = (IInputElement?)Keyboard.FocusedElement as UIElement is { } focused && View.IsAncestorOf((DependencyObject)focused) ? (IInputElement)focused : View.Field;
            target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Lay();
        }

        public void Dispose()
        {
            View.Close();
            if (Module.Search is { } search)
                foreach (var field in search.GetType().GetFields(BindingFlags.Instance | BindingFlags.NonPublic))
                    if (field.GetValue(search) is Uses uses)
                        uses.Saved.GetAwaiter().GetResult();
            Module.StopAsync(default).GetAwaiter().GetResult();
            _source.RootVisual = null;
            _source.Dispose();
            if (Directory.Exists(_directory))
                Directory.Delete(_directory, recursive: true);
        }
    }

    private sealed class FakePc : IPc
    {
        public FakePc(int apps)
        {
            Apps = [
                new("Visual Studio Code", @"{6D809377-6AF0-444B-8957-A3773F02200E}\Microsoft VS Code\Code.exe"),
                new("Terminal", "Microsoft.WindowsTerminal_8wekyb3d8bbwe!App"),
                new("Microsoft Edge", "MSEdge"),
                new("Paint", "Microsoft.Paint_8wekyb3d8bbwe!App"),
                .. Enumerable.Range(1, apps).Select(i => new StartApp($"App {i:000}", $"Fixture.App{i}")),
            ];
        }

        public IReadOnlyList<StartApp> Apps { get; }
        public List<string> Opened { get; } = [];
        public List<string> Revealed { get; } = [];
        public Exception? OpenError { get; set; }
        public event Action? AppsChanged { add { } remove { } }
        public void RefreshApps() { }
        public IReadOnlyList<OpenWindow> Windows() => [new(42, "dock.html — Chippi", "Visual Studio Code")];
        public Task<IReadOnlyList<FoundFile>> FindFilesAsync(string text, int count, CancellationToken ct) =>
            Task.FromResult<IReadOnlyList<FoundFile>>(text.StartsWith("inv", StringComparison.OrdinalIgnoreCase)
                ? [new(Rig.Invoice, "Invoice-1182.pdf", "Downloads", false), new(@"C:\Users\fixture\Downloads\Invoice-1190.pdf", "Invoice-1190.pdf", "Downloads", false),
                   new(@"C:\Users\fixture\Documents\Quarterly invoice.pdf", "Quarterly invoice.pdf", "Documents", false)]
                : text.StartsWith("vis", StringComparison.OrdinalIgnoreCase)
                ? [new(@"C:\Users\fixture\Documents\Vision brief.pdf", "Vision brief.pdf", "Documents", false), new(@"C:\Users\fixture\Downloads\visuals-2026.zip", "visuals-2026.zip", "Downloads", false)]
                : []);
        public void Open(string target)
        {
            if (OpenError is { } error)
                throw error;
            Opened.Add(target);
        }
        public void Switch(nint window) { }
        public Task<ImageSource?> AppIconAsync(StartApp app, int pixels) => Task.FromResult<ImageSource?>(null);
        public Task<FileFacts?> FileFactsAsync(string path) =>
            Task.FromResult<FileFacts?>(path == Rig.Invoice ? new FileFacts("PDF", 214_000, new DateTime(2026, 12, 4, 9, 12, 0), false) : null);
        public string? AppFile(StartApp app) => app.IsStore ? null : app.ParsingName.StartsWith('{') ? @"C:\Program Files\Microsoft VS Code\Code.exe" : null;
        public void RunAsAdmin(StartApp app) => throw new InvalidOperationException("Tests never run as admin");
        public void Reveal(string path) => Revealed.Add(path);
        public void Dispose() { }
    }

    private sealed class FakeSettings : IModuleSettings
    {
        public CommandBarSettings Value { get; set; } = new();
        public T Get<T>() where T : class, new() => (T)(object)Value;
        public void Save<T>(T value) where T : class => Value = (CommandBarSettings)(object)value;
    }

    private sealed class FakeUi : IModuleUi
    {
        public IIslandTile AddIslandTile(IslandTileSpec spec) => new IslandTileContribution(CommandBarModule.Id, spec);
        public void SetSettingsPage(Func<string?, object> page) { }
    }

    private sealed class FakeHotkey : IHotkey
    {
        public bool Register(KeyShortcut shortcut, Action pressed) => true;
        public void Dispose() { }
    }
}
