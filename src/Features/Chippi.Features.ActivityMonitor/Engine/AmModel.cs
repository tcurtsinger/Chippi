// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Admin;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.ActivityMonitor.Engine;

/// <summary>
/// The window's state over one <see cref="IActivityPc"/>: the last poll, the tab, sort, filter, search and tree, the selection (kept by PID
/// and start time across polls), the footer's 60 s graph, and End. Polls only when told (the window polls while it shows). Tested.
/// </summary>
public sealed class AmModel(IActivityPc pc, Func<IAdminHelper?>? admin = null, int? self = null)
{
    // One read at a time on a reader, for its whole life: a window's poll, End's read after it, and the next window's.
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<IActivityPc, SemaphoreSlim> Gates = new();
    private readonly SemaphoreSlim _gate = GateOf(pc);

    /// <summary>The reader's one gate: whoever ends the reader waits on it, so no read is running when it does.</summary>
    internal static SemaphoreSlim GateOf(IActivityPc pc) => Gates.GetValue(pc, _ => new SemaphoreSlim(1, 1));

    /// <summary>The first read, before the window shows: it waits its turn on the reader's gate.</summary>
    public Task LoadAsync() => ReadNowAsync();

    /// <summary>Chippi's own process: never ended from here, alone or in a tree (it would leave the taskbar hidden).</summary>
    private readonly int _self = self ?? Environment.ProcessId;

    private readonly Queue<double?> _graph = new(), _graph2 = new();
    private AmSnapshot _last = new([], new(), DateTimeOffset.MinValue);
    private AmTab _tab = AmTab.Cpu;

    public event Action? Changed;

    public AmSnapshot Last => _last;

    public AmTab Tab => _tab;

    public AmColumn SortBy { get; private set; } = AmColumn.Cpu;

    public bool Ascending { get; private set; }

    public AmFilter Filter { get; private set; } = AmFilter.All;

    public string Search { get; private set; } = "";

    public bool TreeView { get; private set; }

    /// <summary>The selected process, by PID and start time; null when it's gone or nothing is selected.</summary>
    public AmProcess? Selected { get; private set; }

    /// <summary>The rows the table shows now.</summary>
    public IReadOnlyList<AmRow> Rows { get; private set; } = [];

    /// <summary>The footer's graph for the tab: oldest first, up to 30 points (null where a poll had no reading).</summary>
    public IReadOnlyList<double?> Graph => [.. _graph];

    /// <summary>The graph's second line: CPU's system share, I/O's writes, Network's sends; null points elsewhere.</summary>
    public IReadOnlyList<double?> Graph2 => [.. _graph2];

    /// <summary>The last End's outcome, as the window shows it ("Kept", "End failed"); empty for none.</summary>
    public string Status { get; private set; } = "";

    /// <summary>One poll: reads every process, keeps the selection, adds the tab's point to the graph.</summary>
    public void Refresh()
    {
        AmSnapshot snapshot;
        _gate.Wait();
        try { snapshot = pc.Read(); }
        catch (Exception ex)
        {
            Log.Warn("Activity Monitor: reading processes failed", ex);
            return;
        }
        finally { _gate.Release(); }
        Apply(snapshot);
    }

    private bool _reading;

    /// <summary>The window's poll: the read on a worker thread, the result on the caller's; a poll while one reads is skipped.</summary>
    public async Task RefreshAsync()
    {
        if (_reading)
            return;
        _reading = true;
        try { await ReadNowAsync(); }
        finally { _reading = false; }
    }

    /// <summary>A read that waits its turn behind any other on this reader, then applies.</summary>
    private async Task ReadNowAsync()
    {
        AmSnapshot snapshot;
        await _gate.WaitAsync();
        try { snapshot = await Task.Run(pc.Read); }
        catch (ObjectDisposedException) { return; } // the feature stopped: the reader is gone
        catch (Exception ex)
        {
            Log.Warn("Activity Monitor: reading processes failed", ex);
            return;
        }
        finally { _gate.Release(); }
        Apply(snapshot);
    }

    /// <summary>A poll read elsewhere (the module's read before the window opens).</summary>
    public void Apply(AmSnapshot snapshot)
    {
        _last = snapshot;
        _graph.Enqueue(Point(snapshot.Totals, _tab));
        _graph2.Enqueue(Second(snapshot.Totals, _tab));
        while (_graph.Count > AmRules.GraphPoints)
            _graph.Dequeue();
        while (_graph2.Count > AmRules.GraphPoints)
            _graph2.Dequeue();
        Rebuild();
    }

    private static double? Point(AmTotals totals, AmTab tab) => tab switch
    {
        AmTab.Cpu => totals.CpuUser is { } u ? u + (totals.CpuSystem ?? 0) : null,
        AmTab.Memory => totals.MemoryTotal > 0 ? 100.0 * totals.MemoryUsed / totals.MemoryTotal : null,
        AmTab.Io => totals.DiskRead is { } r ? r + (totals.DiskWrite ?? 0) : null,
        AmTab.Network => totals.NetReceive is { } rx ? rx + (totals.NetSend ?? 0) : null,
        _ => totals.GpuLoad,
    };

