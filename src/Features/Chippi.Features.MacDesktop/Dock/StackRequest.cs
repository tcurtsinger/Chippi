// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// A stack being opened: its folder is read off the UI thread, and anything that dismisses it meanwhile (Esc, another
/// app, a press elsewhere, another stack or menu) drops the read, so no card opens after the user has moved on. Each
/// request has its own cleanup (the keyboard it holds, its press watch), run once: at once when it's dismissed or
/// replaced, else when its read ends.
/// </summary>
internal sealed class StackRequest
{
    private int _current;
    private Action? _cleanup;

    /// <summary>Whether a read is under way and not dismissed.</summary>
    public bool Pending { get; private set; }

    /// <summary>Drops the read under way, if any, and cleans up after it now.</summary>
    public void Dismiss()
    {
        _current++;
        Pending = false;
        End();
    }

    /// <summary>
    /// Reads, then shows what was read unless it was dismissed or another began meanwhile. <paramref name="cleanup"/> runs
    /// once, on the caller's thread: when this is dismissed or replaced, or else right after the show.
    /// True when shown.
    /// </summary>
    public async Task<bool> RunAsync<T>(Func<Task<T>> read, Func<T, bool> show, Action? cleanup = null)
    {
        Dismiss(); // a request still reading is replaced: its cleanup runs now
        int mine = ++_current;
        Pending = true;
        _cleanup = cleanup;
        T result;
        try { result = await read(); }
        catch
        {
            if (mine == _current)
                Dismiss();
            throw;
        }
        if (mine != _current)
            return false; // dismissed or replaced: its cleanup has run
        Pending = false;
        try { return show(result); }
        finally { End(); } // after the card took the keyboard, so it isn't handed back and taken again
    }

    private void End()
    {
        var cleanup = _cleanup;
        _cleanup = null;
        cleanup?.Invoke();
    }
}
