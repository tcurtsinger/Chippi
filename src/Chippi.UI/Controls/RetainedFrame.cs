// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;

namespace Chippi.UI.Controls;

/// <summary>
/// A transparent WPF window (a layered window) keeps its last presented pixels while hidden, and Windows shows them again for a frame on the
/// next Show, before WPF presents the new one. Hiding also stops WPF before it presents a closing frame. <see cref="Clear"/>, called right after
/// hiding, sets the hidden window's constant alpha to zero, so nothing old can flash; WPF's next present brings it back. The island's panel
/// does the same (IslandNative.ClearRetainedSurface).
/// </summary>
public static partial class RetainedFrame
{
    private const uint UlwAlpha = 0x2;

    [StructLayout(LayoutKind.Sequential)]
    private struct BlendFunction
    {
        public byte BlendOp, BlendFlags, SourceConstantAlpha, AlphaFormat;
    }

    /// <summary>Suppresses the hidden layered window's cached pixels until WPF presents a new frame. False when Windows refused or there's no window.</summary>
    public static bool Clear(nint window)
    {
        if (window == 0)
            return false;
        var blend = new BlendFunction { SourceConstantAlpha = 0 };
        return UpdateLayeredWindow(window, 0, 0, 0, 0, 0, 0, ref blend, UlwAlpha);
    }

    [LibraryImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool UpdateLayeredWindow(nint window, nint screenDc, nint position, nint size, nint sourceDc, nint sourcePosition,
        int key, ref BlendFunction blend, uint flags);
}
