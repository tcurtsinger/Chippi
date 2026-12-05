// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Features.ActivityMonitor.Engine;

namespace Chippi.Features.ActivityMonitor;

/// <summary>Activity Monitor's settings: the window's place and size, its tab, sort, tree and column widths.</summary>
public sealed record ActivityMonitorSettings
{
    public const double DefaultWidth = 1200, DefaultHeight = 760, MinColumn = 48, MaxColumn = 600;

    public double Width { get; init; } = DefaultWidth;

    public double Height { get; init; } = DefaultHeight;

    /// <summary>The window's top left in DIPs; null opens it centered.</summary>
    public double? Left { get; init; }

    public double? Top { get; init; }

    public bool Maximized { get; init; }

    public AmTab Tab { get; init; } = AmTab.Cpu;

    public AmColumn SortBy { get; init; } = AmColumn.Cpu;

    public bool Ascending { get; init; }

    public bool Tree { get; init; }

    /// <summary>Each number column's width in DIPs, by column; a column not named has its default.</summary>
    public IReadOnlyDictionary<AmColumn, double> Widths { get; init; } = new Dictionary<AmColumn, double>();

    /// <summary>Fixes values a hand-edited file could break.</summary>
    public ActivityMonitorSettings Validated() => this with
    {
        Width = Math.Clamp(double.IsFinite(Width) ? Width : DefaultWidth, 640, 10000),
        Height = Math.Clamp(double.IsFinite(Height) ? Height : DefaultHeight, 400, 10000),
        Left = Left is { } left && double.IsFinite(left) ? left : null,
        Top = Top is { } top && double.IsFinite(top) ? top : null,
        Tab = Enum.IsDefined(Tab) ? Tab : AmTab.Cpu,
        SortBy = Enum.IsDefined(SortBy) ? SortBy : AmColumn.Cpu,
        Widths = (Widths ?? new Dictionary<AmColumn, double>())
            .Where(w => Enum.IsDefined(w.Key) && double.IsFinite(w.Value))
            .ToDictionary(w => w.Key, w => Math.Clamp(w.Value, MinColumn, MaxColumn)),
    };
}
