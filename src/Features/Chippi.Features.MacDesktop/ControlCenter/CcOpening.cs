// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>
/// Whether Control Center is open, and which open is current. It counts as open from the press, before anything is read,
/// so a second press closes it; a dismissal ends the pending open, which then never shows or takes the keyboard. Pure
/// and tested; the window runs its flow.
/// </summary>
internal sealed class CcOpening
{
    private int _generation;

    public bool IsOpen { get; private set; }

    /// <summary>
    /// Opens: with the panel already filled (the idle warm-up) it shows at once and reads Windows again behind it,
    /// laying out again only if that open is still current; otherwise it shows once the first read is in, if it's still
    /// wanted. True when it showed.
    /// </summary>
    public async Task<bool> OpenAsync(bool filled, Func<Task> refresh, Action show, Action refreshed)
    {
        IsOpen = true;
        int open = ++_generation;
        if (filled)
        {
            show();
            _ = Behind(open);
            return true;
        }
        await refresh();
        if (!Current(open))
            return false;
        show();
        return true;

        async Task Behind(int which)
        {
            try { await refresh(); }
            catch (Exception ex)
            {
                Chippi.Core.Diagnostics.Log.Warn("Control Center: reading again failed", ex);
                return;
            }
            if (Current(which))
                refreshed();
        }
    }

    /// <summary>Closes, and ends any pending open. True when it was open.</summary>
    public bool Close()
    {
        _generation++;
        if (!IsOpen)
            return false;
        IsOpen = false;
        return true;
    }

    private bool Current(int open) => IsOpen && open == _generation;
}
