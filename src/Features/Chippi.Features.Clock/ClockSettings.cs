// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Features.Clock.Engine;

namespace Chippi.Features.Clock;

/// <summary>The window's tabs (Ctrl+1–4).</summary>
public enum ClockTab { World, Alarms, Stopwatch, Timers }

/// <summary>Clock's settings: the engine's state, World clock's cities, and the window's place, size and tab.</summary>
public sealed record ClockSettings
{
    public const double DefaultWidth = 1000, DefaultHeight = 680;

    public ClockState State { get; init; } = new();

    /// <summary>World clock's cities after this PC's own, in their order.</summary>
    public IReadOnlyList<City> Cities { get; init; } = [];

    public double Width { get; init; } = DefaultWidth;

    public double Height { get; init; } = DefaultHeight;

    public double? Left { get; init; }

    public double? Top { get; init; }

    public bool Maximized { get; init; }

    public ClockTab Tab { get; init; } = ClockTab.World;

    /// <summary>Fixes values a hand-edited file could break.</summary>
    public ClockSettings Validated() => this with
    {
        State = State ?? new ClockState(),
        Cities = [.. (Cities ?? []).Where(c => c is not null && !string.IsNullOrWhiteSpace(c.Name) && WorldTime.Zone(c.Zone) is not null).Take(48)],
        Width = Math.Clamp(double.IsFinite(Width) ? Width : DefaultWidth, 640, 10000),
        Height = Math.Clamp(double.IsFinite(Height) ? Height : DefaultHeight, 460, 10000),
        Left = Left is { } left && double.IsFinite(left) ? left : null,
        Top = Top is { } top && double.IsFinite(top) ? top : null,
        Tab = Enum.IsDefined(Tab) ? Tab : ClockTab.World,
    };
}
