// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>One window as Mission Control shows it. <paramref name="Frame"/> is where it sits, in DIPs from its display's top-left.</summary>
internal sealed record MissionWindow(nint Handle, uint ProcessId, string App, string Title, string Path, bool Minimized, Rect Frame);

/// <summary>What Mission Control reads and does on the PC. The tests pass a fake: nothing is read from or moved on the desktop.</summary>
internal interface IMissionPc
{
    /// <summary>The windows the App switcher lists on <paramref name="monitor"/>'s display and the current desktop, front first.</summary>
    IReadOnlyList<MissionWindow> Windows(nint monitor);

    DesktopStrip Desktops();

    /// <summary>Brings the window to the front (restoring it when it's minimized). Throws when Windows refuses.</summary>
    void Switch(MissionWindow window);
}

/// <summary>
/// Mission Control's state: the windows it shows, what typing keeps, the selection and the desktops. The window draws it;
/// its tests drive it with a fake PC. <see cref="Changed"/> is raised on the caller's thread.
/// </summary>
internal sealed class MissionModel(IMissionPc pc)
{
    public IReadOnlyList<MissionWindow> Windows { get; private set; } = [];

    /// <summary>The windows typing keeps (all of them with nothing typed), in <see cref="Windows"/>' order.</summary>
    public IReadOnlyList<MissionWindow> Shown { get; private set; } = [];

    public DesktopStrip? Desktops { get; private set; }

    public string Query { get; private set; } = "";

    /// <summary>The selection's index in <see cref="Shown"/>: the first while typing, none (-1) until the arrows or the pointer pick one.</summary>
    public int Selected { get; private set; } = -1;

    /// <summary>The last failure ("Switch failed"), until the next change.</summary>
    public string? Status { get; private set; }

    /// <summary>Anything above changed. True when <see cref="Shown"/> did (the pictures are laid out again).</summary>
    public event Action<bool>? Changed;

    /// <summary>A window was brought to the front: Mission Control closes.</summary>
    public event Action? Done;

    /// <summary>Reads the display's windows and the desktops afresh, with nothing typed or selected.</summary>
    public void Open(nint monitor, bool desktops)
    {
        Windows = pc.Windows(monitor);
        Desktops = desktops ? pc.Desktops() : null;
        Query = "";
        Status = null;
        Selected = -1;
        Shown = Windows;
        Changed?.Invoke(true);
    }

    public void Type(string query)
    {
        if (query == Query)
            return;
        Query = query;
        Status = null;
        string text = query.Trim();
        Shown = text.Length == 0 ? Windows
            : Windows.Where(w => w.Title.Contains(text, StringComparison.CurrentCultureIgnoreCase) || w.App.Contains(text, StringComparison.CurrentCultureIgnoreCase)).ToArray();
        Selected = text.Length > 0 && Shown.Count > 0 ? 0 : -1;
        Changed?.Invoke(true);
    }

    /// <summary>The pointer over a picture (or off them all, -1).</summary>
    public void Select(int index)
    {
        index = index >= 0 && index < Shown.Count ? index : -1;
        if (index == Selected)
            return;
        Selected = index;
        Changed?.Invoke(false);
    }

    /// <summary>An arrow key over the pictures as they're laid out (<paramref name="pictures"/>, in <see cref="Shown"/>' order).</summary>
    public void Move(int dx, int dy, IReadOnlyList<Rect> pictures)
    {
        if (Shown.Count == 0 || pictures.Count != Shown.Count)
            return;
        Select(MissionLayout.Next(pictures, Selected, dx, dy));
    }

    /// <summary>Enter: the selection, or the only window typing kept.</summary>
    public void SwitchSelected()
    {
        int index = Selected >= 0 ? Selected : Shown.Count == 1 ? 0 : -1;
        if (index >= 0 && index < Shown.Count)
            Switch(Shown[index]);
    }

    public void Switch(MissionWindow window)
    {
        try
        {
            pc.Switch(window);
            Status = null;
            Done?.Invoke();
        }
        catch (Exception ex)
        {
            Chippi.Core.Diagnostics.Log.Warn("Mission Control: switching failed", ex);
            Status = "Switch failed";
            Changed?.Invoke(false);
        }
    }
}
