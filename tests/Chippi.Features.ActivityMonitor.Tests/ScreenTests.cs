// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Features.ActivityMonitor.Engine;
using Chippi.Features.ActivityMonitor.Views;
using Chippi.Island.Tests;
using Chippi.UI.Controls;

namespace Chippi.Features.ActivityMonitor.Tests;

/// <summary>
/// Activity Monitor's window content, built and laid out offscreen over a fake PC: nothing shows, reads or ends a real process. With
/// CHIPPI_ISLAND_SHOTS it saves each tab and state (CHIPPI_SHOTS_THEME=light for light); with CHIPPI_ACTIVITY_TIMINGS it writes the time of
/// one real read of every process on this PC (read-only) and of the window's content opening over it.
/// </summary>
public sealed class ScreenTests
{
    private const double Width = 1200, Height = 760;

    private static bool Light => WpfTestThread.ShotsTheme == "Light";

    private static AmProcess P(int pid, string exe, double cpu, string time, int threads, ulong memory, string user, long start = 1000, int parent = 0) =>
        new(pid, Morning + start * TimeSpan.TicksPerSecond, parent, exe, exe)
        {
            Cpu = cpu, CpuTime = TimeSpan.Parse(time, CultureInfo.InvariantCulture), Threads = threads, Handles = threads * 31, Memory = memory, User = user,
            Mine = user == "travis", Protected = user != "travis", Path = $@"C:\Program Files\{exe}",
            Reads = (ulong)threads * 3_000_000, Writes = (ulong)threads * 1_000_000, ReadRate = cpu * 12_000, WriteRate = cpu * 5_000,
            Private = memory / 10 * 7, Connections = threads / 12, Endpoints = Endpoints(pid, threads / 12),
            Gpu = exe == "dwm.exe" ? 7.2 : exe == "msedge.exe" ? 3.1 : 0, GpuMemory = exe == "msedge.exe" ? 312_000_000UL : null,
            GpuEngine = exe is "dwm.exe" or "msedge.exe" ? "3D" : null,
        };

    private static AmConnection[] Endpoints(int pid, int count) =>
    [
        .. Enumerable.Range(0, count).Select(i => (pid + i) % 3 == 0
            ? new AmConnection("UDP", $"0.0.0.0:{5000 + (pid + i * 7) % 4000}", "—", "—")
            : new AmConnection("TCP", $"192.168.1.20:{50000 + (pid + i * 13) % 9000}", $"20.42.65.{(pid + i) % 250}:443", i % 4 == 3 ? "Time wait" : "Established")),
    ];

    private const ulong MB = 1024 * 1024;

