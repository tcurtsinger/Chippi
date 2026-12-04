// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Core.Modules;

/// <summary>What a command's row is, which decides its verb and whether it can be hidden.</summary>
public enum ChippiCommandKind
{
    /// <summary>One of the things Chippi does (Keep awake, Dark mode, Lock): Run.</summary>
    Run,

    /// <summary>A value typed in ("keep awake 2 hr" → Keep awake for 2 hr): Run, first in the list, never hidden.</summary>
    Value,

    /// <summary>One of the island's pages, or Settings: Open.</summary>
    Page,

    /// <summary>A clipboard copy: Paste, into the app that was in front.</summary>
    Paste,

    /// <summary>A text snippet: Insert, typed into the app that was in front.</summary>
    Insert,

    /// <summary>A saved app arrangement: Launch, which opens its apps and puts each window back.</summary>
    Launch,
}

/// <summary>
/// One thing Chippi does, as the Command bar lists it (docs/phase-5.5/command-bar.md) and the Radial menu will. Every
/// running feature adds its own through <see cref="IModuleUi.AddCommands"/>; the registry adds the island's pages and
/// Settings.
/// </summary>
/// <param name="Key">Identifies it across runs, for the uses that rank it and for hiding it ("keep-awake/toggle").</param>
/// <param name="Name">What the row says ("Keep awake", "Volume to 40%").</param>
/// <param name="Icon">Lucide icon key, as in <see cref="FeatureDescriptor.Icon"/>.</param>
/// <param name="Run">Does it. Called on the UI thread; a failure throws.</param>
public sealed record ChippiCommand(string Key, string Name, string Icon, Func<Task> Run)
{
    /// <summary>More words it's found by ("mic microphone").</summary>
    public string Words { get; init; } = "";

    /// <summary>The row's second line: what it is or where it lives.</summary>
    public string Detail { get; init; } = "Chippi";

    public ChippiCommandKind Kind { get; init; } = ChippiCommandKind.Run;

    /// <summary>A small level bar beside the name, 0 to 1 ("Volume to 40%"); null for none.</summary>
    public double? Level { get; init; }

    /// <summary>
    /// Whether it's on, for a command that turns something on and off (Key debounce, Always on in games): its Run flips it.
    /// Null for one that only runs. Read with the list, so it follows the state.
    /// </summary>
    public bool? IsOn { get; init; }

    /// <summary>The Actions tile it shows on (docs/phase-6/architecture.md §3); null for none.</summary>
    public ActionsTile? Tile { get; init; }

    /// <summary>A window command's one shared action. Other doors supply their own captured target.</summary>
    public Chippi.Core.Actions.ChippiAction? WindowAction { get; init; }

    /// <summary>The row's own verb when the kind's usual one doesn't say it ("Free", "Stop"); empty for a row that is only text; null for the kind's.</summary>
    public string? Verb { get; init; }

    /// <summary>The verb asks Windows for admin: the row shows the UAC shield beside it.</summary>
    public bool NeedsAdmin { get; init; }

    /// <summary>A short value an Actions menu row shows at its right ("1.0 GB"); null for none. Search shows <see cref="Detail"/> only.</summary>
    public string? MenuNote { get; init; }

    /// <summary>Only an Actions menu row: Search and the action picker leave it out (Cleaner's row opens its list; its Search verb asks).</summary>
    public bool MenuOnly { get; init; }

    /// <summary>A program whose own icon the row shows in place of <see cref="Icon"/> (Port manager's holder); null for the glyph.</summary>
    public string? IconPath { get; init; }

    /// <summary>The whole text a preview pane shows for it (a copy's full text, Spotlight); null for none.</summary>
    public string? Preview { get; init; }
}

/// <summary>
/// A tile another feature adds to Actions. Commands with the same <see cref="Key"/> share one tile: a menu lists them as
/// rows and steps into the page, as Power does; otherwise the tile runs its one command, or switches it when it has
/// <see cref="ChippiCommand.IsOn"/>. A tile takes the label and icon of its first command's.
/// </summary>
/// <param name="Key">Its position's name in the saved gallery ("input"); never changes.</param>
/// <param name="Label">The tile's one word ("Input").</param>
/// <param name="Icon">Lucide icon key, as in <see cref="FeatureDescriptor.Icon"/>.</param>
public sealed record ActionsTile(string Key, string Label, string Icon)
{
    /// <summary>The tile steps into a list of its commands; false for a tile of one command.</summary>
    public bool Menu { get; init; }

    /// <summary>
    /// A menu's own view (a WPF element), shown under its title in place of its rows, made again each time the menu opens:
    /// Snap's layout pictures and window commands (docs/phase-6/design/actions-shortcuts.html, sheet-menus). Null for rows.
    /// </summary>
    public Func<object>? View { get; init; }

    /// <summary>
    /// Asked as Actions opens: true opens this menu straight away (a run of Snap's arrangements a click on the bar wants to
    /// show). The tile consumes its ask, so the next opening is the usual one.
    /// </summary>
    public Func<bool>? OpensNow { get; init; }

    /// <summary>The Phase 6 switches: Debounce's, Close protection, Focus follows mouse, Always on in games.</summary>
    public static ActionsTile Input { get; } = new("input", "Input", "Mouse") { Menu = true };
}

/// <summary>
/// A menu's view (<see cref="ActionsTile.View"/>) with pages of its own: Snap's Arrangements and a run of one. Actions
/// shows its title and the element beside it in the header, and asks it first when Back is pressed.
/// </summary>
public interface IActionsMenuView
{
    /// <summary>The header's title while the view shows; null for the tile's label.</summary>
    string? Title { get; }

    /// <summary>A WPF element at the header's right ("Arrangements"), or null.</summary>
    object? Aside { get; }

    /// <summary>Steps back within the view: true when it did, and the menu stays open.</summary>
    bool Back();

    /// <summary>Raised on the UI thread when <see cref="Title"/> or <see cref="Aside"/> changed.</summary>
    event Action? HeaderChanged;
}
