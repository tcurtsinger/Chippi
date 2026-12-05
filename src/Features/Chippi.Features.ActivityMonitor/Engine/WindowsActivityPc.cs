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

    private readonly Lock _reading = new();

    /// <summary>One read at a time: its I/O and elevation caches are rebuilt on each.</summary>
    public AmSnapshot Read()
    {
        lock (_reading)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            return ReadOnce();
        }
    }

    private bool _disposed;

    private AmSnapshot ReadOnce()
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = _lastRead == 0 ? 0 : Stopwatch.GetElapsedTime(_lastRead, now).TotalSeconds;
        bool rates = elapsed is > 0 and <= 10;
        _lastRead = now;

        var readings = _sensors.Processes.Read();
        var users = Users();
        var connections = Connections();
        var gpu = Gpu(out double? gpuLoad, out ulong? gpuMemory, out var gpuProcessMemory, out var gpuEngines);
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
            processes.Add(new AmProcess(r.Id, r.StartTime, r.ParentId, System.IO.Path.GetFileName(r.Path) is { Length: > 0 } file ? file : r.App, r.Name)
            {
                Path = r.Path,
                User = user.Name,
                Cpu = r.CpuPercent,
                CpuTime = r.CpuTime,
                Memory = r.WorkingSetBytes,
                Private = r.PrivateBytes,
                Threads = r.Threads,
                Handles = r.Handles,
                Reads = r.ReadBytes,
                Writes = r.WriteBytes,
                ReadRate = readRate,
                WriteRate = writeRate,
                Connections = connections.TryGetValue(r.Id, out var mine1) ? mine1.Count : 0,
                Endpoints = connections.TryGetValue(r.Id, out var ends) ? ends : [],
                GpuEngine = gpuEngines?.GetValueOrDefault(r.Id),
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
        var (user, system) = Cpu();
        var memory = _sensors.Memory.Read();
        var disks = _sensors.Disks.Read();
        var adapters = _sensors.Network.Read();
        return new AmTotals
        {
            CpuUser = user,
            CpuSystem = system,
            MemoryUsed = memory.UsedBytes,
            MemoryTotal = memory.TotalBytes,
            MemoryCached = Cached(),
            DiskRead = disks is null ? null : Sum(disks.Select(d => d.ReadBytesPerSecond)),
            DiskWrite = disks is null ? null : Sum(disks.Select(d => d.WriteBytesPerSecond)),
            BusiestDisk = disks?.Where(d => d.ActivePercent > 0).MaxBy(d => d.ActivePercent) is { } busiest
                ? string.Join(" ", busiest.Volumes.Select(v => v.Letter).Where(n => !string.IsNullOrEmpty(n))) is { Length: > 0 } names ? names : $"Disk {busiest.Number}"
                : null,
            NetReceive = Sum(adapters.Select(a => a.ReceiveBytesPerSecond)),
            NetSend = Sum(adapters.Select(a => a.SendBytesPerSecond)),
            GpuLoad = gpuLoad,
            GpuMemoryUsed = gpuMemory,
            GpuMemoryTotal = _gpuTotal,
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

    // Each process's open TCP and UDP connections, as the Network tab lists them; none when the tables can't be read.
    private Dictionary<int, List<AmConnection>> Connections()
    {
        var byPid = new Dictionary<int, List<AmConnection>>();
        try
        {
            foreach (var e in _ports.ReadEndpoints())
            {
                if (!byPid.TryGetValue(e.Pid, out var list))
                    byPid[e.Pid] = list = [];
                list.Add(Connection(e));
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            Log.Warn("Activity Monitor: reading connections failed", ex);
        }
        return byPid;
    }

    /// <summary>A table row as the Network tab shows it: "TCP", "127.0.0.1:5000", "20.42.65.9:443", "Established".</summary>
    internal static AmConnection Connection(PortEndpoint e)
    {
        static string At(System.Net.IPAddress address, int port) =>
            address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6 ? $"[{address}]:{port}" : $"{address}:{port}";
        bool remote = e.Protocol == PortProtocol.Tcp && e.RemoteAddress is { } r && !(r.Equals(System.Net.IPAddress.Any) || r.Equals(System.Net.IPAddress.IPv6Any)) && e.RemotePort > 0;
        return new AmConnection(
            e.Protocol == PortProtocol.Tcp ? "TCP" : "UDP",
            At(e.LocalAddress, e.LocalPort),
            remote ? At(e.RemoteAddress!, e.RemotePort) : "—",
            e.Protocol == PortProtocol.Udp ? "—" : State(e.State));
    }

    private static string State(TcpState state) => state switch
    {
        TcpState.Listen => "Listen",
        TcpState.Established => "Established",
        TcpState.SynSent => "Syn sent",
        TcpState.SynReceived => "Syn received",
        TcpState.FinWait1 or TcpState.FinWait2 => "Fin wait",
        TcpState.CloseWait => "Close wait",
        TcpState.Closing => "Closing",
        TcpState.LastAck => "Last ack",
        TcpState.TimeWait => "Time wait",
        TcpState.Closed or TcpState.DeleteTcb => "Closed",
        _ => "—",
    };

    // Each process's busiest GPU engine (the largest over the adapters); null without engine counters. Its dedicated GPU memory, over the adapters.
    private Dictionary<int, double>? Gpu(out double? load, out ulong? memory, out Dictionary<int, ulong>? processMemory, out Dictionary<int, string>? engines)
    {
        load = null;
        memory = null;
        processMemory = null;
        engines = null;
        IReadOnlyList<GpuReading> gpus;
        try { gpus = _sensors.Gpu.Read(load: true, sensors: false, processes: true, processMemory: true); }
        catch (Exception ex)
        {
            Log.Warn("Activity Monitor: reading the GPU failed", ex);
            return null;
        }
        Dictionary<int, double>? byPid = null;
        ulong? total = null;
        foreach (var gpu in gpus)
        {
            if (gpu.Load is { } l)
                load = Math.Max(load ?? 0, l);
            if (gpu.DedicatedUsedBytes is { } d)
                memory = (memory ?? 0) + d;
            if (gpu.DedicatedTotalBytes is { } t)
                total = (total ?? 0) + t;
            if (gpu.ProcessMemory is { } bytes)
            {
                processMemory ??= [];
                foreach (var (pid, value) in bytes)
                    processMemory[pid] = processMemory.GetValueOrDefault(pid) + value;
            }
            if (gpu.ProcessEngines is { } kinds)
            {
                engines ??= [];
                foreach (var (pid, kind) in kinds)
                    if (gpu.ProcessLoads?.GetValueOrDefault(pid) >= (byPid?.GetValueOrDefault(pid) ?? 0))
                        engines[pid] = kind;
            }
            if (gpu.ProcessLoads is not { } loads)
                continue;
            byPid ??= [];
            foreach (var (pid, value) in loads)
                byPid[pid] = Math.Max(byPid.GetValueOrDefault(pid), value);
        }
        _gpuTotal = total;
        return byPid;
    }

    private ulong? _gpuTotal;
    private (long Idle, long Kernel, long User)? _cpu;

    // The processors' user and system shares since the last poll (GetSystemTimes; kernel time includes idle).
    private (double? User, double? System) Cpu()
    {
        if (!GetSystemTimes(out long idle, out long kernel, out long user))
            return (null, null);
        var before = _cpu;
        _cpu = (idle, kernel, user);
        if (before is not { } b)
            return (null, null);
        double total = (kernel - b.Kernel) + (user - b.User);
        if (total <= 0)
            return (null, null);
        double busyKernel = Math.Max(0, (kernel - b.Kernel) - (idle - b.Idle));
        return (100.0 * (user - b.User) / total, 100.0 * busyKernel / total);
    }

    // Windows' file cache (GetPerformanceInfo's SystemCache pages).
    private static ulong? Cached()
    {
        var info = new PerformanceInfo { Size = (uint)Marshal.SizeOf<PerformanceInfo>() };
        return GetPerformanceInfo(ref info, info.Size) ? (ulong)info.SystemCache * (ulong)info.PageSize : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PerformanceInfo
    {
        public uint Size;
        public nuint CommitTotal, CommitLimit, CommitPeak, PhysicalTotal, PhysicalAvailable, SystemCache, KernelTotal, KernelPaged, KernelNonpaged, PageSize;
        public uint HandleCount, ProcessCount, ThreadCount;
    }

    [LibraryImport("psapi.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetPerformanceInfo(ref PerformanceInfo info, uint size);

    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetSystemTimes(out long idle, out long kernel, out long user);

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

    public unsafe string? CommandLine(int pid, long startTime)
    {
        nint process = OpenProcess(QueryLimited, false, (uint)pid);
        if (process == 0)
            return null;
        try
        {
            if (!GetProcessTimes(process, out long created, out _, out _, out _) || created != startTime)
                return null;
            // ProcessCommandLineInformation (60): a UNICODE_STRING and its text, with limited query rights only.
            const int ProcessCommandLineInformation = 60;
            var buffer = new byte[8192];
            for (int attempt = 0; attempt < 3; attempt++)
            {
                fixed (byte* data = buffer)
                {
                    int status = NtQueryInformationProcess(process, ProcessCommandLineInformation, data, buffer.Length, out int needed);
                    if (status == unchecked((int)0xC0000004) && needed > buffer.Length && needed < 1 << 20) // STATUS_INFO_LENGTH_MISMATCH
                    {
                        buffer = new byte[needed];
                        continue;
                    }
                    if (status != 0)
                        return null;
                    ushort length = *(ushort*)data;
                    char* text = *(char**)(data + IntPtr.Size);
                    return length == 0 || text is null ? null : new string(text, 0, length / 2);
                }
            }
            return null;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>Ends the sensors once, after any read that's running.</summary>
    public void Dispose()
    {
        lock (_reading)
        {
            if (_disposed)
                return;
            _disposed = true;
            _sensors.Dispose();
        }
    }

    [LibraryImport("ntdll.dll")]
    private static unsafe partial int NtQueryInformationProcess(nint process, int cls, byte* info, int length, out int returned);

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