    /// <summary>The fixture's processes started this morning, a second apart by their start number.</summary>
    private static readonly long Morning = new DateTime(2026, 12, 4, 14, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();

    /// <summary>The mock's processes: an Edge with 14 children, a hung Teams, an admin PowerShell, Windows' own and one Windows won't open.</summary>
    internal static List<AmProcess> Mock()
    {
        var list = new List<AmProcess>
        {
            P(4000, "msedge.exe", 18.4, "01:42:10", 86, 1412 * MB, "travis", start: 500) with { IsApp = true },
            P(4037, "Code.exe", 9.1, "00:38:02", 54, 980 * MB, "travis") with { IsApp = true },
            P(4074, "ms-teams.exe", 6.3, "00:21:44", 61, 742 * MB, "travis") with { IsApp = true, Hung = true },
            P(4111, "pwsh.exe", 2.2, "00:01:13", 18, 96 * MB, "travis") with { Admin = true, Mine = true, Protected = false },
            P(4148, "Spotify.exe", 1.8, "00:12:31", 44, 412 * MB, "travis") with { IsApp = true },
            P(4185, "Chippi.exe", 0.9, "00:04:20", 37, 188 * MB, "travis"),
            P(4222, "dwm.exe", 3.4, "02:10:05", 22, 210 * MB, "DWM-1") with { Admin = true },
            P(4, "System", 1.1, "03:02:44", 310, 4 * MB, "SYSTEM") with { Admin = true, Path = null },
            P(4296, "svchost.exe", 0.6, "00:22:18", 14, 38 * MB, "SYSTEM") with { Admin = true },
            P(4333, "Notepad.exe", 0.0, "00:00:02", 7, 24 * MB, "travis") with { IsApp = true },
            P(4370, "explorer.exe", 0.7, "00:31:11", 121, 176 * MB, "travis") with { IsApp = true },
            P(4407, "MsMpEng.exe", 0.4, "00:18:40", 64, 0, "SYSTEM") with { Admin = true, Path = null },
            P(4444, "7zFM.exe", 0.0, "00:00:01", 4, 12 * MB, "travis") with { IsApp = true },
            P(4481, "audiodg.exe", 0.3, "00:05:55", 9, 26 * MB, "LOCAL SERVICE") with { Admin = true },
            P(4518, "Photos.exe", 0.0, "00:00:12", 28, 88 * MB, "travis") with { IsApp = true },
            P(4555, "SearchHost.exe", 0.0, "00:02:30", 41, 120 * MB, "travis"),
            P(4592, "RuntimeBroker.exe", 0.0, "00:00:40", 9, 18 * MB, "travis"),
            P(4629, "obs64.exe", 0.0, "00:00:00", 12, 0, "travis") with { Path = null, Admin = true, Mine = true, Protected = false },
            P(4666, "WmiPrvSE.exe", 0.2, "00:01:02", 11, 14 * MB, "NETWORK SERVICE") with { Admin = true },
            P(4703, "sihost.exe", 0.0, "00:00:21", 13, 22 * MB, "travis"),
        };
        // Edge's 14 helpers, each started after it.
        for (int i = 0; i < 14; i++)
            list.Add(P(5000 + i, "msedge.exe", 0.1 * i, "00:00:30", 12 + i, (ulong)(40 + i * 7) * MB, "travis", start: 600 + i, parent: i < 10 ? 4000 : 5000));
        return list;
    }

    private static AmTotals Totals => new()
    {
        CpuUser = 31.4, CpuSystem = 8.2, MemoryUsed = 19_600 * MB, MemoryTotal = 32_000 * MB, MemoryCached = 6_100 * MB,
        DiskRead = 12.4 * MB, DiskWrite = 3.1 * MB, BusiestDisk = "C:", NetReceive = 2.8 * MB, NetSend = 412 * 1024,
        GpuLoad = 14, GpuMemoryUsed = 2_150 * MB, GpuMemoryTotal = 16_384 * MB,
    };

    private sealed class Pc : IActivityPc
    {
        private int _reads;
        public List<AmProcess> Processes { get; } = Mock();
        public List<(int Pid, long Start)> Ended { get; } = [];

        public AmSnapshot Read()
        {
            _reads++;
            // The graph's 60 s: the totals sway from poll to poll.
            double sway = Math.Sin(_reads / 2.3) * 8 + Math.Sin(_reads / 5.0) * 6;
            var t = Totals;
            return new(Processes, t with
            {
                CpuUser = t.CpuUser + sway, CpuSystem = t.CpuSystem + sway / 3, DiskRead = t.DiskRead * (1 + sway / 20), DiskWrite = t.DiskWrite * (1 - sway / 30),
                NetReceive = t.NetReceive * (1 + sway / 15), NetSend = t.NetSend * (1 + sway / 25), GpuLoad = t.GpuLoad + sway / 2,
            }, DateTimeOffset.UnixEpoch.AddSeconds(_reads * 2));
        }

        public AmEndOutcome End(int pid, long startTime)
        {
            Ended.Add((pid, startTime));
            Processes.RemoveAll(p => p.Pid == pid && p.StartTime == startTime);
            return AmEndOutcome.Done;
        }

        public string? CommandLine(int pid, long startTime) => $"\"C:\\Program Files\\{Processes.First(p => p.Pid == pid).Exe}\" --type=renderer";
    }

    private static (AmModel Model, AmView View, Pc Pc) Build(int polls = 30, bool realIcons = false)
    {
        var pc = new Pc();
        var model = new AmModel(pc);
        for (int i = 0; i < polls; i++)
            model.Refresh();
        var view = new AmView(model, AmPalette.For(Light), icon: realIcons ? RealIcon : Icon) { Width = Width, Height = Height, CommandLine = p => pc.CommandLine(p.Pid, p.StartTime) };
        Settle(view);
        return (model, view, pc);
    }

    /// <summary>The tests' icons: none, so the rows lay out without Windows' icon reader.</summary>
    private static Task<ImageSource?> Icon(string path, int pixels) => Task.FromResult<ImageSource?>(null);

    /// <summary>
    /// The shots' icons: this PC's own programs' real icons, read-only, where the fixture's app is installed here (Windows' icon reader,
    /// as the window uses). An app not installed here shows no icon; <c>activity-icons.txt</c> lists which came from where.
    /// </summary>
    private static readonly Dictionary<string, string[]> Real = new(StringComparer.OrdinalIgnoreCase)
    {
        ["msedge.exe"] = [@"C:\Program Files (x86)\Microsoft\Edge\Application\msedge.exe", @"C:\Program Files\Microsoft\Edge\Application\msedge.exe"],
        ["Code.exe"] = [Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\Microsoft VS Code\Code.exe"), @"C:\Program Files\Microsoft VS Code\Code.exe"],
        ["ms-teams.exe"] = [@"shell:AppsFolder\MSTeams_8wekyb3d8bbwe!MSTeams"],
        ["Spotify.exe"] = [Environment.ExpandEnvironmentVariables(@"%APPDATA%\Spotify\Spotify.exe"), @"shell:AppsFolder\SpotifyAB.SpotifyMusic_zpdnekdrzrea0!Spotify"],
        ["Notepad.exe"] = [@"shell:AppsFolder\Microsoft.WindowsNotepad_8wekyb3d8bbwe!App", @"C:\Windows\System32\notepad.exe"],
        ["explorer.exe"] = [@"C:\Windows\explorer.exe"],
        ["7zFM.exe"] = [@"C:\Program Files\7-Zip\7zFM.exe"],
        ["Photos.exe"] = [@"shell:AppsFolder\Microsoft.Windows.Photos_8wekyb3d8bbwe!App"],
    };

    private static readonly Dictionary<string, ImageSource?> RealIcons = new(StringComparer.OrdinalIgnoreCase);

    private static List<string> ReadRealIcons()
    {
        var lines = new List<string>();
        foreach (var (exe, candidates) in Real)
        {
            ImageSource? found = null;
            foreach (var candidate in candidates)
            {
                if (!candidate.StartsWith("shell:", StringComparison.OrdinalIgnoreCase) && !File.Exists(candidate))
                    continue;
                var load = AppIcon.LoadFittedAsync(candidate, 32);
                WpfTestThread.Wait(load);
                found = load.Result;
                if (found is not null)
                {
                    lines.Add($"{exe}: {candidate}");
                    break;
                }
            }
            if (found is null)
                lines.Add($"{exe}: not installed here, no icon");
            RealIcons[exe] = found;
        }
        return lines;
    }

    private static Task<ImageSource?> RealIcon(string path, int pixels) => Task.FromResult(RealIcons.GetValueOrDefault(Path.GetFileName(path)));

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

    private static AmRowView[] Rows(AmView view) => [.. Walk<AmRowView>(view)];

    [Fact]
    public void Each_tab_shows_its_columns_and_the_rows_fill_the_table() => WpfTestThread.Run(() =>
    {
        var (model, view, _) = Build();
        var texts = Texts(view);
        Assert.Contains("% CPU ▾", texts);
        Assert.Contains("CPU time", texts);
        Assert.Contains("Activity Monitor", texts);
        Assert.Single(texts, t => t == "All processes"); // the filter's, and no label under the title
        Assert.Equal("msedge.exe", Texts(Rows(view)[0])[0]); // the busiest first
        Assert.True(Rows(view).Length >= 18, $"{Rows(view).Length} rows in view");
        model.SetTab(AmTab.Memory);
        Settle(view);
        Assert.Contains("Memory ▾", Texts(view));
        Assert.Contains("Cached", Texts(view));
        Assert.Contains("Private", Texts(view));
        Assert.DoesNotContain("Handles", Texts(view).Take(40));
        model.SetTab(AmTab.Network);
        Settle(view);
        Assert.Contains("Connections ▾", Texts(view));
        Assert.Contains("All adapters", Texts(view));
        var first = Texts(Rows(view)[0]);
        Assert.Equal("System", first[0]); // 25 connections, the most
        Assert.Contains(first, t => t is "TCP" or "UDP");
        Assert.Contains(first, t => t is "Established" or "Time wait" or "—");
        model.SetTab(AmTab.Io);
        Settle(view);
        Assert.Contains("Read/s ▾", Texts(view));
        Assert.Contains("Busiest", Texts(view));
        model.SetTab(AmTab.Gpu);
        Settle(view);
        Assert.Contains("% GPU ▾", Texts(view));
        Assert.Contains("Engine", Texts(view));
        Assert.Contains("3D", Texts(Rows(view)[0]));
        Assert.Contains("2,150 MB / 16.0 GB", Texts(view));
        // A sort by name: A to Z, marked.
        model.Sort(AmColumn.Name);
        Settle(view);
        Assert.Contains("Process ▴", Texts(view));
        Assert.Equal("7zFM.exe", Texts(Rows(view)[0])[0]);
    });

    [Fact]
    public void A_selection_turns_on_end_and_info_and_marks_the_row() => WpfTestThread.Run(() =>
    {
        var (model, view, _) = Build();
        var end = Walk<FlatButton>(view).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "End");
        var info = Walk<FlatButton>(view).First(b => System.Windows.Automation.AutomationProperties.GetName(b) == "Info");
        Assert.False(end.IsEnabled);
        Assert.False(info.IsEnabled);
        model.Select(model.Rows.First(r => r.Process.Exe == "ms-teams.exe").Process);
        Settle(view);
        Assert.True(end.IsEnabled);
        Assert.True(info.IsEnabled);
        var teams = Rows(view).First(r => Texts(r)[0] == "ms-teams.exe");
        Assert.Equal(view.Palette.Sel, teams.Background);
        Assert.Contains("Not responding", Texts(teams));
        // Windows' own: End stays off.
        model.Select(model.Rows.First(r => r.Process.Exe == "svchost.exe").Process);
        Settle(view);
        Assert.False(end.IsEnabled);
    });

    [Fact]
    public void Only_a_process_running_as_admin_that_can_end_shows_the_shield() => WpfTestThread.Run(() =>
    {
        var (_, view, _) = Build();
        foreach (var row in Rows(view))
        {
            var shield = Walk<UacShield>(row).Single();
            string name = Texts(row)[0];
            Assert.Equal(name is "pwsh.exe" or "obs64.exe", shield.Visibility == Visibility.Visible);
        }
    });

    [Fact]
    public void End_asks_first_and_ends_exactly_what_it_counted() => WpfTestThread.Run(() =>
    {
        var (model, view, pc) = Build();
        var edge = model.Rows.First(r => r.Process.Pid == 4000).Process;
        model.Select(edge);
        view.AskEnd(tree: true);
        Settle(view);
        Assert.Contains("End msedge.exe and 14 more?", Texts(view));
        Assert.Equal(15, view.Asking!.Order.Count);
        // A child started after the question opened isn't ended.
        pc.Processes.Add(P(6000, "msedge.exe", 0, "00:00:01", 3, MB, "travis", start: 900, parent: 4000));
        model.Refresh();
        view.HideOverlay();
        view.AskEnd(tree: true);
        var asked = view.Asking!;
        pc.Processes.Add(P(6001, "msedge.exe", 0, "00:00:01", 3, MB, "travis", start: 901, parent: 4000));
        model.Refresh();
        WpfTestThread.Wait(model.EndAsync(asked));
        Assert.Equal(16, pc.Ended.Count);
        Assert.DoesNotContain(pc.Ended, e => e.Pid == 6001);
        Assert.Equal((4000, Morning + 500 * TimeSpan.TicksPerSecond), pc.Ended[^1]); // the parent last
        Assert.Contains(pc.Processes, p => p.Pid == 6001);
        // Cancel ends nothing.
        model.Select(model.Rows.First(r => r.Process.Exe == "Code.exe").Process);
        view.AskEnd(tree: false);
        Assert.Contains("End Code.exe?", Texts(view));
        view.HideOverlay();
        Assert.Null(view.Asking);
        Assert.DoesNotContain(pc.Ended, e => e.Pid == 4037);
    });

    /// <summary>A key going down on <paramref name="target"/> as Windows routes it: the tunnel from the view, then, unless handled, the bubble.</summary>
    private static void Press(System.Windows.Interop.HwndSource source, UIElement target, System.Windows.Input.Key key)
    {
        var preview = new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent };
        target.RaiseEvent(preview);
        if (!preview.Handled)
            target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = System.Windows.Input.Keyboard.KeyDownEvent });
    }

    private static void Release(System.Windows.Interop.HwndSource source, UIElement target, System.Windows.Input.Key key) =>
        target.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice, source, 0, key) { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyUpEvent });

    [Fact]
    public void Enter_presses_cancel_first_a_held_enter_presses_nothing_and_end_ends_exactly_one() => WpfTestThread.Run(() =>
    {
        var (model, view, pc) = Build();
        // An invisible source, so keys route as on a window; nothing shows or takes the foreground.
        using var source = new System.Windows.Interop.HwndSource(new System.Windows.Interop.HwndSourceParameters("activity-test") { Width = 1, Height = 1, WindowStyle = 0 }) { RootVisual = view };
        Settle(view);
        model.Select(model.Rows.First(r => r.Process.Exe == "Code.exe").Process);

        // Enter on the question: Cancel has the keyboard, so it cancels.
        view.AskEnd(tree: false);
        Assert.Same(view.CancelButton, System.Windows.Input.FocusManager.GetFocusedElement(view));
        Press(source, view.CancelButton!, System.Windows.Input.Key.Enter);
        Release(source, view, System.Windows.Input.Key.Enter);
        Assert.Null(view.Asking);
        Assert.Empty(pc.Ended);

        // An Enter still down when the question opens: its repeats press neither button.
        Press(source, view, System.Windows.Input.Key.Enter);
        view.AskEnd(tree: false);
        for (int i = 0; i < 20; i++)
        {
            Press(source, view.EndButton!, System.Windows.Input.Key.Enter);
            Press(source, view.CancelButton!, System.Windows.Input.Key.Enter);
        }
        Assert.NotNull(view.Asking);
        Assert.Empty(pc.Ended);

        // Once it's up, End pressed on purpose ends exactly that one process.
        Release(source, view, System.Windows.Input.Key.Enter);
        var end = view.EndButton!;
        end.Focus();
        Press(source, end, System.Windows.Input.Key.Enter); // a fresh press on End
        Release(source, view, System.Windows.Input.Key.Enter);
        for (int i = 0; i < 5; i++)
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        Assert.Equal([4037], pc.Ended.Select(e => e.Pid));
    });

    [Fact]
    public void Info_shows_the_process_and_its_command_line() => WpfTestThread.Run(() =>
    {
        var (model, view, _) = Build();
        model.Select(model.Rows.First(r => r.Process.Pid == 5003).Process);
        view.ShowInfo();
        Settle(view);
        Assert.True(view.InfoShown);
        var boxes = Walk<TextBox>(view).Where(t => t.IsReadOnly).Select(t => t.Text).ToList();
        Assert.Contains(@"C:\Program Files\msedge.exe", boxes);
        Assert.Contains(boxes, b => b.EndsWith("--type=renderer", StringComparison.Ordinal));
        Assert.Contains("msedge.exe (4000)", boxes);
        Assert.Contains("Show in Finder", Texts(view));
    });

    [Fact]
    public void A_column_resizes_within_its_limits() => WpfTestThread.Run(() =>
    {
        var (_, view, _) = Build();
        view.Resize(AmColumn.CpuTime, 20);
        Assert.Equal(ActivityMonitorSettings.MinColumn, view.ColumnWidth(AmColumn.CpuTime));
        view.Resize(AmColumn.CpuTime, 160);
        Settle(view);
        Assert.Equal(160, view.ColumnWidth(AmColumn.CpuTime));
        Assert.Equal(160, Rows(view)[0].ColumnDefinitions[2].ActualWidth, 1);
    });

    [Fact]
    public void The_tree_indents_children_under_their_parent() => WpfTestThread.Run(() =>
    {
        var (model, view, _) = Build();
        model.SetTree(true);
        Settle(view);
        int edge = model.Rows.ToList().FindIndex(r => r.Process.Pid == 4000);
        Assert.Equal(1, model.Rows[edge + 1].Depth);
        Assert.Equal("msedge.exe", Texts(Rows(view)[edge + 1])[0]);
    });

    [Fact]
    public void Settings_keep_their_limits()
    {
        var s = new ActivityMonitorSettings { Width = double.NaN, Tab = (AmTab)42, Widths = new Dictionary<AmColumn, double> { [AmColumn.Cpu] = 9000, [(AmColumn)99] = 10 } }.Validated();
        Assert.Equal(ActivityMonitorSettings.DefaultWidth, s.Width);
        Assert.Equal(AmTab.Cpu, s.Tab);
        Assert.Equal(ActivityMonitorSettings.MaxColumn, s.Widths[AmColumn.Cpu]);
        Assert.Single(s.Widths);
    }

    // ---- the shots ----

    [Fact]
    public void Render_each_tab_and_state()
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        string theme = WpfTestThread.ShotsTheme.ToLowerInvariant();
        WpfTestThread.Run(() =>
        {
            File.WriteAllLines(Path.Combine(output, "activity-icons.txt"), ReadRealIcons());
            foreach (var tab in Enum.GetValues<AmTab>())
            {
                var (model, view, _) = Build(realIcons: true);
                model.SetTab(tab);
                for (int i = 0; i < 30; i++)
                    model.Refresh();
                Save(Desktop(view), Path.Combine(output, $"activity-{tab.ToString().ToLowerInvariant()}-{theme}.png"));
            }
            {
                var (model, view, _) = Build(realIcons: true);
                model.Select(model.Rows.First(r => r.Process.Exe == "ms-teams.exe").Process);
                Save(Desktop(view), Path.Combine(output, $"activity-selected-{theme}.png"));
                model.Select(model.Rows.First(r => r.Process.Pid == 4000).Process);
                view.AskEnd(tree: false);
                Save(Desktop(view), Path.Combine(output, $"activity-end-{theme}.png"));
                view.HideOverlay();
                view.AskEnd(tree: true);
                Save(Desktop(view), Path.Combine(output, $"activity-endall-{theme}.png"));
                view.HideOverlay();
                model.Select(model.Rows.First(r => r.Process.Pid == 5003).Process);
                view.ShowInfo();
                Save(Desktop(view), Path.Combine(output, $"activity-info-{theme}.png"));
                view.HideOverlay();
                view.SearchBox.Text = "te";
                Save(Desktop(view), Path.Combine(output, $"activity-search-{theme}.png"));
                view.SearchBox.Text = "";
                model.SetTree(true);
                model.Select(null);
                Save(Desktop(view), Path.Combine(output, $"activity-tree-{theme}.png"));
            }
        });
    }

    /// <summary>The view as a window on the mock's desktop: round corners and a shadow.</summary>
    private static FrameworkElement Desktop(AmView view)
    {
        var wallpaper = new LinearGradientBrush(
            Light ? Color.FromRgb(0xCB, 0xB8, 0xFF) : Color.FromRgb(0x3A, 0x2A, 0x6E),
            Light ? Color.FromRgb(0xFF, 0xC4, 0xE1) : Color.FromRgb(0x6B, 0x1F, 0x5A), 35);
        const double W = 1340, H = 880;
        var desk = new Canvas { Width = W, Height = H, Background = wallpaper };
        var frame = new Grid { Width = Width, Height = Height, Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), 8, 8) };
        if (view.Parent is Panel old)
            old.Children.Remove(view);
        frame.Children.Add(view);
        var shadow = new Border { Width = Width, Height = Height, CornerRadius = new CornerRadius(8), Background = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 24, Opacity = Light ? 0.2 : 0.45 } };
        Canvas.SetLeft(shadow, 70); Canvas.SetTop(shadow, 50);
        Canvas.SetLeft(frame, 70); Canvas.SetTop(frame, 50);
        desk.Children.Add(shadow);
        desk.Children.Add(frame);
        for (int pass = 0; pass < 3; pass++)
        {
            desk.Measure(new Size(W, H));
            desk.Arrange(new Rect(0, 0, W, H));
            desk.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
        return desk;
    }

    private static void Save(FrameworkElement element, string path)
    {
        var bitmap = new RenderTargetBitmap((int)element.Width * 2, (int)element.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using (var stream = File.Create(path))
            encoder.Save(stream);
        if (element is Canvas desk)
            foreach (var frame in desk.Children.OfType<Grid>())
                frame.Children.Clear();
    }

    // ---- the timings ----

    [Fact]
    public void Time_one_poll_and_the_window_opening()
    {
        string? report = Environment.GetEnvironmentVariable("CHIPPI_ACTIVITY_TIMINGS");
        if (string.IsNullOrWhiteSpace(report)) return;
        var lines = new List<string> { $"Activity Monitor timings, {DateTime.Now:yyyy-MM-dd HH:mm} (real read of this PC, read-only; nothing ended)" };
        WpfTestThread.Run(() =>
        {
            using var pc = new WindowsActivityPc();
            var watch = Stopwatch.StartNew();
            var first = pc.Read();
            lines.Add($"first read: {watch.Elapsed.TotalMilliseconds:F1} ms, {first.Processes.Count} processes");
            var polls = new List<double>();
            for (int i = 0; i < 5; i++)
            {
                Thread.Sleep(AmRules.Poll);
                watch.Restart();
                pc.Read();
                polls.Add(watch.Elapsed.TotalMilliseconds);
            }
            lines.Add($"poll (2 s apart, 5): {string.Join(", ", polls.Select(p => p.ToString("F1", CultureInfo.InvariantCulture)))} ms; median {polls.Order().ElementAt(2):F1} ms");

            var model = new AmModel(pc);
            watch.Restart();
            model.Refresh();
            var view = new AmView(model, AmPalette.For(Light)) { Width = Width, Height = Height };
            Settle(view);
            lines.Add($"open (poll + build + first layout, {model.Rows.Count} rows): {watch.Elapsed.TotalMilliseconds:F1} ms");
            foreach (var tab in new[] { AmTab.Memory, AmTab.Io, AmTab.Network, AmTab.Gpu, AmTab.Cpu })
            {
                watch.Restart();
                model.SetTab(tab);
                Settle(view);
                lines.Add($"tab {AmView.TabName(tab)}: {watch.Elapsed.TotalMilliseconds:F1} ms");
            }
            watch.Restart();
            model.Refresh();
            Settle(view);
            lines.Add($"redraw after a poll: {watch.Elapsed.TotalMilliseconds:F1} ms");
            watch.Restart();
            view.SearchBox.Text = "svc";
            Settle(view);
            lines.Add($"search keystroke: {watch.Elapsed.TotalMilliseconds:F1} ms");
        });
        File.AppendAllLines(report, lines);
    }
}
