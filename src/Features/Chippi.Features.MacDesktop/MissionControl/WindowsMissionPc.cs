// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;
using System.Windows;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Actions;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>
/// Mission Control on the real desktop: the App switcher's window list (<see cref="WindowsWindowList"/>, the current desktop
/// only, Chippi's own left out), each window's frame as Windows draws it, and <see cref="ForegroundRight.Show"/> to switch.
/// </summary>
internal sealed partial class WindowsMissionPc : IMissionPc
{
    private readonly WindowsWindowList _list = new();

    public IReadOnlyList<MissionWindow> Windows(nint monitor)
    {
        if (Native.Area(monitor) is not { } area)
            return [];
        var found = new List<MissionWindow>();
        foreach (var w in _list.Read())
        {
            if (w.Monitor != monitor || Frame(w.Handle, w.Minimized) is not { } frame)
                continue;
            var dips = new Rect((frame.Left - area.Monitor.Left) / area.Scale, (frame.Top - area.Monitor.Top) / area.Scale,
                frame.Width / area.Scale, frame.Height / area.Scale);
            found.Add(new MissionWindow(w.Handle, w.ProcessId, w.App, w.Title, w.Executable, w.Minimized, dips));
        }
        return found;
    }

    public DesktopStrip Desktops() => VirtualDesktops.Read();

    public void Switch(MissionWindow window)
    {
        if (!ForegroundRight.Show(window.Handle))
            throw new InvalidOperationException("Windows refused the switch");
    }

    /// <summary>
    /// The window's frame in physical pixels: what DWM draws (no invisible resize borders), or where a minimized window
    /// goes back to (its placement is in workspace coordinates: the main display's work area).
    /// </summary>
    private static Rect? Frame(nint window, bool minimized)
    {
        if (minimized)
        {
            var placement = new WindowPlacement { Length = Marshal.SizeOf<WindowPlacement>() };
            if (!GetWindowPlacement(window, ref placement))
                return null;
            var main = Native.Area(Native.MonitorFromPoint(default, Native.MonitorDefaultToPrimary));
            double dx = main is { } m ? m.Work.Left - m.Monitor.Left : 0, dy = main is { } n ? n.Work.Top - n.Monitor.Top : 0;
            var r = placement.Normal;
            return r.Right > r.Left && r.Bottom > r.Top ? new Rect(r.Left + dx, r.Top + dy, r.Right - r.Left, r.Bottom - r.Top) : null;
        }
        if (DwmGetWindowAttribute(window, 9 /* DWMWA_EXTENDED_FRAME_BOUNDS */, out var bounds, Marshal.SizeOf<NativeRect>()) == 0
            && bounds.Right > bounds.Left && bounds.Bottom > bounds.Top)
            return new Rect(bounds.Left, bounds.Top, bounds.Right - bounds.Left, bounds.Bottom - bounds.Top);
        return Native.GetWindowRect(window, out var rect) && rect.Right > rect.Left
            ? new Rect(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top) : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct WindowPlacement
    {
        public int Length, Flags, ShowCommand;
        public int MinX, MinY, MaxX, MaxY;
        public NativeRect Normal;
    }

    [LibraryImport("user32.dll")][return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetWindowPlacement(nint window, ref WindowPlacement placement);

    [LibraryImport("dwmapi.dll")]
    private static partial int DwmGetWindowAttribute(nint window, int attribute, out NativeRect value, int size);
}
