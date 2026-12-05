// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Admin;
using Chippi.Features.ActivityMonitor.Engine;

namespace Chippi.Features.ActivityMonitor.Tests;

/// <summary>The engine over a fake PC and admin helper: nothing reads or ends a real process.</summary>
public sealed class EngineTests
{
    internal sealed class FakePc : IActivityPc
    {
        public List<AmProcess> Processes { get; set; } = [];
        public AmTotals Totals { get; set; } = new() { CpuUser = 10, CpuSystem = 5, MemoryUsed = 8, MemoryTotal = 16 };
        public List<(int Pid, long Start)> Ended { get; } = [];
        public Dictionary<int, AmEndOutcome> Outcomes { get; } = [];
        public int Reads { get; private set; }

        public AmSnapshot Read()
        {
            Reads++;
            return new(Processes, Totals, DateTimeOffset.UnixEpoch.AddSeconds(Reads * 2));
        }

        public AmEndOutcome End(int pid, long startTime)
        {
            Ended.Add((pid, startTime));
            var outcome = Outcomes.GetValueOrDefault(pid, AmEndOutcome.Done);
            if (outcome == AmEndOutcome.Done)
                Processes.RemoveAll(p => p.Pid == pid && p.StartTime == startTime);
            return outcome;
        }
    }

    internal sealed class FakeHelper : IAdminHelper
    {
        public List<AdminApp> Ended { get; } = [];
        public AdminPortState Answer { get; set; } = AdminPortState.Freed;

        public Task<AdminPortResult> EndAppAsync(AdminApp app, CancellationToken ct = default)
        {
            Ended.Add(app);
            return Task.FromResult(new AdminPortResult(AdminPortVerb.End, Answer));
        }

