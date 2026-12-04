// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// A stack being opened: its folder is read off the UI thread, and anything that dismisses it meanwhile (Esc, another
/// app, a press elsewhere, another stack or menu) drops the read, so no card opens after the user has moved on.
/// </summary>
internal sealed class StackRequest
{
    private int _current;

    /// <summary>Whether a read is under way and not dismissed.</summary>
    public bool Pending { get; private set; }

    /// <summary>Drops the read under way, if any.</summary>
    public void Dismiss()
    {
        _current++;
        Pending = false;
    }

    /// <summary>
    /// Reads, then shows what was read unless it was dismissed or another began meanwhile. <paramref name="ended"/> runs
    /// once either way (shown or dropped), on the caller's thread. True when shown.
    /// </summary>
    public async Task<bool> RunAsync<T>(Func<Task<T>> read, Func<T, bool> show, Action? ended = null)
    {
        int mine = ++_current;
        Pending = true;
        try
        {
            T result = await read();
            if (mine != _current)
                return false;
            Pending = false;
            return show(result);
        }
        finally
        {
            if (mine == _current)
                Pending = false;
            ended?.Invoke();
        }
    }
}
