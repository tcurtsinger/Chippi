// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;

namespace Chippi.Features.ActivityMonitor.Engine;

/// <summary>One row of the table: a process and, in the tree, how deep it sits; on the Network tab, one of its connections.</summary>
public sealed record AmRow(AmProcess Process, int Depth = 0, AmConnection? Connection = null);

/// <summary>What End or Shift+End will end: exactly these processes, matched by PID and start time, children before their parents.</summary>
public sealed record AmEndPlan(AmProcess Root, IReadOnlyList<AmProcess> Order)
{
    /// <summary>The question: "End msedge.exe?" or "End msedge.exe and 14 more?".</summary>
    public string Question => Order.Count <= 1 ? $"End {Root.Exe}?" : $"End {Root.Exe} and {Order.Count - 1} more?";

    /// <summary>One process running as admin: it ends through the admin helper, one process per request.</summary>
    public bool ThroughHelper => Order.Count == 1 && Root.Admin;
}

/// <summary>Activity Monitor's pure parts: the filter, search, sort, tree, what End may end, and the footer's graph. Tested.</summary>
public static class AmRules
{
    /// <summary>One poll every 2 s while the window shows.</summary>
    public static readonly TimeSpan Poll = TimeSpan.FromSeconds(2);

    /// <summary>The footer's graph: 60 s of polls.</summary>
    public const int GraphPoints = 30;

    /// <summary>The columns each tab shows, after Name; Pid and User close every tab.</summary>
    public static IReadOnlyList<AmColumn> Columns(AmTab tab) => tab switch
    {
        AmTab.Cpu => [AmColumn.Cpu, AmColumn.CpuTime, AmColumn.Threads, AmColumn.Pid, AmColumn.User],
        AmTab.Memory => [AmColumn.Memory, AmColumn.Private, AmColumn.Threads, AmColumn.Pid, AmColumn.User],
        AmTab.Io => [AmColumn.ReadRate, AmColumn.WriteRate, AmColumn.Reads, AmColumn.Writes, AmColumn.Pid, AmColumn.User],
        AmTab.Network => [AmColumn.Protocol, AmColumn.Local, AmColumn.Remote, AmColumn.State, AmColumn.Connections, AmColumn.Pid, AmColumn.User],
        _ => [AmColumn.Gpu, AmColumn.GpuMemory, AmColumn.GpuEngine, AmColumn.Pid, AmColumn.User],
    };

    /// <summary>The tab's own sort when it opens, largest first: its first number (Network: the connection count).</summary>
    public static AmColumn DefaultSort(AmTab tab) => tab == AmTab.Network ? AmColumn.Connections : Columns(tab)[0];

    /// <summary>The columns that hold words, sorted A to Z first.</summary>
    public static bool IsText(AmColumn column) =>
        column is AmColumn.Name or AmColumn.User or AmColumn.GpuEngine or AmColumn.Protocol or AmColumn.Local or AmColumn.Remote or AmColumn.State;

    /// <summary>A word column's text for a row; null when unknown.</summary>
    public static string? Text(AmRow row, AmColumn column) => column switch
    {
        AmColumn.Name => row.Process.Name,
        AmColumn.User => row.Process.User,
        AmColumn.GpuEngine => row.Process.GpuEngine,
        AmColumn.Protocol => row.Connection?.Protocol,
        AmColumn.Local => row.Connection?.Local,
        AmColumn.Remote => row.Connection?.Remote,
        AmColumn.State => row.Connection?.State,
        _ => null,
    };

    /// <summary>
    /// The Network tab's rows: one per connection of each process shown, sorted by <paramref name="column"/> (a process's numbers for its
    /// every row); a process with no connection has no row. Ties keep the process's name, then its local address.
    /// </summary>
    public static List<AmRow> Connections(IEnumerable<AmProcess> processes, AmColumn column, bool ascending)
    {
        var rows = processes.SelectMany(p => p.Endpoints.Select(e => new AmRow(p, 0, e))).ToList();
        rows.Sort((a, b) =>
        {
            int c = CompareRows(a, b, column, ascending);
            return c != 0 ? c : string.Compare(a.Connection!.Local, b.Connection!.Local, StringComparison.Ordinal);
        });
        return rows;
    }

