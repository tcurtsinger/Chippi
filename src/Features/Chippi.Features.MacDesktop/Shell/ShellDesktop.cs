// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.MacDesktop.Shell;

/// <summary>Windows' own Show desktop (the taskbar's corner, Win+D), for the dock and the hot corners.</summary>
internal static class ShellDesktop
{
    /// <summary>Shows the desktop; a second call brings the windows back. False when Windows refused.</summary>
    public static bool Toggle()
    {
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            object? shell = type is null ? null : Activator.CreateInstance(type);
            if (shell is null)
                throw new InvalidOperationException("No Shell.Application");
            try
            {
                type!.InvokeMember("ToggleDesktop", System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
                Log.Info("macOS shell: show desktop toggled");
                return true;
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or System.Reflection.TargetInvocationException or MissingMethodException)
        {
            Log.Warn("macOS shell: show desktop failed", ex);
            return false;
        }
    }
}
