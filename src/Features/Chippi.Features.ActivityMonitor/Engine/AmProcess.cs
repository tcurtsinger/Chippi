// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.ActivityMonitor.Engine;

public enum AmTab { Cpu, Memory, Io, Network, Gpu }

public enum AmFilter { All, Mine, Apps, NotResponding }

// New columns go at the end: saved settings hold them by number.
public enum AmColumn { Name, Cpu, CpuTime, Threads, Memory, Handles, Reads, Writes, ReadRate, WriteRate, Connections, Gpu, GpuMemory, Pid, User, Private, GpuEngine, Protocol, Local, Remote, State }

/// <summary>One open TCP or UDP connection of a process, as the Network tab shows it.</summary>
public sealed record AmConnection(string Protocol, string Local, string Remote, string State);

/// <summary>
/// One process as one poll read it. A process Windows won't open still has its numbers; only <see cref="Path"/>,
/// <see cref="CommandLine"/> and its icon are unknown (null).
/// </summary>
public sealed record AmProcess(int Pid, long StartTime, int ParentPid, string Exe, string Name)
{
    public string? Path { get; init; }
    public string? CommandLine { get; init; }
    public string? User { get; init; }

    /// <summary>The share of all processors since the last poll; null on a process's first poll.</summary>
    public double? Cpu { get; init; }
    public TimeSpan CpuTime { get; init; }

    /// <summary>The working set, in bytes.</summary>
    public ulong Memory { get; init; }

    /// <summary>The private working set, in bytes: the memory Task Manager shows.</summary>
    public ulong Private { get; init; }
    public int Threads { get; init; }
    public int Handles { get; init; }

    /// <summary>Bytes read and written since it started: files, pipes and devices alike.</summary>
    public ulong Reads { get; init; }
    public ulong Writes { get; init; }

    /// <summary>Bytes a second since the last poll; null on its first poll.</summary>
    public double? ReadRate { get; init; }
    public double? WriteRate { get; init; }

    /// <summary>Its open TCP and UDP connections.</summary>
    public int Connections { get; init; }

    /// <summary>Where it's connected: one entry per connection.</summary>
    public IReadOnlyList<AmConnection> Endpoints { get; init; } = [];

    /// <summary>Its busiest GPU engine's load (percent), or null on a GPU without counters.</summary>
    public double? Gpu { get; init; }
    public ulong? GpuMemory { get; init; }

    /// <summary>The kind of its busiest GPU engine ("3D", "VideoDecode"); null without counters or GPU use.</summary>
    public string? GpuEngine { get; init; }

    /// <summary>Runs as admin, or Windows won't say: it ends only through the admin helper.</summary>
    public bool Admin { get; init; }

    /// <summary>Windows' own, protected or a system process: End is off.</summary>
    public bool Protected { get; init; }

    /// <summary>A window of it isn't responding (<c>IsHungAppWindow</c>).</summary>
    public bool Hung { get; init; }

    /// <summary>It has a window on the taskbar: an app, with its icon.</summary>
    public bool IsApp { get; init; }

    /// <summary>The owner's own process.</summary>
    public bool Mine { get; init; }
}

/// <summary>The footer's totals for one poll.</summary>
public sealed record AmTotals
{
    public double? CpuUser { get; init; }
    public double? CpuSystem { get; init; }
    public ulong MemoryUsed { get; init; }
    public ulong MemoryTotal { get; init; }

    /// <summary>Windows' file cache; null when not read.</summary>
    public ulong? MemoryCached { get; init; }

    /// <summary>The disks' read and write bytes a second (Windows' disk counters); null until a second poll.</summary>
    public double? DiskRead { get; init; }
    public double? DiskWrite { get; init; }

    /// <summary>The busiest disk's volumes ("C:"); null when no disk is busy or Windows has no disk counters.</summary>
    public string? BusiestDisk { get; init; }

    /// <summary>All adapters' receive and send bytes a second; null until a second poll.</summary>
    public double? NetReceive { get; init; }
    public double? NetSend { get; init; }

    /// <summary>The GPUs' busiest load (percent); null on a GPU without counters.</summary>
    public double? GpuLoad { get; init; }
    public ulong? GpuMemoryUsed { get; init; }
    public ulong? GpuMemoryTotal { get; init; }
}

/// <summary>One poll: every process and the totals.</summary>
public sealed record AmSnapshot(IReadOnlyList<AmProcess> Processes, AmTotals Totals, DateTimeOffset At);

public enum AmEndOutcome { Done, Gone, Changed, Refused, Failed }

/// <summary>The PC as Activity Monitor uses it: one read a poll, and ending one process by PID and start time. Tests fake it.</summary>
public interface IActivityPc
{
    AmSnapshot Read();

    /// <summary>Ends the owner's own process <paramref name="pid"/> if it still started at <paramref name="startTime"/>.</summary>
    AmEndOutcome End(int pid, long startTime);

    /// <summary>Its command line, read when Info opens; null when Windows won't say or it's no longer that process.</summary>
    string? CommandLine(int pid, long startTime) => null;
}