    private static double? Second(AmTotals totals, AmTab tab) => tab switch
    {
        AmTab.Cpu => totals.CpuSystem,
        AmTab.Io => totals.DiskWrite,
        AmTab.Network => totals.NetSend,
        _ => null,
    };

    /// <summary>A tab (its button, Ctrl+1–5): its own columns and sort, and a new graph.</summary>
    public void SetTab(AmTab tab)
    {
        if (tab == _tab)
            return;
        _tab = tab;
        if (!AmRules.Columns(tab).Contains(SortBy) && SortBy != AmColumn.Name)
        {
            SortBy = AmRules.DefaultSort(tab);
            Ascending = false;
        }
        _graph.Clear();
        _graph2.Clear();
        _graph.Enqueue(Point(_last.Totals, tab));
        _graph2.Enqueue(Second(_last.Totals, tab));
        Rebuild();
    }

    /// <summary>A column's header: sorts by it, largest first (names A to Z); again reverses it.</summary>
    public void Sort(AmColumn column)
    {
        if (SortBy == column)
            Ascending = !Ascending;
        else
        {
            SortBy = column;
            Ascending = AmRules.IsText(column);
        }
        Rebuild();
    }

    /// <summary>Restores a saved sort (the window's settings).</summary>
    public void Restore(AmTab tab, AmColumn sort, bool ascending, bool tree)
    {
        _tab = tab;
        SortBy = sort;
        Ascending = ascending;
        TreeView = tree;
        Rebuild();
    }

    public void SetFilter(AmFilter filter)
    {
        Filter = filter;
        Rebuild();
    }

    public void SetSearch(string text)
    {
        Search = text;
        Rebuild();
    }

    public void SetTree(bool on)
    {
        TreeView = on;
        Rebuild();
    }

    public void Select(AmProcess? process)
    {
        Selected = process;
        Changed?.Invoke();
    }

    private void Rebuild()
    {
        var shown = AmRules.Filter(_last.Processes, Filter, Search);
        if (_tab == AmTab.Network)
            Rows = AmRules.Connections(shown, SortBy, Ascending);
        else
        {
            var sorted = AmRules.Sort(shown, SortBy, Ascending);
            Rows = TreeView ? AmRules.Tree(sorted) : [.. sorted.Select(p => new AmRow(p))];
        }
        // The selection lasts only while a row shows it: a search or filter that hides it leaves nothing for End to aim at.
        if (Selected is { } was)
            Selected = Rows.FirstOrDefault(r => r.Process.Pid == was.Pid && r.Process.StartTime == was.StartTime)?.Process;
        Changed?.Invoke();
    }

    /// <summary>End is on: something selected that Windows lets end.</summary>
    public bool CanEnd => Selected is { } p && AmRules.CanEnd(p) && p.Pid != _self;

    /// <summary>Shift+End is on: the selection's whole tree can end without the helper.</summary>
    public bool CanEndTree => Selected is { } p && AmRules.CanEndTree(p, _last.Processes) && AmRules.EndTree(p, _last.Processes).Order.All(x => x.Pid != _self);

    /// <summary>What End (or Shift+End) would end now, counted as the question opens; null when it's off.</summary>
    public AmEndPlan? PlanEnd(bool tree)
    {
        if (Selected is not { } p)
            return null;
        if (tree)
            return CanEndTree ? AmRules.EndTree(p, _last.Processes) : null;
        return CanEnd ? AmRules.EndOne(p) : null;
    }

    /// <summary>
    /// The question's End: exactly the plan's processes, children first, each only if it still started when counted. The owner's own end
    /// directly; one running as admin through the admin helper's EndApp (after Windows' UAC prompt).
    /// </summary>
    public async Task EndAsync(AmEndPlan plan)
    {
        Status = "";
        bool failed = false;
        if (plan.ThroughHelper)
        {
            if (plan.Root.Pid == _self || admin?.Invoke() is not { } helper || plan.Root.Path is not { } path)
            {
                Status = "Needs admin";
                Changed?.Invoke();
                return;
            }
            try
            {
                var result = await helper.EndAppAsync(new AdminApp(plan.Root.Pid, plan.Root.StartTime, path));
                Status = result.State switch
                {
                    AdminPortState.Freed or AdminPortState.AlreadyClosed or AdminPortState.Changed or AdminPortState.Cancelled => "",
                    AdminPortState.Kept => "Kept",
                    AdminPortState.NeedsAdmin => "Needs admin",
                    _ => "End failed",
                };
            }
            catch (Exception ex)
            {
                Log.Warn("Activity Monitor: ending through the admin helper failed", ex);
                Status = "End failed";
            }
        }
        else
        {
            foreach (var p in plan.Order)
            {
                if (p.Admin || p.Protected || p.Pid == _self)
                {
                    failed = true;
                    continue;
                }
                AmEndOutcome outcome;
                try { outcome = pc.End(p.Pid, p.StartTime); }
                catch (Exception ex)
                {
                    Log.Warn($"Activity Monitor: ending {p.Exe} failed", ex);
                    outcome = AmEndOutcome.Failed;
                }
                failed |= outcome is AmEndOutcome.Failed or AmEndOutcome.Refused;
            }
            Status = failed ? "End failed" : "";
        }
        await ReadNowAsync();
        Changed?.Invoke();
    }
}
