// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace Chippi.Features.Finder.Shell;

/// <summary>
/// Compress: the items dropped on the Shell's own "Compressed (zipped) folder" Send To target, as Explorer's Send to does.
/// Windows makes the zip beside them, with its own name, progress and errors. Runs on an STA thread that pumps messages
/// until the new zip has appeared and Windows has let go of it.
/// </summary>
internal static class ZipSendTo
{
    private static readonly Guid SendToTarget = new("888DCA60-FC0A-11CF-8F0F-00C04FD7D062");
    private static readonly Guid DataObjectHandler = new("B8C0BD9F-ED24-455c-83E6-D5390C4FE8C4"); // BHID_DataObject
    private static readonly Guid DataObjectId = new("0000010e-0000-0000-C000-000000000046");
    private static readonly TimeSpan Longest = TimeSpan.FromMinutes(30);

    /// <summary>Returns the new zip's path, or null when Windows made none (cancelled or failed).</summary>
    public static string? Compress(IReadOnlyList<string> items)
    {
        if (items.Count == 0)
            return null;
        string folder = Path.GetDirectoryName(items[0].TrimEnd('\\'))!;
        var before = Zips(folder);
        nint array = 0, data = 0;
        object? target = null;
        try
        {
            array = ItemArray(items);
            if (array == 0)
                return null;
            var shellArray = (IShellItemArray)Marshal.GetObjectForIUnknown(array);
            if (shellArray.BindToHandler(0, DataObjectHandler, DataObjectId, out data) != 0 || data == 0)
                return null;
            target = Activator.CreateInstance(Type.GetTypeFromCLSID(SendToTarget, throwOnError: true)!);
            var drop = (IDropTarget)target!;
            uint effect = 1; // DROPEFFECT_COPY
            if (drop.DragEnter(data, 1 /* MK_LBUTTON */, default, ref effect) != 0 || effect == 0)
                return null;
            effect = 1;
            if (drop.Drop(data, 1, default, ref effect) != 0)
                return null;
            return Wait(folder, before);
        }
        finally
        {
            if (data != 0) Marshal.Release(data);
            if (array != 0) Marshal.Release(array);
            if (target is not null) Marshal.FinalReleaseComObject(target);
        }
    }

    // Windows zips on a thread of its own and calls back to this one: pump until the zip is there and closed.
    private static string? Wait(string folder, HashSet<string> before)
    {
        var started = DateTime.UtcNow;
        string? made = null;
        int quiet = 0;
        while (DateTime.UtcNow - started < Longest)
        {
            Pump(TimeSpan.FromMilliseconds(250));
            made ??= Zips(folder).FirstOrDefault(z => !before.Contains(z));
            if (made is null)
            {
                if (DateTime.UtcNow - started > TimeSpan.FromSeconds(30))
                    return null; // cancelled before Windows made anything
                continue;
            }
            if (Closed(made) && ++quiet >= 2)
                return made;
            if (!Closed(made))
                quiet = 0;
        }
        return made;
    }

    private static void Pump(TimeSpan time)
    {
        var frame = new DispatcherFrame();
        var timer = new DispatcherTimer(time, DispatcherPriority.Background, (_, _) => frame.Continue = false, Dispatcher.CurrentDispatcher);
        timer.Start();
        Dispatcher.PushFrame(frame);
        timer.Stop();
    }

    private static HashSet<string> Zips(string folder)
    {
        try { return new HashSet<string>(Directory.EnumerateFiles(folder, "*.zip"), StringComparer.OrdinalIgnoreCase); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return []; }
    }

    private static bool Closed(string path)
    {
        try
        {
            using var _ = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None);
            return true;
        }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    private static nint ItemArray(IReadOnlyList<string> items)
    {
        var lists = new nint[items.Count];
        try
        {
            for (int i = 0; i < items.Count; i++)
                if (SHParseDisplayName(items[i], 0, out lists[i], 0, out _) != 0)
                    return 0;
            return SHCreateShellItemArrayFromIDLists((uint)lists.Length, lists, out nint array) == 0 ? array : 0;
        }
        finally
        {
            foreach (nint list in lists)
                if (list != 0) Marshal.FreeCoTaskMem(list);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(string name, nint bindContext, out nint list, uint attributesIn, out uint attributes);

    [DllImport("shell32.dll")]
    private static extern int SHCreateShellItemArrayFromIDLists(uint count, nint[] lists, out nint array);

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemArray
    {
        [PreserveSig] int BindToHandler(nint bindContext, in Guid handler, in Guid riid, out nint result);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Point32 { public int X, Y; }

    [ComImport, Guid("00000122-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDropTarget
    {
        [PreserveSig] int DragEnter(nint data, uint keys, Point32 point, ref uint effect);
        [PreserveSig] int DragOver(uint keys, Point32 point, ref uint effect);
        [PreserveSig] int DragLeave();
        [PreserveSig] int Drop(nint data, uint keys, Point32 point, ref uint effect);
    }
}
