// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Chippi.Core.Diagnostics;
using Chippi.Features.PortManager;
using Chippi.Core.Actions;
using Chippi.Features.SystemMonitor.Sensors;
using Chippi.Features.SystemMonitor.Sensors.Platform;
using Chippi.UI.Actions;

namespace Chippi.Features.ActivityMonitor.Engine;

/// <summary>
/// The real PC, as a standard user: the System feature's process list (one <c>NtQuerySystemInformation</c> a poll), user names from
/// <c>WTSEnumerateProcessesEx</c>, Port manager's TCP and UDP tables for connections, the GPU engine counters, the taskbar's windows for apps
/// and <c>IsHungAppWindow</c>, and the token's elevation (unknown counts as admin). Ends only the owner's own processes, by PID and start time.
/// Reads the real PC, so only the real window uses it; tests fake <see cref="IActivityPc"/>.
/// </summary>
internal sealed partial class WindowsActivityPc : IActivityPc, IDisposable
{
    private const uint QueryLimited = 0x1000, Terminate = 0x1, TokenQuery = 0x8;
    private const int TokenElevation = 20, InvalidParameter = 87;

    // Windows' own processes that must never end, whoever asks.
    private static readonly HashSet<string> Critical = new(StringComparer.OrdinalIgnoreCase)
        { "csrss.exe", "wininit.exe", "winlogon.exe", "smss.exe", "lsass.exe", "services.exe", "dwm.exe", "fontdrvhost.exe", "lsaiso.exe" };

    private readonly SensorSources _sensors = WindowsSources.Create();
    private readonly WindowsPortSystem _ports = new();
    private readonly WindowsWindowList _windows = new();
    private readonly string? _me = WindowsIdentity.GetCurrent().User?.Value;
    private readonly Dictionary<string, string> _accounts = [];
    private readonly Dictionary<(int Pid, long Start), bool> _elevated = [];
    private readonly Dictionary<(int Pid, long Start), (ulong Reads, ulong Writes)> _io = [];
    private long _lastRead;

    public AmSnapshot Read()
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = _lastRead == 0 ? 0 : Stopwatch.GetElapsedTime(_lastRead, now).TotalSeconds;
        bool rates = elapsed is > 0 and <= 10;
        _lastRead = now;

        var readings = _sensors.Processes.Read();
        var users = Users();
        var connections = Connections();
        var gpu = Gpu(out double? gpuLoad, out ulong? gpuMemory, out var gpuProcessMemory);
        var (apps, hung) = Windows();

