// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows.Media;

namespace Chippi.UI.Controls;

/// <summary>
/// Runs something once a just-shown window's first frame has been drawn: the glass under it shows then, not before. A glass shown with the
/// window sat blank for a frame or more while WPF drew the content (Lux's Sandbox recording, #403: an empty light box before Spotlight's
/// results). The first <see cref="CompositionTarget.Rendering"/> comes before that frame is drawn, the second after it; listening keeps
/// frames coming, so it never waits on a still window.
/// </summary>
public sealed class AfterFirstFrame
{
    private readonly Action<EventHandler> _listen, _stop;
    private EventHandler? _handler;

    /// <summary>On WPF's own frames.</summary>
    public AfterFirstFrame() : this(h => CompositionTarget.Rendering += h, h => CompositionTarget.Rendering -= h) { }

    /// <summary>On frames a test steps by hand.</summary>
    public AfterFirstFrame(Action<EventHandler> listen, Action<EventHandler> stop)
    {
        _listen = listen;
        _stop = stop;
    }

    /// <summary>Waiting for a frame now.</summary>
    public bool Waiting => _handler is not null;

    /// <summary>Runs <paramref name="then"/> after the next frame is drawn; a wait already running is dropped.</summary>
    public void Run(Action then)
    {
        Cancel();
        int frames = 0;
        _handler = (_, _) =>
        {
            if (++frames < 2)
                return;
            Cancel();
            then();
        };
        _listen(_handler);
    }

    /// <summary>Drops the wait (the window hid first).</summary>
    public void Cancel()
    {
        if (_handler is null)
            return;
        _stop(_handler);
        _handler = null;
    }
}
