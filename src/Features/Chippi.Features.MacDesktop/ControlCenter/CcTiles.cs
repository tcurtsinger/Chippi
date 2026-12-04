// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>
/// One tile Control Center can hold: its width in the panel's four columns (1 square, 2 half, 4 the whole row) and the
/// Chippi feature it needs running (null for Windows' own settings, which need none).
/// </summary>
public sealed record CcTileInfo(string Id, string Name, int Span, string? Feature = null);

/// <summary>
/// Control Center's tiles (Designs/macos-control-center): which there are, the start set, and how the saved list changes in
/// Edit, in the same shape as the bar's items. Pure and tested.
/// </summary>
public static class CcTiles
{
    public const string WiFi = "wifi", Bluetooth = "bluetooth", KeepAwake = "keep-awake", DarkMode = "dark-mode",
        Display = "display", Sound = "sound", NowPlaying = "now-playing", Mic = "mic", Capture = "capture", Record = "record",
        Displays = "displays", PickColor = "pick-color", CopyText = "copy-text", Clipboard = "clipboard", Shelf = "shelf";

    /// <summary>Every tile, in the order Edit lists them.</summary>
    public static IReadOnlyList<CcTileInfo> All { get; } =
    [
        new(WiFi, "Wi-Fi", 2),
        new(Bluetooth, "Bluetooth", 2),
        new(KeepAwake, "Keep awake", 2, "keep-awake"),
        new(DarkMode, "Dark mode", 2),
        new(Display, "Display", 4, "displays"),
        new(Sound, "Sound", 4),
        new(NowPlaying, "Now Playing", 4),
        new(Mic, "Mic", 1, "mic-mute"),
        new(Capture, "Capture", 1, "screen-capture"),
        new(Record, "Record", 1, "screen-recording"),
        new(Displays, "Displays", 1, "displays"),
        new(PickColor, "Color picker", 1, "color-picker"),
        new(CopyText, "Copy text", 1, "screen-text"),
        new(Clipboard, "Clipboard", 1, "clipboard-history"),
        new(Shelf, "Shelf", 1, "shelf"),
    ];

    /// <summary>The panel before the user changes it, as the mock draws it.</summary>
    public static IReadOnlyList<string> Start { get; } =
        [WiFi, Bluetooth, KeepAwake, DarkMode, Display, Sound, NowPlaying, Mic, Capture, Record, Displays];

    public static CcTileInfo? Find(string id) => All.FirstOrDefault(tile => tile.Id == id);

    /// <summary>
    /// What a press on a Chippi tile runs: a command's or page's key, the features' own (Chippi.App's tests hold them
    /// against the features' constants). Null for the tiles Control Center works itself.
    /// </summary>
    public static (bool Page, string Key)? Runs(string id) => id switch
    {
        KeepAwake => (false, "keep-awake/toggle"),
        Mic => (false, "mic-mute/toggle"),
        Capture => (false, "screen-capture/region"),
        Record => (true, "recording"),
        Displays => (true, "displays"),
        PickColor => (false, "color-picker/pick"),
        CopyText => (false, "screen-text/copy"),
        Clipboard => (true, "clipboard"),
        Shelf => (true, "shelf"),
        _ => null,
    };

    /// <summary>Whether a tile can show now: its feature runs. Windows' own (Wi-Fi, Bluetooth, Dark mode, Sound, Now Playing) always can.</summary>
    public static bool Available(string id, Func<string, bool> running) => Find(id) switch
    {
        null => false,
        { Feature: { } feature } => running(feature),
        _ => true,
    };

    /// <summary>The tiles in the panel, in order: the saved list, or the start set, without anything unknown, repeated or unavailable.</summary>
    public static IReadOnlyList<string> Shown(IReadOnlyList<string>? saved, Func<string, bool> available) =>
        [.. (saved ?? Start).Distinct().Where(id => Find(id) is not null && available(id))];

    /// <summary>What Edit's Add offers: every available tile not in the panel, in <see cref="All"/>'s order.</summary>
    public static IReadOnlyList<string> CanAdd(IReadOnlyList<string> shown, Func<string, bool> available) =>
        [.. All.Select(tile => tile.Id).Where(id => !shown.Contains(id) && available(id))];

    public static IReadOnlyList<string> Added(IReadOnlyList<string> shown, string id) =>
        shown.Contains(id) || Find(id) is null ? shown : [.. shown, id];

    /// <summary>What to save after an edit, keeping tiles that can't show now (their feature is off) where they were.</summary>
    public static IReadOnlyList<string> Kept(IReadOnlyList<string>? saved, IReadOnlyList<string> before, IReadOnlyList<string> after) =>
        ItemOrder.Kept(saved ?? Start, before, after, id => Find(id) is not null);
}

/// <summary>How an ordered list of items the user edits changes: the bar's items and Control Center's tiles.</summary>
public static class ItemOrder
{
    /// <summary>The list with <paramref name="id"/> at place <paramref name="to"/>; the same list when it isn't there or doesn't move.</summary>
    public static IReadOnlyList<string> Moved(IReadOnlyList<string> shown, string id, int to)
    {
        int from = shown.ToList().IndexOf(id);
        to = Math.Clamp(to, 0, Math.Max(0, shown.Count - 1));
        if (from < 0 || from == to)
            return shown;
        var list = shown.ToList();
        list.RemoveAt(from);
        list.Insert(to, id);
        return list;
    }

    public static IReadOnlyList<string> Removed(IReadOnlyList<string> shown, string id) => [.. shown.Where(other => other != id)];

    /// <summary>
    /// What to save after an edit turned <paramref name="before"/> (what showed) into <paramref name="after"/>: the edit,
    /// with the saved items that couldn't show kept, each after the item it followed (the nearest one still shown).
    /// </summary>
    public static IReadOnlyList<string> Kept(IReadOnlyList<string> saved, IReadOnlyList<string> before, IReadOnlyList<string> after, Func<string, bool> known)
    {
        var first = new List<string>();
        var following = new Dictionary<string, List<string>>();
        var held = first;
        foreach (string id in saved.Distinct())
        {
            if (after.Contains(id))
                held = following[id] = [];
            else if (!before.Contains(id) && known(id))
                held.Add(id);
        }
        var kept = new List<string>(first);
        foreach (string id in after.Distinct())
        {
            kept.Add(id);
            if (following.TryGetValue(id, out var behind))
                kept.AddRange(behind);
        }
        return kept;
    }
}