    /// <summary>The filter and the search (name, PID or user, case aside).</summary>
    public static IEnumerable<AmProcess> Filter(IEnumerable<AmProcess> processes, AmFilter filter, string? search)
    {
        string text = (search ?? "").Trim();
        bool byPid = int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int pid);
        foreach (var p in processes)
        {
            bool shown = filter switch
            {
                AmFilter.Mine => p.Mine,
                AmFilter.Apps => p.IsApp,
                AmFilter.NotResponding => p.Hung,
                _ => true,
            };
            if (!shown)
                continue;
            if (text.Length > 0 && !(byPid && p.Pid == pid)
                && !p.Name.Contains(text, StringComparison.CurrentCultureIgnoreCase) && !p.Exe.Contains(text, StringComparison.CurrentCultureIgnoreCase)
                && !(p.User?.Contains(text, StringComparison.CurrentCultureIgnoreCase) ?? false))
                continue;
            yield return p;
        }
    }

    /// <summary>Sorted by <paramref name="column"/>; an unknown value sorts last either way, and ties keep the name's order.</summary>
    public static List<AmProcess> Sort(IEnumerable<AmProcess> processes, AmColumn column, bool ascending)
    {
        var list = processes.ToList();
        list.Sort((a, b) => Compare(a, b, column, ascending));
        return list;
    }

    private static int Compare(AmProcess a, AmProcess b, AmColumn column, bool ascending) => CompareRows(new(a), new(b), column, ascending);

    private static int CompareRows(AmRow ra, AmRow rb, AmColumn column, bool ascending)
    {
        var (a, b) = (ra.Process, rb.Process);
        int byName = string.Compare(a.Name, b.Name, StringComparison.CurrentCultureIgnoreCase) is var n && n != 0 ? n : a.Pid.CompareTo(b.Pid);
        if (column == AmColumn.Name)
            return ascending ? byName : -byName;
        if (IsText(column))
        {
            string? ta = Text(ra, column), tb = Text(rb, column);
            if (ta is null || tb is null)
                return ta is null == tb is null ? byName : ta is null ? 1 : -1;
            int u = string.Compare(ta, tb, StringComparison.CurrentCultureIgnoreCase);
            return u != 0 ? (ascending ? u : -u) : byName;
        }
        double? x = Value(a, column), y = Value(b, column);
        if (x is null || y is null)
            return x is null == y is null ? byName : x is null ? 1 : -1;
        int c = x.Value.CompareTo(y.Value);
        return c != 0 ? (ascending ? c : -c) : byName;
    }

    /// <summary>A column's number for a process, null when unknown.</summary>
    public static double? Value(AmProcess p, AmColumn column) => column switch
    {
        AmColumn.Cpu => p.Cpu,
        AmColumn.CpuTime => p.CpuTime.TotalSeconds,
        AmColumn.Threads => p.Threads,
        AmColumn.Memory => p.Memory,
        AmColumn.Private => p.Private,
        AmColumn.Handles => p.Handles,
        AmColumn.Reads => p.Reads,
        AmColumn.Writes => p.Writes,
        AmColumn.ReadRate => p.ReadRate,
        AmColumn.WriteRate => p.WriteRate,
        AmColumn.Connections => p.Connections,
        AmColumn.Gpu => p.Gpu,
        AmColumn.GpuMemory => p.GpuMemory,
        AmColumn.Pid => p.Pid,
        _ => null,
    };

    /// <summary>A child counts only if it started after its parent: a reused parent PID never adopts an older process.</summary>
    public static bool IsChild(AmProcess child, AmProcess parent) =>
        child.ParentPid == parent.Pid && child.Pid != parent.Pid && child.StartTime > parent.StartTime;

    /// <summary>
    /// The tree: each process under its parent (by <see cref="IsChild"/>), siblings in <paramref name="sorted"/>'s order. A process whose parent
    /// isn't shown is a root. Shown only from the processes in <paramref name="sorted"/>.
    /// </summary>
    public static List<AmRow> Tree(IReadOnlyList<AmProcess> sorted)
    {
        var byPid = new Dictionary<int, AmProcess>();
        foreach (var p in sorted)
            byPid[p.Pid] = p;
        var children = new Dictionary<int, List<AmProcess>>();
        var roots = new List<AmProcess>();
        foreach (var p in sorted)
        {
            if (byPid.TryGetValue(p.ParentPid, out var parent) && IsChild(p, parent))
                (children.TryGetValue(parent.Pid, out var list) ? list : children[parent.Pid] = []).Add(p);
            else
                roots.Add(p);
        }
        var rows = new List<AmRow>(sorted.Count);
        var seen = new HashSet<int>();
        foreach (var root in roots)
            Walk(root, 0);
        return rows;

        void Walk(AmProcess p, int depth)
        {
            if (!seen.Add(p.Pid))
                return;
            rows.Add(new(p, depth));
            if (children.TryGetValue(p.Pid, out var kids))
                foreach (var kid in kids)
                    Walk(kid, depth + 1);
        }
    }

    /// <summary>What End ends: the process alone.</summary>
    public static AmEndPlan EndOne(AmProcess p) => new(p, [p]);

    /// <summary>What Shift+End ends: the process and every descendant counted now, deepest first, the process last.</summary>
    public static AmEndPlan EndTree(AmProcess root, IReadOnlyList<AmProcess> all)
    {
        var order = new List<AmProcess>();
        var seen = new HashSet<int> { root.Pid };
        Add(root);
        return new(root, order);

        void Add(AmProcess parent)
        {
            foreach (var child in all)
                if (IsChild(child, parent) && seen.Add(child.Pid))
                    Add(child);
            order.Add(parent);
        }
    }

    /// <summary>End is off for Windows' protected and system processes.</summary>
    public static bool CanEnd(AmProcess p) => !p.Protected;

    /// <summary>Shift+End is off when any process in the tree runs as admin (the helper ends one process per request) or is protected.</summary>
    public static bool CanEndTree(AmProcess root, IReadOnlyList<AmProcess> all) => EndTree(root, all).Order.All(p => !p.Admin && !p.Protected);

    /// <summary>A size in the table: "1,412 MB", "4.2 GB", "—" when unknown.</summary>
    public static string Bytes(double? bytes)
    {
        if (bytes is not { } b)
            return "—";
        if (b < 1024 * 1024)
            return string.Create(CultureInfo.CurrentCulture, $"{b / 1024:N0} KB");
        if (b < 10.0 * 1024 * 1024 * 1024)
            return string.Create(CultureInfo.CurrentCulture, $"{b / (1024 * 1024):N0} MB");
        return string.Create(CultureInfo.CurrentCulture, $"{b / (1024.0 * 1024 * 1024):N1} GB");
    }

    /// <summary>A rate: "18 MB/s", "—" when unknown.</summary>
    public static string Rate(double? bytesPerSecond) => bytesPerSecond is { } r ? Bytes(r) + "/s" : "—";

    /// <summary>CPU time as h:mm:ss.</summary>
    public static string Time(TimeSpan time) => string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}");

    /// <summary>A share: "18.4", "—" when unknown.</summary>
    public static string Percent(double? percent) => percent is { } p ? p.ToString("0.0", CultureInfo.CurrentCulture) : "—";
}
