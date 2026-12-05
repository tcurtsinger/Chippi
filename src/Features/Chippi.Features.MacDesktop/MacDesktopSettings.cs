// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop;

/// <summary>Settings › Mac-style desktop › Desktop style.</summary>
public enum DesktopStyle { Windows, MacStyle }

/// <summary>When the dock hides: never (it keeps its space), when the pointer leaves the bottom, or when a window touches it.</summary>
public enum DockHiding { AlwaysShown, AutoHide, HideWhenTouched }

/// <summary>The edge of the main display the dock sits on.</summary>
public enum DockEdge { Bottom, Left, Right }

/// <summary>How the dock draws app icons: as they are, on a dark plate, mostly desaturated on glass, or in one tint on glass.</summary>
public enum DockIconStyle { Default, Dark, Clear, Tinted }

/// <summary>Where a minimized window goes: back into its app's icon (as the taskbar), or into a slot of its own on the dock.</summary>
public enum DockMinimize { AppIcon, Dock }

/// <summary>A stack's order: newest first, by name, or by kind (extension, then name).</summary>
public enum StackSort { DateAdded, Name, Kind }

/// <summary>How a stack opens: a grid, a fan up from the tile, or a list.</summary>
public enum StackView { Grid, Fan, List }

/// <summary>A folder on the dock, right of the divider.</summary>
public sealed record DockStack(string Folder, StackSort Sort = StackSort.DateAdded, StackView View = StackView.Grid);

/// <summary>What a hot corner runs.</summary>
public enum CornerAction { None, MissionControl, ShowDesktop, Launchpad, Spotlight, ControlCenter, LockScreen, SleepDisplay, NotificationCenter }

public enum Corner { TopLeft, TopRight, BottomLeft, BottomRight }

/// <summary>One display's four corners.</summary>
public sealed record CornerSet(
    CornerAction TopLeft = CornerAction.None, CornerAction TopRight = CornerAction.None,
    CornerAction BottomLeft = CornerAction.None, CornerAction BottomRight = CornerAction.None)
{
    public CornerAction this[Corner corner] => corner switch
    {
        Corner.TopLeft => TopLeft,
        Corner.TopRight => TopRight,
        Corner.BottomLeft => BottomLeft,
        _ => BottomRight,
    };

    public CornerSet With(Corner corner, CornerAction action) => corner switch
    {
        Corner.TopLeft => this with { TopLeft = action },
        Corner.TopRight => this with { TopRight = action },
        Corner.BottomLeft => this with { BottomLeft = action },
        _ => this with { BottomRight = action },
    };

    public bool Any => TopLeft != CornerAction.None || TopRight != CornerAction.None || BottomLeft != CornerAction.None || BottomRight != CornerAction.None;

    public bool IsValid => Enum.IsDefined(TopLeft) && Enum.IsDefined(TopRight) && Enum.IsDefined(BottomLeft) && Enum.IsDefined(BottomRight);
}

/// <summary>The feature's section in settings.json (<c>modules.mac-desktop</c>). See docs/mac-style/brief.md.</summary>
public sealed record MacDesktopSettings
{
    /// <summary>Windows until the user picks Mac-style: installing the feature (Everything, Power user) changes nothing by itself.</summary>
    public DesktopStyle Style { get; init; } = DesktopStyle.Windows;

    public bool MenuBar { get; init; } = true;
    public bool Dock { get; init; } = true;

    /// <summary>The island in the middle of the main display's menu bar. It needs the menu bar.</summary>
    public bool Island { get; init; } = true;

    public DockHiding DockHide { get; init; } = DockHiding.AlwaysShown;
    public DockEdge DockPosition { get; init; } = DockEdge.Bottom;
    public bool Magnify { get; init; } = true;

    /// <summary>The size icons near the pointer grow to, in DIPs (48 at rest).</summary>
    public int MagnifiedSize { get; init; } = 72;

    /// <summary>
    /// The menu bar's items, left to right (<see cref="Chippi.Features.MacDesktop.MenuBar.BarItems"/> ids); the clock comes after them. Null until
    /// the user changes them: the start set then.
    /// </summary>
    public IReadOnlyList<string>? BarItems { get; init; }

    /// <summary>
    /// Control Center's tiles, in order (<see cref="Chippi.Features.MacDesktop.ControlCenter.CcTiles"/> ids). Null until the
    /// user changes them: the start set then.
    /// </summary>
    public IReadOnlyList<string>? ControlTiles { get; init; }

