// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.Notes;

/// <summary>Notes' settings: the window's place and size and its panes' widths. The notes themselves are Scratchpad's sealed store.</summary>
public sealed record NotesSettings
{
    public const double DefaultWidth = 1300, DefaultHeight = 800, DefaultSide = 210, DefaultList = 300;

    public double Width { get; init; } = DefaultWidth;

    public double Height { get; init; } = DefaultHeight;

    /// <summary>The window's top left in DIPs; null opens it centered.</summary>
    public double? Left { get; init; }

    public double? Top { get; init; }

    public bool Maximized { get; init; }

    public double SideWidth { get; init; } = DefaultSide;

    public double ListWidth { get; init; } = DefaultList;

    /// <summary>Fixes values a hand-edited file could break.</summary>
    public NotesSettings Validated() => this with
    {
        Width = Math.Clamp(double.IsFinite(Width) ? Width : DefaultWidth, 760, 10000),
        Height = Math.Clamp(double.IsFinite(Height) ? Height : DefaultHeight, 420, 10000),
        Left = Left is { } left && double.IsFinite(left) ? left : null,
        Top = Top is { } top && double.IsFinite(top) ? top : null,
        SideWidth = Math.Clamp(double.IsFinite(SideWidth) ? SideWidth : DefaultSide, 160, 320),
        ListWidth = Math.Clamp(double.IsFinite(ListWidth) ? ListWidth : DefaultList, 220, 480),
    };
}
