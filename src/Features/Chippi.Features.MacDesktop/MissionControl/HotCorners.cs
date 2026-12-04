// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Input;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>A corner that runs something: its square in physical pixels, its display and what it runs.</summary>
internal readonly record struct CornerSpot(int Left, int Top, int Right, int Bottom, nint Monitor, Corner Corner, CornerAction Action)
{
    public bool Contains(int x, int y) => x >= Left && x < Right && y >= Top && y < Bottom;
}

/// <summary>A display as the corners need it: its rectangle in physical pixels, its scale and its stable id.</summary>
internal readonly record struct CornerDisplay(int Left, int Top, int Right, int Bottom, double Scale, nint Monitor, string Id);

internal static class CornerGeometry
{
    /// <summary>The corner's square, in DIPs: the pointer rests anywhere in it.</summary>
    public const double Size = 6;

    /// <summary>The squares of every corner that runs something, display by display (pure).</summary>
    public static CornerSpot[] Spots(IEnumerable<CornerDisplay> displays, Func<string, CornerSet?> set)
    {
        var spots = new List<CornerSpot>();
        foreach (var d in displays)
        {
            if (set(d.Id) is not { } corners || !corners.Any)
                continue;
            int size = Math.Max(1, (int)Math.Round(Size * d.Scale));
            foreach (var corner in Enum.GetValues<Corner>())
            {
                if (corners[corner] == CornerAction.None)
                    continue;
                int left = corner is Corner.TopLeft or Corner.BottomLeft ? d.Left : d.Right - size;
                int top = corner is Corner.TopLeft or Corner.TopRight ? d.Top : d.Bottom - size;
                spots.Add(new CornerSpot(left, top, left + size, top + size, d.Monitor, corner, corners[corner]));
            }
        }
        return [.. spots];
    }
}

/// <summary>
/// The hot corners' ears on the shell's input hub. It only listens (every event passes on) and answers from memory: the
/// squares are cached per display change. It reports only a change of corner, to the UI thread: entered (with the spot)
/// or left (null). A pressed button marks the corner used until the pointer leaves it, so a drag or a press on the bar or
/// dock there never fires it.
/// </summary>
internal sealed class HotCornerFilter(Action<CornerSpot?> changed) : IInputFilter
{
    private CornerSpot[] _spots = [];
    private CornerSpot? _in;
private int _buttons;
    private bool _used;

    public InputOrder Order => InputOrder.HotCorners;

    public InputDevices Devices => Volatile.Read(ref _spots).Length > 0 ? InputDevices.Mouse : InputDevices.None;

    public bool Pauses => false; // a fullscreen app is checked as the corner fires, per display

    /// <summary>The corners that run something now; replaced whole on a display or settings change.</summary>
    public void SetSpots(CornerSpot[] spots) => Volatile.Write(ref _spots, spots);

    public bool Key(in KeyInput key) => false;

    public bool Mouse(in MouseInput mouse)
    {
        switch (mouse.Kind)
        {
            case MouseKind.Down:
                _buttons++;
                if (_in is not null && !_used)
                {
                    _used = true;
                    changed(null);
                }
                break;
            case MouseKind.Up:
                _buttons = Math.Max(0, _buttons - 1);
                break;
            case MouseKind.Move:
                var spots = Volatile.Read(ref _spots);
                CornerSpot? found = null;
                foreach (var spot in spots)
                    if (spot.Contains(mouse.X, mouse.Y))
                    {
                        found = spot;
                        break;
                    }
                // By value: the squares can be replaced meanwhile, and a changed corner counts as a new one.
                if (Equals(found, _in))
                    break;
                bool was = _in is not null && !_used;
                _in = found;
                // Reaching a corner with a button held is a drag: it stays used until the pointer leaves.
                _used = found is not null && _buttons > 0;
                if (found is { } entered && !_used)
                    changed(entered);
                else if (was)
                    changed(null);
                break;
        }
        return false;
    }

    public void InputReset(InputDevices devices)
    {
        if ((devices & InputDevices.Mouse) != 0)
            _buttons = 0;
    }
}

/// <summary>
/// When a corner fires, on the UI thread, pure: after the pointer has rested <see cref="Delay"/> in it, once per visit,
/// and only while Ctrl is held when the setting asks for it (then as soon as Ctrl goes down while still resting). Never
/// while a fullscreen app holds that display.
/// </summary>
internal sealed class CornerRest
{
    private CornerSpot? _spot;
    private long _since;
    private bool _fired;

    public TimeSpan Delay { get; set; } = TimeSpan.FromMilliseconds(250);

    public bool CtrlOnly { get; set; }

    public CornerSpot? Resting => _fired ? null : _spot;

    /// <summary>How far through the rest, 0 to 1, for the corner's glow; null when none is pending.</summary>
    public double? Progress(long now) => _spot is null || _fired ? null
        : Delay <= TimeSpan.Zero ? 1 : Math.Clamp((now - _since) / (double)Delay.Ticks, 0, 1);

    public void Entered(CornerSpot spot, long now)
    {
        _spot = spot;
        _since = now;
        _fired = false;
    }

    public void Left()
    {
        _spot = null;
        _fired = false;
    }

    /// <summary>The spot to fire now, once; null while the rest is short, Ctrl is missing or a fullscreen app holds its display.</summary>
    /// <param name="now">In <see cref="TimeSpan"/> ticks.</param>
    public CornerSpot? Due(long now, bool ctrl, Func<nint, bool> fullscreenOn)
    {
        if (_spot is not { } spot || _fired || now - _since < Delay.Ticks)
            return null;
        if (CtrlOnly && !ctrl)
            return null;
        _fired = true;
        return fullscreenOn(spot.Monitor) ? null : spot;
    }
}