    /// <summary>
    /// The dock's pinned apps, in order (a program's path or a Start menu parsing name). Null until the first start, which
    /// brings the taskbar's pins over.
    /// </summary>
    public IReadOnlyList<string>? Pins { get; init; }

    /// <summary>Launchpad's order once arranged (its apps' keys); null keeps A to Z. New apps go at the end; removed ones drop out.</summary>
    public IReadOnlyList<string>? LaunchpadOrder { get; init; }

    /// <summary>Launchpad's tile in the dock, after Start and Finder.</summary>
    public bool LaunchpadTile { get; init; } = true;

    /// <summary>Launchpad's shortcut; none until the user sets one.</summary>
    public Chippi.Core.Shortcuts.KeyShortcut? LaunchpadShortcut { get; init; }

    /// <summary>The Assistant's shortcut (hold to talk, tap to type); none until the user sets one.</summary>
    public Chippi.Core.Shortcuts.KeyShortcut? AssistantShortcut { get; init; }

    /// <summary>The Assistant may propose Chippi's own actions (each runs only on its button).</summary>
    public bool AssistantActions { get; init; } = true;

    /// <summary>Speak answers: when asked by voice (true) or never.</summary>
    public bool AssistantSpeaks { get; init; } = true;

    /// <summary>Windows' voice for spoken answers, by name; null for Windows' default.</summary>
    public string? AssistantVoice { get; init; }

    /// <summary>Voice in's language tag ("en-US"); null for Windows' speech language.</summary>
    public string? AssistantLanguage { get; init; }

    /// <summary>Mission Control's shortcut; none until the user sets one.</summary>
    public Chippi.Core.Shortcuts.KeyShortcut? MissionShortcut { get; init; }

    /// <summary>Force Quit's shortcut: Ctrl+Alt+Esc until the user changes or removes it (null).</summary>
    public Chippi.Core.Shortcuts.KeyShortcut? ForceQuitShortcut { get; init; } = new(Chippi.Core.Shortcuts.ShortcutModifiers.Control | Chippi.Core.Shortcuts.ShortcutModifiers.Alt, Chippi.Core.Shortcuts.KeyShortcut.Escape);

    /// <summary>The names of Windows' virtual desktops along Mission Control's top.</summary>
    public bool MissionDesktops { get; init; } = true;

    /// <summary>Each display's hot corners, by its stable id (<c>DisplayInfo.Id</c>); null or missing for none.</summary>
    public IReadOnlyDictionary<string, CornerSet>? HotCorners { get; init; }

    /// <summary>How long the pointer rests in a corner before it fires, in ms.</summary>
    public int CornerDelay { get; init; } = 250;

    /// <summary>A corner fires only while Ctrl is held.</summary>
    public bool CornerCtrl { get; init; }

    public const int MinCornerDelay = 0, MaxCornerDelay = 2000;

    /// <summary>Settings › Dock › Icon style.</summary>
    public DockIconStyle IconStyle { get; init; } = DockIconStyle.Default;

    /// <summary>Tinted's color as #RRGGBB; null follows Windows' accent.</summary>
    public string? Tint { get; init; }

    /// <summary>The name over the icon under the pointer.</summary>
    public bool Labels { get; init; } = true;

    /// <summary>The last closed apps that aren't pinned, after a divider.</summary>
    public bool RecentApps { get; init; }

    /// <summary>Those apps, newest first (a program's path or a Start menu parsing name), at most <see cref="MaxRecent"/>.</summary>
    public IReadOnlyList<string>? Recent { get; init; }

    /// <summary>Icons picked with Change icon: an app's key to the copy's file name in the module's data folder.</summary>
    public IReadOnlyDictionary<string, string>? CustomIcons { get; init; }

    /// <summary>Settings › Dock › Minimize into.</summary>
    public DockMinimize MinimizeInto { get; init; } = DockMinimize.AppIcon;

    /// <summary>A press on an empty spot of the dock shows the desktop; a second brings the windows back.</summary>
    public bool ShowDesktop { get; init; } = true;

    /// <summary>The dock's folders, in order. Null until the user changes them: Downloads then.</summary>
    public IReadOnlyList<DockStack>? Stacks { get; init; }

    /// <summary>Notification Center's widgets, in order. Null until edited: the start list then.</summary>
    public IReadOnlyList<string>? NcWidgets { get; init; }

    /// <summary>The bar shows a count beside the clock while unread notifications wait; Windows is read every 5 s for it.</summary>
    public bool NcUnreadCount { get; init; }

