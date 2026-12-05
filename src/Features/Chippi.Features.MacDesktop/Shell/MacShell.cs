// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Actions;
using Chippi.Core.Config;
using Chippi.Core.Island;
using Chippi.Core.Modules;

namespace Chippi.Features.MacDesktop.Shell;

/// <summary>
/// What the menu bar and the dock need from Chippi: the shared action PC (they never send keys, move windows or start
/// programs themselves), Settings, the island's pages and its activities.
/// </summary>
internal sealed class MacShell(ModuleContext context, IslandActivityHub? activities)
{
    public ModuleContext Context { get; } = context;

    public IActionPc? Pc => Context.Actions;

    public ActionRunner? Runner { get; } = context.Actions is { } pc
        ? new ActionRunner(pc, context.Commands, () => null, _ => "")
        : null;

    /// <summary>The island's activities, for the menu bar's badges; null in tests.</summary>
    public IslandActivityHub? Activities { get; } = activities;

    public PetColor PetColor => Context.ChippiColor();

    /// <summary>Opens the home in the spot (the menu bar's Controls). Set by the shell.</summary>
    public Action OpenHome { get; set; } = () => { };

    /// <summary>A press on the island: its activity's page in the spot, or the home; a second press closes it. Set by the shell.</summary>
    public Action IslandPressed { get; set; } = () => { };

    /// <summary>The island's right-click menu (the tray icon's), so Quit stays reachable. Set by the shell.</summary>
    public Func<IReadOnlyList<(string Label, Action Action)?>> IslandMenu { get; set; } = () => [];

    /// <summary>Whether the island shows on the main display's bar.</summary>
    public Func<bool> IslandOn { get; set; } = () => false;

    /// <summary>The display whose bar was just pressed: a page that press opens goes to the spot on that display.</summary>
    public SpotPress Pressed { get; } = new();

    /// <summary>
    /// A press on a menu bar item that opens an island page (null for the home): true when the page was open and the press
    /// closed it, so the item doesn't open it again. Set by the shell.
    /// </summary>
    public Func<string?, bool> ClosePage { get; set; } = _ => false;

    /// <summary>What Chippi.App gives Control Center: its switches, levels, media row and outputs.</summary>
    public global::Chippi.Features.MacDesktop.ControlCenter.CcSources ControlCenter { get; set; } = new();

    /// <summary>Windows' radios, Wi-Fi, Bluetooth and theme for Control Center: fakes in dev profiles and tests.</summary>
    public global::Chippi.Features.MacDesktop.ControlCenter.CcSystem System { get; set; } = global::Chippi.Features.MacDesktop.ControlCenter.CcSystem.For(devProfile: true);

    /// <summary>Control Center's saved tiles; null for the start set.</summary>
    public Func<IReadOnlyList<string>?> ControlTiles { get; set; } = () => null;

    /// <summary>Opens Settings on Control Center's tiles. Set by the module.</summary>
    public Action EditControlCenter { get; set; } = () => { };

    /// <summary>Opens Mission Control on the pointer's display (the Desktop menu); set by the module.</summary>
    public Action MissionControl { get; set; } = () => { };

    /// <summary>Ask Chippi (the Chippi menu): the Assistant's notch for typing; null while it isn't there.</summary>
    public Action? Ask { get; set; }

    /// <summary>The Assistant's shortcut as the menu's hint, or null.</summary>
    public Func<string?> AskKeys { get; set; } = () => null;

    /// <summary>Opens Force Quit (the Chippi menu).</summary>
    public Action ForceQuit { get; set; } = () => { };

    /// <summary>Force Quit's shortcut as the menu's hint ("Ctrl+Alt+Esc"), or null.</summary>
    public Func<string?> ForceQuitKeys { get; set; } = () => null;

    /// <summary>The saved menu bar items; null for the start set.</summary>
    public Func<IReadOnlyList<string>?> BarItems { get; set; } = () => null;

    /// <summary>Windows' notifications for Notification Center: the real ones only in the real profile; a quiet stand-in otherwise.</summary>
    public global::Chippi.Features.MacDesktop.NotificationCenter.INotificationSource Notifications { get; set; } = new global::Chippi.Features.MacDesktop.NotificationCenter.QuietNotifications();

    /// <summary>What Chippi gives Notification Center's widgets.</summary>
    public global::Chippi.Features.MacDesktop.NotificationCenter.NcSources NcSources { get; set; } = new();

    /// <summary>Notification Center's saved widgets.</summary>
    public Func<IReadOnlyList<string>?> NcWidgets { get; set; } = () => null;

    public Action<IReadOnlyList<string>> SaveNcWidgets { get; set; } = _ => { };

    /// <summary>Whether the bar shows the unread count beside the clock.</summary>
    public Func<bool> NcUnreadCount { get; set; } = () => false;

    /// <summary>Whether a menu bar item can show on this PC now. The battery and the input languages are read once per call of this, not per item.</summary>
    public Func<string, bool> Availability()
    {
        bool battery = MenuBar.StatusReadings.HasBattery(), languages = MenuBar.StatusReadings.HasLanguages();
        return id => MenuBar.BarItems.Available(id, Context.IsFeatureRunning, battery, languages);
    }

    /// <summary>Runs keys in the app in front through the shared PC (Win+A, Win+N…), logging a refusal.</summary>
    public async Task PressAsync(string keys)
    {
        if (Pc is not { } pc || KeyCombo.Parse(keys) is not { } combo)
            return;
        try { await pc.PressAsync(combo); }
        catch (ActionFailure ex) { Chippi.Core.Diagnostics.Log.Warn($"macOS shell: {keys} failed", ex); }
    }

    /// <summary>Presses one key alone (the Windows key for Start).</summary>
    public async Task TapAsync(uint vk)
    {
        if (Pc is not { } pc)
            return;
        try { await pc.PressAsync(new KeyCombo(KeyModifiers.None, vk)); }
        catch (ActionFailure ex) { Chippi.Core.Diagnostics.Log.Warn("macOS shell: a key failed", ex); }
    }

    /// <summary>A Window action on <paramref name="window"/>, through the shared PC.</summary>
    public void Window(nint window, WindowAction action)
    {
        if (Pc is not { } pc || window == 0)
            return;
        try
        {
            if (pc.CaptureWindow(window) is { } captured)
                pc.Window(captured, action);
            else
                pc.Window(window, action);
        }
        catch (ActionFailure ex) { Chippi.Core.Diagnostics.Log.Warn($"macOS shell: {action} failed", ex); }
    }
}
