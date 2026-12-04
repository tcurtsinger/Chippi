// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Core.Admin;
using Chippi.Core.Shortcuts;
using Chippi.Features.MacDesktop.ForceQuit;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// Force Quit without the desktop: the model over a fake PC and a fake admin helper, the panel laid out in an unshown source. Nothing is listed or
/// ended on the PC and no helper or UAC starts. With CHIPPI_ISLAND_SHOTS it saves force-quit-*.png; CHIPPI_FORCE_QUIT_TIMINGS names a report of
/// opening with 8 and 60 apps and a press on an arrow.
/// </summary>
public sealed class ForceQuitTests
{
    private const long Start = 133_000_000_000_000_000;

    // ----- The model -----

    [Fact]
    public void It_opens_on_the_app_in_front_and_keeps_the_selection_on_the_same_process()
    {
        var pc = new FakePc(Apps());
        var model = new ForceQuitModel(pc, () => null);
        model.Open();
        Assert.Equal("Teams", model.Current!.Name);
        model.Move(2);
        Assert.Equal("Visual Studio Code", model.Current!.Name);
        model.Move(99);
        Assert.Equal("Notes", model.Current!.Name);
        model.Move(-99);
        Assert.Equal(0, model.Selected);
        model.Select(2);
        pc.List = [.. pc.List.Where(a => a.Name != "Microsoft Edge")];
        model.Refresh();
        Assert.Equal("Visual Studio Code", model.Current!.Name);
        // The same PID with another start time is another process: the selection doesn't follow it.
        pc.List = [.. pc.List.Select(a => a.Name == "Visual Studio Code" ? a with { StartTime = Start + 9 } : a)];
        model.Refresh();
        Assert.Equal(0, model.Selected);
    }

    [Fact]
    public async Task Ending_one_of_his_own_apps_asks_first_and_never_touches_the_helper()
    {
        var pc = new FakePc(Apps());
        var helper = new FakeHelper();
        var model = new ForceQuitModel(pc, () => helper);
        model.Open();
        Assert.Null(model.Asking);
        await model.ConfirmAsync(); // nothing asked: nothing ends
        Assert.Empty(pc.Ended);
        model.Ask();
        Assert.Equal("Teams", model.Asking!.Name);
        model.Cancel();
        Assert.Null(model.Asking);
        Assert.Empty(pc.Ended);
        model.Ask();
        pc.OnEnd = app => pc.List = [.. pc.List.Where(a => a.Pid != app.Pid)];
        await model.ConfirmAsync();
        Assert.Equal([$"Teams {Start + 1}"], pc.Ended);
        Assert.Empty(helper.Ended);
        Assert.Null(model.Asking);
        Assert.Null(model.Status);
        Assert.DoesNotContain(model.Apps, a => a.Name == "Teams");
        Assert.Equal("Microsoft Edge", model.Current!.Name);
    }

    [Theory]
    [InlineData(0, null)]
    [InlineData(1, null)]
    [InlineData(2, null)]
    [InlineData(3, "Force quit failed")]
    public async Task What_ending_his_own_app_says(int outcome, string? status)
    {
        var pc = new FakePc(Apps()) { Outcome = (QuitOutcome)outcome };
        var model = new ForceQuitModel(pc, () => null);
        model.Open();
        model.Ask();
        await model.ConfirmAsync();
        Assert.Equal(status, model.Status);
    }

    [Fact]
    public async Task An_admin_app_ends_through_EndApp_with_its_pid_start_time_and_path()
    {
        var pc = new FakePc(Apps());
        var helper = new FakeHelper();
        var model = new ForceQuitModel(pc, () => helper);
        model.Open();
        model.Select(3);
        Assert.True(model.Current!.Admin);
        model.Ask();
        var ending = model.ConfirmAsync();
        Assert.True(model.Busy);
        helper.Answer(AdminPortState.Freed);
        await ending;
        Assert.Equal([new AdminApp(4004, Start + 4, @"C:\Program Files\PowerShell\7\pwsh.exe")], helper.Ended);
        Assert.Empty(pc.Ended);
        Assert.False(model.Busy);
        Assert.Null(model.Status);
    }

