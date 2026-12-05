// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.NotificationCenter;

/// <summary>A widget under the notifications. <paramref name="Wide"/> spans both columns.</summary>
public sealed record NcWidgetInfo(string Id, string Name, bool Wide, string? Feature = null);

/// <summary>Notification Center's widgets: which there are, which show, and Edit's remove, reorder and add. Pure and tested.</summary>
public static class NcWidgets
{
    public const string Calendar = "calendar", System = "system", NowPlaying = "now-playing", Agents = "agents", Battery = "battery", Clock = "clock";

    /// <summary>Every widget, in the order Edit's add row lists them.</summary>
    public static IReadOnlyList<NcWidgetInfo> All { get; } =
    [
        new(Calendar, "Calendar", Wide: true),
        new(System, "System", Wide: false, "system-monitor"),
        new(NowPlaying, "Now Playing", Wide: false),
        new(Agents, "Agents", Wide: true, "agent-usage"),
        new(Battery, "Battery", Wide: false),
        new(Clock, "Clock", Wide: false),
    ];

    /// <summary>The widgets before they're edited, as the mock draws them.</summary>
    public static IReadOnlyList<string> Start { get; } = [Calendar, System, NowPlaying, Agents];

    public static NcWidgetInfo? Find(string id) => All.FirstOrDefault(w => w.Id == id);

    /// <summary>Whether a widget can show: its feature runs, there's media to play, there's a battery.</summary>
    public static bool Available(string id, Func<string, bool> running, bool media, bool battery) => Find(id) switch
    {
        null => false,
        { Feature: { } feature } => running(feature),
        { Id: NowPlaying } => media,
        { Id: Battery } => battery,
        _ => true,
    };

    /// <summary>The widgets that show, in order: the saved list (or <see cref="Start"/>), unknown and unavailable ones left out.</summary>
    public static IReadOnlyList<string> Showing(IReadOnlyList<string>? saved, Func<string, bool> available) =>
        [.. (saved ?? Start).Distinct().Where(id => Find(id) is not null && available(id))];

    /// <summary>What Edit's add row offers: available, not showing.</summary>
    public static IReadOnlyList<NcWidgetInfo> Addable(IReadOnlyList<string> showing, Func<string, bool> available) =>
        [.. All.Where(w => !showing.Contains(w.Id) && available(w.Id))];

    /// <summary>
    /// The list to save after an edit of the showing ones: <paramref name="showing"/> as edited, with the saved ones that are only unavailable now
    /// kept in their places (so a feature turned off and on again brings its widget back).
    /// </summary>
    public static IReadOnlyList<string> Save(IReadOnlyList<string>? saved, IReadOnlyList<string> before, IReadOnlyList<string> showing)
    {
        var result = new List<string>(showing);
        var hidden = (saved ?? Start).Where(id => !before.Contains(id) && Find(id) is not null).ToList();
        foreach (var id in hidden)
        {
            if (result.Contains(id))
                continue;
            // After the widget it followed in the saved list, else first.
            var list = (saved ?? Start).ToList();
            int at = list.IndexOf(id);
            string? after = list.Take(at).LastOrDefault(result.Contains);
            result.Insert(after is null ? 0 : result.IndexOf(after) + 1, id);
        }
        return result;
    }

    /// <summary>Moves <paramref name="id"/> to <paramref name="index"/> in the showing list (a drag).</summary>
    public static IReadOnlyList<string> Move(IReadOnlyList<string> showing, string id, int index)
    {
        var list = showing.ToList();
        if (!list.Remove(id))
            return showing;
        list.Insert(Math.Clamp(index, 0, list.Count), id);
        return list;
    }
}
