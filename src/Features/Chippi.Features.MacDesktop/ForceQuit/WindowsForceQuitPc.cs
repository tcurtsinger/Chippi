// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;
using Chippi.UI.Actions;

namespace Chippi.Features.MacDesktop.ForceQuit;

/// <summary>
/// Force Quit on the real PC: the App switcher's window list on every desktop, one row per process in z-order (the front one first), a process
/// whose window <c>IsHungAppWindow</c> reports marked Not responding, and one Chippi can't open to end marked admin. Ending opens the process
/// for terminate and limited query, reads its start time on that handle and ends it only when it still matches.
/// </summary>
internal sealed partial class WindowsForceQuitPc : IForceQuitPc
{
    private const uint Terminate = 0x0001, QueryLimited = 0x1000;
    private const int AccessDenied = 5, InvalidParameter = 87;
    private readonly WindowsWindowList _list = new();

    public IReadOnlyList<QuitApp> Apps()
    {
        GetWindowThreadProcessId(GetShellWindow(), out uint shell);
        var order = new List<uint>();
        var rows = new Dictionary<uint, (string Name, string Path, bool Hung)>();
        foreach (var w in _list.Read(includeOtherDesktops: true))
        {
            uint pid = w.AppProcessId != 0 ? w.AppProcessId : w.ProcessId;
            // The shell's explorer.exe holds the taskbar; a UWP frame with no app inside (minimized) holds every UWP app.
            if (pid == shell || pid == 0 || string.Equals(Path.GetFileName(w.Executable), "ApplicationFrameHost.exe", StringComparison.OrdinalIgnoreCase))
                continue;
            bool hung = IsHungAppWindow(w.Handle);
            if (rows.TryGetValue(pid, out var seen))
            {
                if (hung && !seen.Hung)
                    rows[pid] = seen with { Hung = true };
                continue;
            }
            order.Add(pid);
            rows[pid] = (w.App, w.Executable, hung);
        }
        var apps = new List<QuitApp>(order.Count);
        foreach (uint pid in order)
        {
            var (name, path, hung) = rows[pid];
            if (Identity(pid) is not { } identity)
                continue; // gone, or not even limited query: a protected process nothing here may end
            apps.Add(new QuitApp((int)pid, name, path, identity.StartTime, hung, identity.Admin));
        }
        return apps;
    }

    public QuitOutcome End(QuitApp app)
    {
        nint process = OpenProcess(Terminate | QueryLimited, false, (uint)app.Pid);
        if (process == 0)
            return Marshal.GetLastPInvokeError() == InvalidParameter ? QuitOutcome.Gone : QuitOutcome.Failed;
        try
        {
            if (StartTime(process) != app.StartTime)
                return QuitOutcome.Changed;
            return TerminateProcess(process, 1) ? QuitOutcome.Done : QuitOutcome.Failed;
        }
        finally { CloseHandle(process); }
    }

    /// <summary>The process's start time, and whether Chippi is refused terminate access (it runs as admin). Null when it can't be queried.</summary>
    private static (long StartTime, bool Admin)? Identity(uint pid)
    {
        nint process = OpenProcess(Terminate | QueryLimited, false, pid);
        bool admin = false;
        if (process == 0)
        {
            if (Marshal.GetLastPInvokeError() != AccessDenied)
                return null;
            admin = true;
            process = OpenProcess(QueryLimited, false, pid);
            if (process == 0)
                return null;
        }
        try
        {
            long start = StartTime(process);
            return start > 0 ? (start, admin) : null;
        }
        finally { CloseHandle(process); }
    }

    private static long StartTime(nint process) => GetProcessTimes(process, out long created, out _, out _, out _) ? created : 0;

    [LibraryImport("user32.dll")]
    private static partial nint GetShellWindow();

    [LibraryImport("user32.dll")]
    private static partial uint GetWindowThreadProcessId(nint window, out uint pid);

    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool IsHungAppWindow(nint window);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    private static partial nint OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, uint pid);

    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool TerminateProcess(nint process, uint exitCode);

    [LibraryImport("kernel32.dll", SetLastError = true)][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetProcessTimes(nint process, out long creation, out long exit, out long kernel, out long user);

    [LibraryImport("kernel32.dll")][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint handle);
}