        var processes = new List<AmProcess>(readings.Count);
        var io = new Dictionary<(int, long), (ulong, ulong)>(readings.Count);
        var elevated = new Dictionary<(int, long), bool>(readings.Count);
        foreach (var r in readings)
        {
            var key = (r.Id, r.StartTime);
            io[key] = (r.ReadBytes, r.WriteBytes);
            double? readRate = null, writeRate = null;
            if (rates && _io.TryGetValue(key, out var before))
            {
                readRate = r.ReadBytes >= before.Reads ? (r.ReadBytes - before.Reads) / elapsed : null;
                writeRate = r.WriteBytes >= before.Writes ? (r.WriteBytes - before.Writes) / elapsed : null;
            }
            users.TryGetValue(r.Id, out var user);
            bool mine = user.Sid is not null && user.Sid == _me;
            bool service = r.SessionId == 0 || user.Sid is "S-1-5-18" or "S-1-5-19" or "S-1-5-20";
            bool admin = elevated[key] = _elevated.TryGetValue(key, out bool known) ? known : Elevated(r.Id);
            processes.Add(new AmProcess(r.Id, r.StartTime, r.ParentId, r.App, r.Name)
            {
                Path = r.Path,
                User = user.Name,
                Cpu = r.CpuPercent,
                CpuTime = r.CpuTime,
                Memory = r.PrivateBytes,
                Threads = r.Threads,
                Handles = r.Handles,
                Reads = r.ReadBytes,
                Writes = r.WriteBytes,
                ReadRate = readRate,
                WriteRate = writeRate,
                Connections = connections.GetValueOrDefault(r.Id),
                Gpu = gpu is null ? null : gpu.GetValueOrDefault(r.Id),
                GpuMemory = gpuProcessMemory is not null && gpuProcessMemory.TryGetValue(r.Id, out ulong m) ? m : null,
                Admin = admin,
                Protected = service || Critical.Contains(r.App) || (!mine && user.Sid is not null && !admin),
                Hung = hung.Contains(r.Id),
                IsApp = apps.Contains(r.Id),
                Mine = mine,
            });
        }
        _io.Clear();
        foreach (var (key, value) in io)
            _io[key] = value;
        _elevated.Clear();
        foreach (var (key, value) in elevated)
            _elevated[key] = value;
        return new(processes, Totals(gpuLoad, gpuMemory), DateTimeOffset.Now);
    }

    private AmTotals Totals(double? gpuLoad, ulong? gpuMemory)
    {
        var cpu = _sensors.Cpu.Read(perProcessor: false);
        var memory = _sensors.Memory.Read();
        var disks = _sensors.Disks.Read();
        var adapters = _sensors.Network.Read();
        return new AmTotals
        {
            CpuUser = cpu?.Utility, // Windows' processor utility: user and system together
            MemoryUsed = memory.UsedBytes,
            MemoryTotal = memory.TotalBytes,
            DiskRead = disks is null ? null : Sum(disks.Select(d => d.ReadBytesPerSecond)),
            DiskWrite = disks is null ? null : Sum(disks.Select(d => d.WriteBytesPerSecond)),
            NetReceive = Sum(adapters.Select(a => a.ReceiveBytesPerSecond)),
            NetSend = Sum(adapters.Select(a => a.SendBytesPerSecond)),
            GpuLoad = gpuLoad,
            GpuMemoryUsed = gpuMemory,
        };

        static double? Sum(IEnumerable<double?> values)
        {
            double? total = null;
            foreach (var v in values)
                if (v is { } x)
                    total = (total ?? 0) + x;
            return total;
        }
    }

    // Each process's open TCP and UDP connections; none when the tables can't be read.
    private Dictionary<int, int> Connections()
    {
        var counts = new Dictionary<int, int>();
        try
        {
            foreach (var endpoint in _ports.ReadEndpoints())
                counts[endpoint.Pid] = counts.GetValueOrDefault(endpoint.Pid) + 1;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Activity Monitor: reading connections failed", ex);
        }
        return counts;
    }

    // Each process's busiest GPU engine (the largest over the adapters); null without engine counters. Its dedicated GPU memory, over the adapters.
    private Dictionary<int, double>? Gpu(out double? load, out ulong? memory, out Dictionary<int, ulong>? processMemory)
    {
        load = null;
        memory = null;
        processMemory = null;
        IReadOnlyList<GpuReading> gpus;
        try { gpus = _sensors.Gpu.Read(load: true, sensors: false, processes: true, processMemory: true); }
        catch (Exception ex)
        {
            Log.Warn("Activity Monitor: reading the GPU failed", ex);
            return null;
        }
        Dictionary<int, double>? byPid = null;
        foreach (var gpu in gpus)
        {
            if (gpu.Load is { } l)
                load = Math.Max(load ?? 0, l);
            if (gpu.DedicatedUsedBytes is { } d)
                memory = (memory ?? 0) + d;
            if (gpu.ProcessMemory is { } bytes)
            {
                processMemory ??= [];
                foreach (var (pid, value) in bytes)
                    processMemory[pid] = processMemory.GetValueOrDefault(pid) + value;
            }
            if (gpu.ProcessLoads is not { } loads)
                continue;
            byPid ??= [];
            foreach (var (pid, value) in loads)
                byPid[pid] = Math.Max(byPid.GetValueOrDefault(pid), value);
        }
        return byPid;
    }

    // The taskbar's windows: whose they are (an app) and which aren't responding.
    private (HashSet<int> Apps, HashSet<int> Hung) Windows()
    {
        var apps = new HashSet<int>();
        var hung = new HashSet<int>();
        try
        {
            foreach (var window in _windows.Read(includeOtherDesktops: true))
            {
                apps.Add((int)window.ProcessId);
                if (IsHungAppWindow(window.Handle))
                    hung.Add((int)window.ProcessId);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or COMException)
        {
            Log.Warn("Activity Monitor: reading windows failed", ex);
        }
        return (apps, hung);
    }

    // Each process's user, by WTSEnumerateProcessesEx (a standard user sees every process's SID); names looked up once per SID.
    private unsafe Dictionary<int, (string? Sid, string? Name)> Users()
    {
        var users = new Dictionary<int, (string?, string?)>();
        uint level = 1;
        if (!WTSEnumerateProcessesExW(0, ref level, 0xFFFFFFFE, out nint info, out uint count))
            return users;
        try
        {
            for (int i = 0; i < count; i++)
            {
                var p = ((WtsProcessInfoEx*)info)[i];
                if (p.UserSid == 0)
                    continue;
                string sid;
                try { sid = new SecurityIdentifier(p.UserSid).Value; }
                catch (ArgumentException) { continue; }
                if (!_accounts.TryGetValue(sid, out var name))
                {
                    try
                    {
                        var account = new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
                        name = account[(account.IndexOf('\\') + 1)..];
                    }
                    catch (Exception ex) when (ex is IdentityNotMappedException or SystemException)
                    {
                        name = sid;
                    }
                    _accounts[sid] = name;
                }
                users[(int)p.ProcessId] = (sid, name);
            }
        }
        finally { WTSFreeMemoryExW(1, info, count); }
        return users;
    }

    // Runs elevated, or Windows won't say: either way it ends only through the admin helper.
    private static bool Elevated(int pid)
    {
        nint process = OpenProcess(QueryLimited, false, (uint)pid);
        if (process == 0)
            return true;
        try
        {
            if (!OpenProcessToken(process, TokenQuery, out nint token))
                return true;
            try { return !GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _) || elevated != 0; }
            finally { CloseHandle(token); }
        }
        finally { CloseHandle(process); }
    }

    public AmEndOutcome End(int pid, long startTime)
    {
        nint process = OpenProcess(Terminate | QueryLimited, false, (uint)pid);
        if (process == 0)
            return Marshal.GetLastPInvokeError() == InvalidParameter ? AmEndOutcome.Gone : AmEndOutcome.Refused;
        try
        {
            if (!GetProcessTimes(process, out long created, out _, out _, out _) || created != startTime)
                return AmEndOutcome.Changed;
            return TerminateProcess(process, 1) ? AmEndOutcome.Done : AmEndOutcome.Failed;
        }
        finally { CloseHandle(process); }
    }

    public void Dispose() => _sensors.Dispose();

    [StructLayout(LayoutKind.Sequential)]
    private struct WtsProcessInfoEx
    {
        public uint SessionId, ProcessId;
        public nint ProcessName, UserSid;
        public uint NumberOfThreads, HandleCount, PagefileUsage, PeakPagefileUsage, WorkingSetSize, PeakWorkingSetSize;
        public long UserTime, KernelTime;
    }

    [LibraryImport("wtsapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSEnumerateProcessesExW(nint server, ref uint level, uint session, out nint info, out uint count);

    [LibraryImport("wtsapi32.dll")][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool WTSFreeMemoryExW(int type, nint memory, uint count);

    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(nint window);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);

    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(nint process, uint code);

    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

    [LibraryImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool OpenProcessToken(nint process, uint access, out nint token);

    [LibraryImport("advapi32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetTokenInformation(nint token, int cls, out int value, int length, out int returned);
}