        public Task<IReadOnlyList<AdminUpdateResult>> UpdatePackagesAsync(IReadOnlyList<AdminUpdateItem> items, IProgress<AdminUpdateProgress>? progress = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminPortResult> CloseProcessAsync(AdminEndpoint endpoint, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminPortResult> EndProcessAsync(AdminEndpoint endpoint, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<AdminPortResult> StopServiceAsync(string serviceName, AdminEndpoint endpoint, CancellationToken ct = default) => throw new NotSupportedException();
    }

    internal static AmProcess P(int pid, string exe, long start = 100, int parent = 0, double? cpu = 1, ulong memory = 1_000_000, string? user = "travis", bool mine = true) =>
        new(pid, start, parent, exe, exe.Replace(".exe", "", StringComparison.OrdinalIgnoreCase)) { Cpu = cpu, Memory = memory, User = user, Mine = mine, Path = $@"C:\Apps\{exe}" };

    internal static List<AmProcess> Fixture() =>
    [
        P(10, "msedge.exe", start: 100, cpu: 18.4, memory: 1_412_000_000) with { IsApp = true },
        P(11, "msedge.exe", start: 110, parent: 10, cpu: 2, memory: 200_000_000),
        P(12, "msedge.exe", start: 120, parent: 10, cpu: 1, memory: 150_000_000),
        P(13, "msedge.exe", start: 130, parent: 11, cpu: 0.5, memory: 90_000_000),
        P(20, "Code.exe", start: 50, cpu: 9.1, memory: 980_000_000) with { IsApp = true },
        P(30, "ms-teams.exe", start: 60, cpu: 6.3, memory: 742_000_000) with { IsApp = true, Hung = true },
        P(40, "pwsh.exe", start: 70, cpu: 2.2, memory: 96_000_000) with { Admin = true },
        P(41, "conhost.exe", start: 71, parent: 40, cpu: 0.1, memory: 8_000_000),
        P(50, "svchost.exe", start: 10, cpu: 0.6, memory: 38_000_000, user: "SYSTEM", mine: false) with { Protected = true },
        P(60, "MsMpEng.exe", start: 11, cpu: null, memory: 0, user: null, mine: false) with { Protected = true, Path = null },
        P(70, "orphan.exe", start: 5, parent: 10, cpu: 0, memory: 1_000), // its "parent" PID is newer: not a child
    ];

    [Fact]
    public void The_filter_and_search_find_by_kind_name_pid_or_user()
    {
        var all = Fixture();
        Assert.Equal(3, AmRules.Filter(all, AmFilter.Apps, "").Count());
        Assert.Equal([30], AmRules.Filter(all, AmFilter.NotResponding, "").Select(p => p.Pid));
        Assert.DoesNotContain(AmRules.Filter(all, AmFilter.Mine, ""), p => p.User == "SYSTEM");
        Assert.Equal([20], AmRules.Filter(all, AmFilter.All, "code").Select(p => p.Pid));
        Assert.Equal([40], AmRules.Filter(all, AmFilter.All, "40").Select(p => p.Pid));
        Assert.Equal([50], AmRules.Filter(all, AmFilter.All, "system").Select(p => p.Pid));
    }

    [Fact]
    public void Sorting_puts_unknown_last_and_reverses_on_a_second_press()
    {
        var all = Fixture();
        var byCpu = AmRules.Sort(all, AmColumn.Cpu, ascending: false);
        Assert.Equal(10, byCpu[0].Pid);
        Assert.Equal(60, byCpu[^1].Pid); // unknown CPU last
        var up = AmRules.Sort(all, AmColumn.Cpu, ascending: true);
        Assert.Equal(60, up[^1].Pid); // still last
        Assert.Equal("Code", AmRules.Sort(all, AmColumn.Name, true)[0].Name);
        Assert.Equal(60, AmRules.Sort(all, AmColumn.User, true)[^1].Pid);

        var model = new AmModel(new FakePc { Processes = all });
        model.Refresh();
        Assert.Equal(10, model.Rows[0].Process.Pid);
        model.Sort(AmColumn.Cpu);
        Assert.True(model.Ascending);
        model.Sort(AmColumn.Name);
        Assert.Equal("Code", model.Rows[0].Process.Name);
    }

    [Fact]
    public void The_tree_puts_children_under_parents_that_started_before_them()
    {
        var rows = AmRules.Tree(AmRules.Sort(Fixture(), AmColumn.Cpu, false));
        var edge = rows.FindIndex(r => r.Process.Pid == 10);
        Assert.Equal(0, rows[edge].Depth);
        Assert.Equal((11, 1), (rows[edge + 1].Process.Pid, rows[edge + 1].Depth));
        Assert.Equal((13, 2), (rows[edge + 2].Process.Pid, rows[edge + 2].Depth));
        Assert.Equal((12, 1), (rows[edge + 3].Process.Pid, rows[edge + 3].Depth));
        Assert.Equal(0, rows.Single(r => r.Process.Pid == 70).Depth); // older than PID 10: a root
        Assert.Equal(Fixture().Count, rows.Count);
    }

    [Fact]
    public void End_and_Shift_End_count_exactly_the_tree_children_first()
    {
        var all = Fixture();
        var one = AmRules.EndOne(all[0]);
        Assert.Equal("End msedge.exe?", one.Question);
        var tree = AmRules.EndTree(all[0], all);
        Assert.Equal("End msedge.exe and 3 more?", tree.Question);
        Assert.Equal([13, 11, 12, 10], tree.Order.Select(p => p.Pid));
        Assert.DoesNotContain(tree.Order, p => p.Pid == 70);

        Assert.False(AmRules.CanEnd(all.Single(p => p.Pid == 50))); // protected
        Assert.True(AmRules.CanEnd(all.Single(p => p.Pid == 40))); // admin: through the helper
        Assert.False(AmRules.CanEndTree(all.Single(p => p.Pid == 40), all)); // admin in the tree
        Assert.True(AmRules.CanEndTree(all[0], all));
    }

    [Fact]
    public async Task Shift_End_ends_only_what_was_counted_and_skips_a_newer_child()
    {
        var pc = new FakePc { Processes = Fixture() };
        var model = new AmModel(pc);
        model.Refresh();
        model.Select(pc.Processes[0]);
        var plan = model.PlanEnd(tree: true)!;
        pc.Processes.Add(P(14, "msedge.exe", start: 140, parent: 10)); // started after the question opened
        await model.EndAsync(plan);
        Assert.Equal([(13, 130L), (11, 110L), (12, 120L), (10, 100L)], pc.Ended);
        Assert.Contains(pc.Processes, p => p.Pid == 14);
        Assert.Equal("", model.Status);
        Assert.Null(model.Selected); // gone
    }

    [Fact]
    public async Task An_admin_process_ends_through_the_helper_and_protected_ones_not_at_all()
    {
        var pc = new FakePc { Processes = Fixture() };
        var helper = new FakeHelper();
        var model = new AmModel(pc, () => helper);
        model.Refresh();
        model.Select(pc.Processes.Single(p => p.Pid == 40));
        Assert.Null(model.PlanEnd(tree: true));
        var plan = model.PlanEnd(tree: false)!;
        Assert.True(plan.ThroughHelper);
        await model.EndAsync(plan);
        Assert.Equal([new AdminApp(40, 70, @"C:\Apps\pwsh.exe")], helper.Ended);
        Assert.Empty(pc.Ended);

        helper.Answer = AdminPortState.Kept;
        await model.EndAsync(plan);
        Assert.Equal("Kept", model.Status);

        model.Select(pc.Processes.Single(p => p.Pid == 50));
        Assert.False(model.CanEnd);
        Assert.Null(model.PlanEnd(tree: false));

        var none = new AmModel(pc);
        none.Refresh();
        none.Select(pc.Processes.Single(p => p.Pid == 40));
        await none.EndAsync(none.PlanEnd(false)!);
        Assert.Equal("Needs admin", none.Status);
    }

    [Fact]
    public async Task A_failed_end_says_so_and_the_selection_survives_polls()
    {
        var pc = new FakePc { Processes = Fixture() };
        pc.Outcomes[20] = AmEndOutcome.Failed;
        var model = new AmModel(pc);
        model.Refresh();
        model.Select(pc.Processes.Single(p => p.Pid == 20));
        await model.EndAsync(model.PlanEnd(false)!);
        Assert.Equal("End failed", model.Status);
        model.Refresh();
        Assert.Equal(20, model.Selected!.Pid);

        // A reused PID is another process: the selection goes.
        pc.Processes[pc.Processes.FindIndex(p => p.Pid == 20)] = P(20, "other.exe", start: 999);
        model.Refresh();
        Assert.Null(model.Selected);
    }

    [Fact]
    public void Tabs_switch_columns_sort_and_graph_and_the_graph_keeps_60_seconds()
    {
        var pc = new FakePc { Processes = Fixture() };
        var model = new AmModel(pc);
        for (int i = 0; i < 40; i++)
            model.Refresh();
        Assert.Equal(AmRules.GraphPoints, model.Graph.Count);
        Assert.Equal(15, model.Graph[^1]);
        model.SetTab(AmTab.Memory);
        Assert.Equal(AmColumn.Memory, model.SortBy);
        Assert.Equal([50.0], model.Graph);
        Assert.Equal(10, model.Rows[0].Process.Pid);
        model.SetTab(AmTab.Gpu);
        Assert.Equal([null], model.Graph); // a GPU without counters
        Assert.Equal(AmColumn.Gpu, model.SortBy);
    }

    [Fact]
    public async Task The_windows_poll_reads_on_a_worker_and_skips_a_poll_while_one_reads()
    {
        var pc = new FakePc { Processes = Fixture() };
        var model = new AmModel(pc);
        await Task.WhenAll(model.RefreshAsync(), model.RefreshAsync());
        Assert.Equal(1, pc.Reads);
        Assert.Equal(Fixture().Count, model.Last.Processes.Count);
        Assert.Equal([15.0], model.Graph);
        Assert.Equal([5.0], model.Graph2); // CPU's system share
    }

    [Fact]
    public void A_selection_that_search_or_the_filter_hides_is_dropped()
    {
        var pc = new FakePc { Processes = Fixture() };
        var model = new AmModel(pc);
        model.Refresh();
        model.Select(pc.Processes.Single(p => p.Pid == 20)); // Code.exe
        Assert.True(model.CanEnd);
        model.SetSearch("edge");
        Assert.Null(model.Selected);
        Assert.False(model.CanEnd);
        Assert.Null(model.PlanEnd(tree: false));
        model.SetSearch("");
        model.Select(pc.Processes.Single(p => p.Pid == 20));
        model.SetFilter(AmFilter.NotResponding);
        Assert.Null(model.Selected);
        Assert.False(model.CanEnd);
        model.SetFilter(AmFilter.All);
        Assert.Null(model.Selected); // it doesn't come back by itself
    }

    [Fact]
    public async Task Chippi_itself_never_ends_alone_or_in_a_tree()
    {
        var pc = new FakePc { Processes = Fixture() };
        var helper = new FakeHelper();
        var model = new AmModel(pc, () => helper, self: 11); // stands in for Chippi: a child of Edge (10)
        model.Refresh();
        model.Select(pc.Processes.Single(p => p.Pid == 11));
        Assert.False(model.CanEnd);
        Assert.Null(model.PlanEnd(tree: false));
        model.Select(pc.Processes.Single(p => p.Pid == 10));
        Assert.True(model.CanEnd);
        Assert.False(model.CanEndTree); // Chippi is in its tree
        Assert.Null(model.PlanEnd(tree: true));
        // A plan made elsewhere still skips it.
        await model.EndAsync(AmRules.EndTree(pc.Processes.Single(p => p.Pid == 10), pc.Processes));
        Assert.DoesNotContain(pc.Ended, e => e.Pid == 11);
        await model.EndAsync(new AmEndPlan(P(11, "Chippi.exe", start: 110, parent: 10) with { Admin = true }, [P(11, "Chippi.exe", start: 110, parent: 10) with { Admin = true }]));
        Assert.Empty(helper.Ended);
    }

    private sealed class SlowPc : IActivityPc
    {
        private int _inside;
        public List<AmProcess> Processes { get; } = Fixture();
        public ManualResetEventSlim Hold { get; } = new(true);
        public ManualResetEventSlim Entered { get; } = new(false);
        public int Reads, MostAtOnce;

        public AmSnapshot Read()
        {
            int now = Interlocked.Increment(ref _inside);
            MostAtOnce = Math.Max(MostAtOnce, now);
            Interlocked.Increment(ref Reads);
            Entered.Set();
            Hold.Wait(TimeSpan.FromSeconds(10));
            List<AmProcess> copy;
            lock (Processes)
                copy = [.. Processes];
            Interlocked.Decrement(ref _inside);
            return new(copy, new(), DateTimeOffset.Now);
        }

        public AmEndOutcome End(int pid, long startTime)
        {
            lock (Processes)
                Processes.RemoveAll(p => p.Pid == pid && p.StartTime == startTime);
            return AmEndOutcome.Done;
        }
    }

    [Fact]
    public async Task End_during_a_slow_poll_reads_after_it_and_never_alongside_even_from_a_second_window()
    {
        var pc = new SlowPc();
        var model = new AmModel(pc);
        model.Refresh();
        model.Select(model.Last.Processes.Single(p => p.Pid == 20));
        var plan = model.PlanEnd(tree: false)!;
        pc.Hold.Reset();
        pc.Entered.Reset();
        var poll = model.RefreshAsync();
        Assert.True(pc.Entered.Wait(TimeSpan.FromSeconds(10)));
        var reopened = new AmModel(pc); // a closed and reopened window on the same reader
        var end = model.EndAsync(plan);
        var other = reopened.RefreshAsync();
        await Task.Delay(50);
        pc.Hold.Set();
        await Task.WhenAll(poll, end, other);
        Assert.Equal(1, pc.MostAtOnce);
        Assert.Equal(4, pc.Reads);
        Assert.DoesNotContain(model.Last.Processes, p => p.Pid == 20); // the list after End is read after it
    }

    [Fact]
    public void Network_lists_each_connection_and_io_starts_by_read_rate()
    {
        var pc = new FakePc { Processes = Fixture() };
        var conn = new AmConnection("TCP", "127.0.0.1:5000", "20.42.65.9:443", "Established");
        pc.Processes[0] = pc.Processes[0] with { Connections = 2, Endpoints = [conn, conn with { Remote = "20.42.65.10:443" }] };
        pc.Processes[4] = pc.Processes[4] with { Connections = 1, Endpoints = [new("UDP", "0.0.0.0:5353", "—", "—")] };
        var model = new AmModel(pc);
        model.Refresh();
        model.SetTab(AmTab.Network);
        Assert.Equal(AmColumn.Connections, model.SortBy);
        Assert.Equal(3, model.Rows.Count); // processes without connections have no row
        Assert.Equal([10, 10, 20], model.Rows.Select(r => r.Process.Pid));
        model.Sort(AmColumn.Protocol);
        Assert.True(model.Ascending);
        Assert.Equal("TCP", model.Rows[0].Connection!.Protocol);
        model.SetTab(AmTab.Io);
        Assert.Equal(AmColumn.ReadRate, model.SortBy);
        model.SetTab(AmTab.Memory);
        Assert.Equal([AmColumn.Memory, AmColumn.Private, AmColumn.Threads, AmColumn.Pid, AmColumn.User], AmRules.Columns(AmTab.Memory));
        Assert.Contains(AmColumn.GpuEngine, AmRules.Columns(AmTab.Gpu));
    }

    [Fact]
    public void Numbers_read_as_the_table_shows_them()
    {
        Assert.Equal("—", AmRules.Bytes(null));
        Assert.Equal("1,347 MB", AmRules.Bytes(1_412_000_000));
        Assert.Equal("12.0 GB", AmRules.Bytes(12.0 * 1024 * 1024 * 1024));
        Assert.Equal("1:42:10", AmRules.Time(new TimeSpan(1, 42, 10)));
        Assert.Equal("18.4", AmRules.Percent(18.4));
        Assert.Equal("—", AmRules.Rate(null));
    }
}