    /// <summary>The Clock widget's time zone (a Windows zone id). Null: UTC.</summary>
    public string? NcClockZone { get; init; }

    public const int MaxRecent = 3;

    public const int MinMagnified = 56, MaxMagnified = 96;

    public void Validate()
    {
        if (!Enum.IsDefined(Style) || !Enum.IsDefined(DockHide) || !Enum.IsDefined(DockPosition) || !Enum.IsDefined(IconStyle) || !Enum.IsDefined(MinimizeInto)
            || (Stacks ?? []).Any(st => st is null || string.IsNullOrWhiteSpace(st.Folder) || !Enum.IsDefined(st.Sort) || !Enum.IsDefined(st.View))
            || CornerDelay is < MinCornerDelay or > MaxCornerDelay || (HotCorners ?? new Dictionary<string, CornerSet>()).Any(p => p.Value is null || !p.Value.IsValid)
            || MagnifiedSize is < MinMagnified or > MaxMagnified || (Tint is not null && Chippi.Features.MacDesktop.Dock.IconStyles.ParseTint(Tint) is null))
            throw new ArgumentException("Invalid macOS shell settings");
    }

    public bool IsMac => Style == DesktopStyle.MacStyle;

    /// <summary>The taskbar hides while the menu bar or the dock stands in for it.</summary>
    public bool HidesTaskbar => IsMac && (MenuBar || Dock);

    /// <summary>The island takes the widget's place: the mode is on with its menu bar and its Island switch.</summary>
    public bool ShowsIsland => IsMac && MenuBar && Island;

    public bool Equals(MacDesktopSettings? other) => other is not null
        && Style == other.Style && MenuBar == other.MenuBar && Dock == other.Dock && Island == other.Island
        && DockHide == other.DockHide && DockPosition == other.DockPosition && Magnify == other.Magnify
        && MagnifiedSize == other.MagnifiedSize
        && IconStyle == other.IconStyle && Tint == other.Tint && Labels == other.Labels && RecentApps == other.RecentApps
        && (Recent ?? []).SequenceEqual(other.Recent ?? [])
        && MinimizeInto == other.MinimizeInto && ShowDesktop == other.ShowDesktop
        && (Stacks ?? []).SequenceEqual(other.Stacks ?? []) && (Stacks is null) == (other.Stacks is null)
        && (CustomIcons ?? new Dictionary<string, string>()).OrderBy(p => p.Key).SequenceEqual((other.CustomIcons ?? new Dictionary<string, string>()).OrderBy(p => p.Key))
        && (BarItems ?? []).SequenceEqual(other.BarItems ?? []) && (BarItems is null) == (other.BarItems is null)
        && (Pins ?? []).SequenceEqual(other.Pins ?? []) && (Pins is null) == (other.Pins is null)
        && (ControlTiles ?? []).SequenceEqual(other.ControlTiles ?? []) && (ControlTiles is null) == (other.ControlTiles is null)
        && (LaunchpadOrder ?? []).SequenceEqual(other.LaunchpadOrder ?? []) && (LaunchpadOrder is null) == (other.LaunchpadOrder is null)
        && (NcWidgets ?? []).SequenceEqual(other.NcWidgets ?? []) && (NcWidgets is null) == (other.NcWidgets is null)
        && NcUnreadCount == other.NcUnreadCount && NcClockZone == other.NcClockZone
        && LaunchpadTile == other.LaunchpadTile && Equals(LaunchpadShortcut, other.LaunchpadShortcut)
        && Equals(MissionShortcut, other.MissionShortcut) && Equals(ForceQuitShortcut, other.ForceQuitShortcut) && MissionDesktops == other.MissionDesktops && CornerDelay == other.CornerDelay
        && CornerCtrl == other.CornerCtrl
        && Equals(AssistantShortcut, other.AssistantShortcut) && AssistantActions == other.AssistantActions && AssistantSpeaks == other.AssistantSpeaks
        && AssistantVoice == other.AssistantVoice && AssistantLanguage == other.AssistantLanguage
        && (HotCorners ?? new Dictionary<string, CornerSet>()).OrderBy(p => p.Key, StringComparer.Ordinal).SequenceEqual((other.HotCorners ?? new Dictionary<string, CornerSet>()).OrderBy(p => p.Key, StringComparer.Ordinal));

    public override int GetHashCode() => HashCode.Combine(Style, MenuBar, Dock, Island, DockHide, DockPosition, MagnifiedSize, Pins?.Count);
}
