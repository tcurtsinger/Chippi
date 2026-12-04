// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Features.Finder.Engine;

namespace Chippi.Features.Finder;

/// <summary>A Finder view.</summary>
public enum ViewMode { Icons, List, Columns, Gallery }

/// <summary>Finder's settings: the window's place and size, the sidebar, each folder's view, the added favorites.</summary>
public sealed record FinderSettings
{
    public const double DefaultWidth = 1060, DefaultHeight = 640, DefaultSidebar = 210, MinSidebar = 150, MaxSidebar = 320;

    /// <summary>Most folders whose view is remembered; the oldest go first.</summary>
    public const int MaxRememberedViews = 500;

    public double Width { get; init; } = DefaultWidth;

    public double Height { get; init; } = DefaultHeight;

    /// <summary>The window's top left in DIPs; null opens it centered.</summary>
    public double? Left { get; init; }

    public double? Top { get; init; }

    public bool Maximized { get; init; }

    public double SidebarWidth { get; init; } = DefaultSidebar;

    public ViewMode DefaultView { get; init; } = ViewMode.Icons;

    /// <summary>Each folder's view, by path; the newest last.</summary>
    public IReadOnlyList<FolderView> Views { get; init; } = [];

    public IReadOnlyList<string> Favorites { get; init; } = [];

    public SortColumn SortBy { get; init; } = SortColumn.Name;

    public bool SortAscending { get; init; } = true;

    public bool ShowHidden { get; init; }

    /// <summary>Open folders in Finder (Settings › macOS shell): folders opened with Windows open here. Off by default.</summary>
    public bool OpensFolders { get; init; }

    /// <summary>The Finder shortcut (Settings › Shortcuts): opens a Finder window. Unset by default.</summary>
    public Chippi.Core.Shortcuts.KeyShortcut? Shortcut { get; init; }

    public ViewMode ViewOf(string folder) =>
        Views.LastOrDefault(v => Sidebar.Same(v.Folder, folder))?.View ?? DefaultView;

    /// <summary>Remembers <paramref name="view"/> for <paramref name="folder"/>, and makes it the one new folders open in.</summary>
    public FinderSettings WithView(string folder, ViewMode view)
    {
        var views = Views.Where(v => !Sidebar.Same(v.Folder, folder)).Append(new FolderView(folder, view)).ToList();
        if (views.Count > MaxRememberedViews)
            views.RemoveRange(0, views.Count - MaxRememberedViews);
        return this with { Views = views, DefaultView = view };
    }

    /// <summary>Fixes values a hand-edited file could break.</summary>
    public FinderSettings Validated() => this with
    {
        Width = Math.Clamp(double.IsFinite(Width) ? Width : DefaultWidth, 480, 10000),
        Height = Math.Clamp(double.IsFinite(Height) ? Height : DefaultHeight, 320, 10000),
        Left = Left is { } left && double.IsFinite(left) ? left : null,
        Top = Top is { } top && double.IsFinite(top) ? top : null,
        SidebarWidth = Math.Clamp(double.IsFinite(SidebarWidth) ? SidebarWidth : DefaultSidebar, MinSidebar, MaxSidebar),
        Views = Views?.Where(v => !string.IsNullOrEmpty(v?.Folder)).ToList() ?? [],
        Favorites = Favorites?.Where(f => !string.IsNullOrEmpty(f)).ToList() ?? [],
        DefaultView = Enum.IsDefined(DefaultView) ? DefaultView : ViewMode.Icons,
        SortBy = Enum.IsDefined(SortBy) ? SortBy : SortColumn.Name,
    };
}

/// <summary>The view a folder was last shown in.</summary>
public sealed record FolderView(string Folder, ViewMode View);
