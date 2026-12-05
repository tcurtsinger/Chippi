// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.ActivityMonitor.Views;

/// <summary>A window's own AppUserModelID (Finder's <c>ShellExtras.SetAppId</c>, internal there; copied).</summary>
internal static class WindowAppId
{
    public static void Set(nint window, string id)
    {
        var iid = new Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99");
        if (SHGetPropertyStoreForWindow(window, iid, out var store) != 0 || store is null)
            return;
        nint text = Marshal.StringToCoTaskMemUni(id);
        try
        {
            var key = new PropertyKey { Format = new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), Id = 5 };
            var value = new PropVariant { Type = 31 /* VT_LPWSTR */, Pointer = text };
            store.SetValue(ref key, ref value);
            store.Commit();
        }
        catch (COMException ex)
        {
            Log.Warn("Activity Monitor: setting the window's app ID failed", ex);
        }
        finally
        {
            Marshal.FreeCoTaskMem(text);
            Marshal.FinalReleaseComObject(store);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey { public Guid Format; public uint Id; }

    [StructLayout(LayoutKind.Explicit, Size = 24)]
    private struct PropVariant
    {
        [FieldOffset(0)] public ushort Type;
        [FieldOffset(8)] public nint Pointer;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        void GetValue(ref PropertyKey key, out PropVariant value);
        void SetValue(ref PropertyKey key, ref PropVariant value);
        void Commit();
    }

    [DllImport("shell32.dll")]
    private static extern int SHGetPropertyStoreForWindow(nint window, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out IPropertyStore? store);
}
