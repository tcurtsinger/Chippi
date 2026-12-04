// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Microsoft.Win32;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>Windows' virtual desktops by name, in order, and which is current.</summary>
internal sealed record DesktopStrip(IReadOnlyList<string> Names, int Current);

/// <summary>
/// Reads Windows' virtual desktops from Explorer's own keys (HKCU <c>…\Explorer\VirtualDesktops</c>): read only. Windows has
/// no supported way for another app to switch, add or move between them, so Mission Control only names them.
/// </summary>
internal static class VirtualDesktops
{
    private const string Key = @"Software\Microsoft\Windows\CurrentVersion\Explorer\VirtualDesktops";

    /// <summary>
    /// The strip from the keys' values: <paramref name="ids"/> is the desktops' GUIDs back to back, <paramref name="current"/>
    /// one GUID, <paramref name="name"/> a desktop's own name (null for Windows' "Desktop n"). With no list Windows has
    /// only the one desktop.
    /// </summary>
    public static DesktopStrip Parse(byte[]? ids, byte[]? current, Func<Guid, string?> name)
    {
        if (ids is null || ids.Length < 16 || ids.Length % 16 != 0)
            return new DesktopStrip(["Desktop 1"], 0);
        var guids = Enumerable.Range(0, ids.Length / 16).Select(i => new Guid(ids.AsSpan(i * 16, 16))).ToArray();
        var now = current is { Length: 16 } ? new Guid(current) : Guid.Empty;
        var names = guids.Select((g, i) => name(g) is { } own && !string.IsNullOrWhiteSpace(own) ? own.Trim() : $"Desktop {i + 1}").ToArray();
        return new DesktopStrip(names, Math.Max(0, Array.IndexOf(guids, now)));
    }

    /// <summary>The strip as Windows has it now; one "Desktop 1" when the keys can't be read.</summary>
    public static DesktopStrip Read()
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(Key);
            var ids = key?.GetValue("VirtualDesktopIDs") as byte[];
            // Windows 11 keeps the current desktop here; Windows 10 under SessionInfo\<session>.
            var current = key?.GetValue("CurrentVirtualDesktop") as byte[] ?? SessionCurrent();
            return Parse(ids, current, id =>
            {
                using var desktop = Registry.CurrentUser.OpenSubKey($@"{Key}\Desktops\{id:B}");
                return desktop?.GetValue("Name") as string;
            });
        }
        catch (Exception ex) when (ex is System.Security.SecurityException or UnauthorizedAccessException or System.IO.IOException)
        {
            Chippi.Core.Diagnostics.Log.Warn("Mission Control: reading the desktops failed", ex);
            return new DesktopStrip(["Desktop 1"], 0);
        }
    }

    private static byte[]? SessionCurrent()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        int session = self.SessionId;
        using var key = Registry.CurrentUser.OpenSubKey($@"Software\Microsoft\Windows\CurrentVersion\Explorer\SessionInfo\{session}\VirtualDesktops");
        return key?.GetValue("CurrentVirtualDesktop") as byte[];
    }
}