    [Theory]
    [InlineData(AdminPortState.Freed, null)]
    [InlineData(AdminPortState.AlreadyClosed, null)]
    [InlineData(AdminPortState.Changed, null)]
    [InlineData(AdminPortState.Kept, "Kept")]
    [InlineData(AdminPortState.NeedsAdmin, "Needs admin")]
    [InlineData(AdminPortState.Failed, "Force quit failed")]
    public async Task What_the_helper_says_reads_as_one_or_two_words(AdminPortState state, string? status)
    {
        var helper = new FakeHelper();
        var model = new ForceQuitModel(new FakePc(Apps()), () => helper);
        model.Open();
        model.Select(3);
        model.Ask();
        var ending = model.ConfirmAsync();
        helper.Answer(state);
        await ending;
        Assert.Equal(status, model.Status);
    }

    [Fact]
    public async Task Without_a_helper_or_a_path_an_admin_app_needs_admin_and_a_throw_fails()
    {
        var model = new ForceQuitModel(new FakePc(Apps()), () => null);
        model.Open();
        model.Select(3);
        model.Ask();
        await model.ConfirmAsync();
        Assert.Equal("Needs admin", model.Status);

        var helper = new FakeHelper();
        var pathless = new ForceQuitModel(new FakePc([new QuitApp(9, "Tool", "", Start, false, true)]), () => helper);
        pathless.Open();
        pathless.Ask();
        await pathless.ConfirmAsync();
        Assert.Equal("Needs admin", pathless.Status);
        Assert.Empty(helper.Ended);

        var broken = new ForceQuitModel(new FakePc(Apps()) { Throw = true }, () => null);
        broken.Open();
        broken.Ask();
        await broken.ConfirmAsync();
        Assert.Equal("Force quit failed", broken.Status);
    }

    [Fact]
    public async Task While_an_end_is_in_flight_nothing_else_moves()
    {
        var helper = new FakeHelper();
        var pc = new FakePc(Apps());
        var model = new ForceQuitModel(pc, () => helper);
        model.Open();
        model.Select(3);
        model.Ask();
        var ending = model.ConfirmAsync();
        model.Cancel();
        model.Move(1);
        model.Ask();
        pc.List = [];
        model.Refresh();
        Assert.Equal(3, model.Selected);
        Assert.Equal("PowerShell", model.Asking!.Name);
        Assert.NotEmpty(model.Apps);
        helper.Answer(AdminPortState.Freed);
        await ending;
    }

    // ----- Esc -----

    [Fact]
    public void Ctrl_Alt_Esc_is_the_default_and_the_menu_and_shortcut_follow_the_shell() => IconStyleTests.OnSta(() =>
    {
        var keys = new KeyShortcut(ShortcutModifiers.Control | ShortcutModifiers.Alt, KeyShortcut.Escape);
        Assert.Equal(keys, new MacDesktopSettings().ForceQuitShortcut);
        var registrar = new LaunchpadTests.Registrar();
        var settings = new LaunchpadTests.MemorySettings { Value = new MacDesktopSettings { Style = DesktopStyle.Windows, MenuBar = false, Dock = false } };
        var module = new MacDesktopModule(canTakeTaskbar: () => false);
        module.StartAsync(new Chippi.Core.Modules.ModuleContext(MacDesktopModule.Id, settings, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            new Chippi.Core.Island.IslandActivityHub().CreatePublisher(MacDesktopModule.Id), new LaunchpadTests.Ui())
        { Shortcuts = new ShortcutService(registrar) }, default).GetAwaiter().GetResult();
        try
        {
            Assert.Null(module.ForceQuitHeld);
            module.ApplyAsync(settings.Value with { Style = DesktopStyle.MacStyle }).GetAwaiter().GetResult();
            Assert.Equal(keys, module.ForceQuitHeld);
            Assert.Equal("Ctrl+Alt+Esc", module.ForceQuitHeld!.ToString());
            module.ApplyAsync(settings.Value with { Style = DesktopStyle.Windows }).GetAwaiter().GetResult();
            Assert.Null(module.ForceQuitHeld);
        }
        finally { module.StopAsync(default).GetAwaiter().GetResult(); }
    });

    // ----- The panel -----

