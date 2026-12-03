// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.Finder.Shell;

/// <summary>The rest of what Finder asks of the Shell: shortcut targets, Eject, Open with, and its windows' own ID.</summary>
internal static class ShellExtras
{
    /// <summary>A shortcut's target path (a Recents entry), or null.</summary>
    public static string? ShortcutTarget(string path)
    {
        object? link = null;
        try
        {
            link = Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("00021401-0000-0000-C000-000000000046"), throwOnError: true)!);
            ((IPersistFile)link!).Load(path, 0);
            var target = new StringBuilder(1024);
            ((IShellLinkW)link).GetPath(target, target.Capacity, 0, 0x4 /* SLGP_RAWPATH */);
            string resolved = Environment.ExpandEnvironmentVariables(target.ToString());
            return resolved.Length > 0 ? resolved : null;
        }
        catch (Exception ex) when (ex is COMException or InvalidCastException or FileNotFoundException or UnauthorizedAccessException)
        {
            return null;
        }
        finally
        {
            if (link is not null)
                Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>The drive's own Eject verb, as Explorer's; false when Windows had none to run.</summary>
    public static bool Eject(string root)
    {
        object? shell = null;
        try
        {
            shell = Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application", throwOnError: true)!);
            dynamic computer = ((dynamic)shell!).NameSpace(17); // ssfDRIVES
            dynamic? drive = computer?.ParseName(root.TrimEnd('\\'));
            if (drive is null)
                return false;
            drive.InvokeVerb("Eject");
            return true;
        }
        catch (Exception ex) when (ex is COMException or Microsoft.CSharp.RuntimeBinder.RuntimeBinderException or InvalidCastException)
        {
            Log.Warn("Finder: Eject failed", ex);
            return false;
        }
        finally
        {
            if (shell is not null)
                Marshal.FinalReleaseComObject(shell);
        }
    }

    public static void OpenWith(string path, nint owner)
    {
        var info = new ShellNative.OpenAsInfo { File = path, Flags = ShellNative.OAIF_ALLOW_REGISTRATION | ShellNative.OAIF_EXEC };
        int hr = ShellNative.SHOpenWithDialog(owner, ref info);
        if (hr < 0 && hr != unchecked((int)0x800704C7)) // ERROR_CANCELLED
            Log.Warn($"Finder: Open with failed ({hr:X8})");
    }

    /// <summary>
    /// Gives a window Finder's own AppUserModelID, so the taskbar and the dock group Finder's windows apart from Chippi's.
    /// </summary>
    public static void SetAppId(nint window, string id)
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
            Log.Warn("Finder: setting the window's app ID failed", ex);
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

    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int length, nint data, uint flags);
    }

    [ComImport, Guid("0000010b-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPersistFile
    {
        void GetClassID(out Guid id);
        [PreserveSig] int IsDirty();
        void Load([MarshalAs(UnmanagedType.LPWStr)] string file, uint mode);
    }
}
