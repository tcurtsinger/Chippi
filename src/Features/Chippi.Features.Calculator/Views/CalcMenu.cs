// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;

namespace Chippi.Features.Calculator.Views;

/// <summary>
/// Calculator's Edit and View menus as a classic Win32 menu: set on the window, where the macOS shell's bar reads it as any app's
/// (AppMenus). Built without a window, so the bar's tests can draw it offscreen.
/// </summary>
public static class CalcMenu
{
    private const uint MF_STRING = 0, MF_POPUP = 0x10, MF_SEPARATOR = 0x800, MF_BYCOMMAND = 0, MF_CHECKED = 0x8, MF_UNCHECKED = 0;

    /// <summary>The menu's command ids, as WM_COMMAND brings them.</summary>
    public const int Basic = 1, Scientific = 2, Convert = 3, History = 4, Copy = 10, Paste = 11;

    /// <summary>The menu bar, ticked for <paramref name="settings"/>. Whoever doesn't hand it to a window destroys it (<see cref="Destroy"/>).</summary>
    public static nint Create(CalculatorSettings settings)
    {
        nint menu = CreateMenu();
        nint edit = CreatePopupMenu();
        AppendMenu(edit, MF_STRING, Copy, "&Copy\tCtrl+C");
        AppendMenu(edit, MF_STRING, Paste, "&Paste\tCtrl+V");
        nint view = CreatePopupMenu();
        AppendMenu(view, MF_STRING, Basic, "&Basic\tCtrl+1");
        AppendMenu(view, MF_STRING, Scientific, "&Scientific\tCtrl+2");
        AppendMenu(view, MF_STRING, Convert, "&Convert\tCtrl+3");
        AppendMenu(view, MF_SEPARATOR, 0, null);
        AppendMenu(view, MF_STRING, History, "Show &history\tCtrl+T");
        AppendMenu(menu, MF_POPUP, (nuint)edit, "&Edit");
        AppendMenu(menu, MF_POPUP, (nuint)view, "&View");
        Check(menu, settings);
        return menu;
    }

    /// <summary>Ticks the view that shows and Show history.</summary>
    public static void Check(nint menu, CalculatorSettings settings)
    {
        nint view = GetSubMenu(menu, 1);
        if (view == 0)
            return;
        CheckMenuItem(view, Basic, MF_BYCOMMAND | (settings.View == CalcMode.Basic ? MF_CHECKED : MF_UNCHECKED));
        CheckMenuItem(view, Scientific, MF_BYCOMMAND | (settings.View == CalcMode.Scientific ? MF_CHECKED : MF_UNCHECKED));
        CheckMenuItem(view, Convert, MF_BYCOMMAND | (settings.View == CalcMode.Convert ? MF_CHECKED : MF_UNCHECKED));
        CheckMenuItem(view, History, MF_BYCOMMAND | (settings.History ? MF_CHECKED : MF_UNCHECKED));
    }

    /// <summary>A menu no window took (a window frees its own).</summary>
    public static void Destroy(nint menu) => DestroyMenu(menu);

    [DllImport("user32.dll")]
    private static extern nint CreateMenu();

    [DllImport("user32.dll")]
    private static extern nint CreatePopupMenu();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AppendMenu(nint menu, uint flags, nuint id, string? text);

    [DllImport("user32.dll")]
    private static extern nint GetSubMenu(nint menu, int position);

    [DllImport("user32.dll")]
    private static extern uint CheckMenuItem(nint menu, uint id, uint check);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(nint menu);
}