    [Fact]
    public void The_panel_lists_each_app_with_not_responding_and_the_shield_and_asks_by_name() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig(Apps());
        Assert.Equal(["Teams · Not responding", "Microsoft Edge", "Visual Studio Code", "PowerShell · admin", "Spotify", "Notes"], rig.View.RowTexts);
        Assert.Equal("Ctrl+Alt+Esc", rig.View.Footer);
        Assert.True(rig.View.CanForceQuit);
        rig.Key(Key.Down);
        Assert.Equal(1, rig.Model.Selected);
        rig.Key(Key.End);
        Assert.Equal(5, rig.Model.Selected);
        rig.Key(Key.Home);
        rig.Key(Key.Enter);
        Assert.Equal("Force quit Teams?", rig.View.Question);
        Assert.False(rig.View.CanForceQuit);
        rig.Key(Key.Escape); // the question first
        Assert.Null(rig.View.Question);
        int dismissed = 0;
        rig.View.Dismissed += () => dismissed++;
        rig.Key(Key.Escape);
        Assert.Equal(1, dismissed);
    });

    [Fact]
    public void A_held_Enter_opens_the_question_once_and_ends_nothing_and_Force_quit_ends_exactly_once() => IconStyleTests.OnSta(() =>
    {
        foreach (int row in new[] { 0, 3 }) // one of his own apps, then one running as admin
        {
            var helper = new FakeHelper();
            var rig = new Rig(Apps(), helper: helper);
            rig.Model.Select(row);
            rig.Lay();
            rig.Press(rig.View, Key.Enter); // the press that opens the question, still held
            Assert.NotNull(rig.View.Question);
            rig.Pump();
            var cancel = rig.View.CancelButton;
            Assert.Same(cancel, FocusManager.GetFocusedElement(FocusManager.GetFocusScope(cancel)));
            // Windows repeats a held key on whatever has the keyboard: neither button may act on it.
            for (int i = 0; i < 30; i++)
            {
                rig.Press(rig.View.ConfirmButton, Key.Enter);
                rig.Press(rig.View.CancelButton, Key.Enter);
            }
            Assert.Empty(rig.Pc.Ended);
            Assert.Empty(helper.Ended);
            Assert.NotNull(rig.View.Question);
            rig.Release(Key.Enter);
            rig.View.ConfirmButton.RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
            if (row == 3)
                helper.Answer(AdminPortState.Freed);
            rig.Pump();
            Assert.Equal(row == 0 ? 1 : 0, rig.Pc.Ended.Count);
            Assert.Equal(row == 3 ? 1 : 0, helper.Ended.Count);
        }
    });

    [Fact]
    public void After_Enter_comes_up_Enter_on_the_question_presses_Cancel()
    {
        IconStyleTests.OnSta(() =>
        {
            var rig = new Rig(Apps());
            rig.Press(rig.View, Key.Enter);
            rig.Release(Key.Enter);
            rig.Press(rig.View.CancelButton, Key.Enter);
            Assert.Null(rig.View.Question);
            Assert.Empty(rig.Pc.Ended);
        });
    }

    [Fact]
    public void A_failure_shows_in_the_footer_until_the_next_change() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig(Apps(), outcome: QuitOutcome.Failed);
        rig.Key(Key.Enter);
        rig.Model.ConfirmAsync().GetAwaiter().GetResult();
        rig.Lay();
        Assert.Equal("Force quit failed", rig.View.Footer);
        rig.Key(Key.Down);
        Assert.Equal("Ctrl+Alt+Esc", rig.View.Footer);
    });

    [Fact]
    public void With_no_apps_it_says_so_and_offers_nothing() => IconStyleTests.OnSta(() =>
    {
        var rig = new Rig([]);
        Assert.Empty(rig.View.RowTexts);
        Assert.False(rig.View.CanForceQuit);
        rig.Key(Key.Enter);
        Assert.Null(rig.View.Question);
    });

    [Fact]
    public void Shots() => IconStyleTests.OnSta(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is not { Length: > 0 } output)
            return;
        Directory.CreateDirectory(output);
        var rig = new Rig(Apps());
        Save(Path.Combine(output, "force-quit.png"), rig);
        rig.Key(Key.Enter);
        Save(Path.Combine(output, "force-quit-confirm.png"), rig);
        rig.Key(Key.Escape);
        rig.Model.Select(3);
        rig.Lay();
        Save(Path.Combine(output, "force-quit-admin.png"), rig);
        var failed = new Rig(Apps(), outcome: QuitOutcome.Failed);
        failed.Key(Key.Enter);
        failed.Model.ConfirmAsync().GetAwaiter().GetResult();
        failed.Lay();
        Save(Path.Combine(output, "force-quit-failed.png"), failed);
        var dense = new Rig(Apps(), blurred: false);
        Save(Path.Combine(output, "force-quit-no-transparency.png"), dense);
        Save(Path.Combine(output, "force-quit-empty.png"), new Rig([]));
    });

    [Fact]
    public void Timings() => IconStyleTests.OnSta(() =>
    {
        if (Environment.GetEnvironmentVariable("CHIPPI_FORCE_QUIT_TIMINGS") is not { Length: > 0 } report)
            return;
        var lines = new StringBuilder("Force Quit, fixture apps (no icons read), laid out offscreen" + Environment.NewLine);
        foreach (int count in new[] { 8, 60 })
        {
            var apps = Enumerable.Range(0, count).Select(i => new QuitApp(1000 + i, $"App {i}", $@"C:\Apps\app{i}.exe", Start + i, i % 7 == 0, i % 5 == 0)).ToArray();
            var cold = Stopwatch.StartNew();
            var rig = new Rig(apps);
            lines.AppendLine($"{count} apps, open cold (model, panel, layout): {cold.Elapsed.TotalMilliseconds:0.0} ms");
            var warm = new List<double>();
            for (int i = 0; i < 11; i++)
            {
                var timer = Stopwatch.StartNew();
                rig.Model.Open();
                rig.Lay();
                warm.Add(timer.Elapsed.TotalMilliseconds);
            }
            lines.AppendLine($"{count} apps, open warm: median {warm.Order().ElementAt(5):0.0} ms, max {warm.Max():0.0} ms");
            var arrow = Stopwatch.StartNew();
            rig.Key(Key.Down);
            lines.AppendLine($"{count} apps, arrow: {arrow.Elapsed.TotalMilliseconds:0.0} ms");
        }
        File.AppendAllText(report, lines.ToString());
    });

    // ----- Fixtures -----

    private static IReadOnlyList<QuitApp> Apps() =>
    [
        new(1001, "Teams", @"C:\Users\Fixture\AppData\Local\Microsoft\Teams\ms-teams.exe", Start + 1, NotResponding: true, Admin: false),
        new(2002, "Microsoft Edge", @"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", Start + 2, false, false),
        new(3003, "Visual Studio Code", @"C:\Users\Fixture\AppData\Local\Programs\Microsoft VS Code\Code.exe", Start + 3, false, false),
        new(4004, "PowerShell", @"C:\Program Files\PowerShell\7\pwsh.exe", Start + 4, false, Admin: true),
        new(5005, "Spotify", @"C:\Users\Fixture\AppData\Roaming\Spotify\Spotify.exe", Start + 5, false, false),
        new(6006, "Notes", @"C:\Program Files\Chippi\Chippi.exe", Start + 6, false, false),
    ];

    private static readonly Size Area = new(640, 480);

    private static void Save(string path, Rig rig)
    {
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            dc.DrawRectangle(new LinearGradientBrush([new GradientStop(Color.FromRgb(0x1C, 0x2B, 0x4A), 0), new GradientStop(Color.FromRgb(0x4A, 0x2A, 0x5C), 0.6), new GradientStop(Color.FromRgb(0x12, 0x3A, 0x3A), 1)], 35), null, new Rect(Area));
            var size = rig.View.RenderSize;
            dc.DrawRectangle(new VisualBrush(rig.View), null, new Rect((Area.Width - size.Width) / 2, (Area.Height - size.Height) / 2, size.Width, size.Height));
        }
        var bitmap = new RenderTargetBitmap((int)Area.Width * 2, (int)Area.Height * 2, 192, 192, PixelFormats.Pbgra32);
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
        public ForceQuitModel Model { get; }
        public ForceQuitView View { get; }

        public Rig(IReadOnlyList<QuitApp> apps, bool blurred = true, QuitOutcome outcome = QuitOutcome.Done, FakeHelper? helper = null)
        {
            Pc = new FakePc(apps) { Outcome = outcome };
            Model = new ForceQuitModel(Pc, () => helper);
            View = new ForceQuitView(Model, (path, _) => Task.FromResult<ImageSource?>(Icon(path)), blurred);
            _source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("force-quit-test") { Width = 1, Height = 1, WindowStyle = 0 }) { RootVisual = View };
            Model.Open();
            View.SetShortcut("Ctrl+Alt+Esc");
            Lay();
        }

        public void Lay()
        {
            View.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            View.Arrange(new Rect(View.DesiredSize));
            View.UpdateLayout();
        }

        /// <summary>A key going down on <paramref name="target"/> as Windows routes it: the tunnel from the view, then, unless handled, the bubble.</summary>
        public void Press(UIElement target, Key key)
        {
            var preview = new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent };
            target.RaiseEvent(preview);
            if (!preview.Handled)
                target.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = Keyboard.KeyDownEvent });
            Lay();
        }

        public void Release(Key key) => View.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = Keyboard.PreviewKeyUpEvent });

        /// <summary>Runs what the view queued on its dispatcher (the question's focus, an end's continuation).</summary>
        public void Pump()
        {
            var frame = new System.Windows.Threading.DispatcherFrame();
            View.Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Background, () => frame.Continue = false);
            System.Windows.Threading.Dispatcher.PushFrame(frame);
            Lay();
        }

        public void Key(Key key)
        {
            View.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, _source, 0, key) { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Lay();
        }
    }

    /// <summary>A plain rounded square per app, its color from the path, standing in for the app's icon.</summary>
    private static ImageSource Icon(string path)
    {
        byte hue = (byte)(path.Aggregate(17, (h, c) => h * 31 + c) & 0xFF);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
            dc.DrawRoundedRectangle(new SolidColorBrush(Color.FromRgb((byte)(80 + hue / 2), (byte)(200 - hue / 3), (byte)(120 + hue / 4))), null, new Rect(2, 2, 32, 32), 8, 8);
        var bitmap = new RenderTargetBitmap(36, 36, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    private sealed class FakePc(IReadOnlyList<QuitApp> apps) : IForceQuitPc
    {
        public IReadOnlyList<QuitApp> List { get; set; } = apps;
        public QuitOutcome Outcome { get; set; } = QuitOutcome.Done;
        public bool Throw { get; set; }
        public Action<QuitApp>? OnEnd { get; set; }
        public List<string> Ended { get; } = [];
        public IReadOnlyList<QuitApp> Apps() => List;

        public QuitOutcome End(QuitApp app)
        {
            if (Throw)
                throw new InvalidOperationException("Refused");
            Ended.Add($"{app.Name} {app.StartTime}");
            OnEnd?.Invoke(app);
            return Outcome;
        }
    }

    /// <summary>Answers EndApp when the test says; refuses everything else. No helper, no prompt.</summary>
    private sealed class FakeHelper : IAdminHelper
    {
        private TaskCompletionSource<AdminPortResult>? _pending;
        public List<AdminApp> Ended { get; } = [];

        public Task<AdminPortResult> EndAppAsync(AdminApp app, CancellationToken ct = default)
        {
            Ended.Add(app);
            _pending = new TaskCompletionSource<AdminPortResult>();
            return _pending.Task;
        }

        public void Answer(AdminPortState state) => _pending!.SetResult(new AdminPortResult(AdminPortVerb.End, state));

        public Task<IReadOnlyList<AdminUpdateResult>> UpdatePackagesAsync(IReadOnlyList<AdminUpdateItem> items, IProgress<AdminUpdateProgress>? progress = null, CancellationToken ct = default) => throw new InvalidOperationException("Force Quit updates nothing");
        public Task<AdminPortResult> CloseProcessAsync(AdminEndpoint endpoint, CancellationToken ct = default) => throw new InvalidOperationException("Force Quit closes no port");
        public Task<AdminPortResult> EndProcessAsync(AdminEndpoint endpoint, CancellationToken ct = default) => throw new InvalidOperationException("Force Quit ends no port");
        public Task<AdminPortResult> StopServiceAsync(string serviceName, AdminEndpoint endpoint, CancellationToken ct = default) => throw new InvalidOperationException("Force Quit stops no service");
    }
}
