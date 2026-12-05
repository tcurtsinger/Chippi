// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Features.MacDesktop.Shell;

namespace Chippi.Features.MacDesktop.Launchpad;

/// <summary>One of Launchpad's apps: its name, the Start menu id that opens it (<c>shell:AppsFolder\…</c>), and its program.</summary>
public sealed record LaunchpadApp(string Name, string Key, string Target = "", string Arguments = "")
{
    /// <summary>A Store (packaged) app: it never runs as admin.</summary>
    public bool IsStore => Key.Contains('!', StringComparison.Ordinal);

    /// <summary>A Chippi app (<see cref="BundledApps"/>): the command that opens it, by key; null for the Start menu's apps.</summary>
    public string? Command { get; init; }
}

/// <summary>
/// What Launchpad shows and where (Shared/spotlight-launchpad-brief.md): the Start menu's apps, A to Z until arranged, 7 × 5
/// a page; a search keeps the apps with a word that starts with each word typed. Pure: the window and the tests use it.
/// </summary>
public static class LaunchpadLayout
{
    public const int Columns = 7, Rows = 5, PerPage = Columns * Rows;

    private static readonly char[] Breaks = [' ', '-', '_', '.', '&', '(', ')', ',', ':', '/', '+'];

    /// <summary>The Start menu's apps that can be opened by their id, one per id, uninstallers left out; then Chippi's own apps.</summary>
    public static IReadOnlyList<LaunchpadApp> From(IEnumerable<CatalogApp> apps, IEnumerable<LaunchpadApp>? bundled = null) =>
    [
        .. bundled ?? [],
        .. apps.Where(a => a.Name.Length > 0 && a.AppId.Length > 0
                && !(a.Target.Length > 0 && Path.GetFileName(a.Target).StartsWith("unins", StringComparison.OrdinalIgnoreCase))
                && !a.Name.StartsWith("Uninstall ", StringComparison.OrdinalIgnoreCase))
            .DistinctBy(a => a.AppId, StringComparer.OrdinalIgnoreCase)
            .Select(a => new LaunchpadApp(a.Name, a.AppId, a.Target, a.Arguments)),
    ];

    /// <summary>
    /// The order they show in: A to Z with nothing <paramref name="saved"/>; else the saved order, the apps it no longer
    /// finds dropped, and the apps it doesn't name yet after it, A to Z.
    /// </summary>
    public static IReadOnlyList<LaunchpadApp> Order(IReadOnlyList<LaunchpadApp> apps, IReadOnlyList<string>? saved)
    {
        var az = apps.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(a => a.Key, StringComparer.Ordinal).ToList();
        if (saved is not { Count: > 0 })
            return az;
        var byKey = new Dictionary<string, LaunchpadApp>(StringComparer.OrdinalIgnoreCase);
        foreach (var app in az)
            byKey.TryAdd(app.Key, app);
        var ordered = new List<LaunchpadApp>();
        var placed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string key in saved)
            if (byKey.TryGetValue(key, out var app) && placed.Add(key))
                ordered.Add(app);
        ordered.AddRange(az.Where(a => placed.Add(a.Key)));
        return ordered;
    }

    private const string AppsFolder = @"shell:AppsFolder\";

    /// <summary>What Windows' icon reader is asked for: the app's Start menu entry, never its bare id.</summary>
    public static string IconPath(LaunchpadApp app) => AppsFolder + app.Key;

    /// <summary>
    /// What Run as admin starts with <c>runas</c>: the shortcut's own program and arguments (two entries can share one
    /// program, as a browser's web apps do), or the Start menu entry itself when it has no program file.
    /// </summary>
    public static (string File, string Arguments) Elevation(LaunchpadApp app) =>
        app.Target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(app.Target)
            ? (app.Target, app.Arguments)
            : (AppsFolder + app.Key, "");

    public static int Pages(int count) => Math.Max(1, (count + PerPage - 1) / PerPage);

    public static IReadOnlyList<LaunchpadApp> Page(IReadOnlyList<LaunchpadApp> apps, int page) =>
        [.. apps.Skip(Math.Clamp(page, 0, Pages(apps.Count) - 1) * PerPage).Take(PerPage)];

    /// <summary>The apps with a word starting with each word of <paramref name="query"/>, in their order ("ca": Calculator, Camera).</summary>
    public static IReadOnlyList<LaunchpadApp> Filter(IReadOnlyList<LaunchpadApp> apps, string query)
    {
        string[] typed = query.Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (typed.Length == 0)
            return apps;
        return [.. apps.Where(app =>
        {
            string[] words = app.Name.ToLowerInvariant().Split(Breaks, StringSplitOptions.RemoveEmptyEntries);
            return typed.All(t => words.Any(w => w.StartsWith(t, StringComparison.Ordinal)));
        })];
    }

    /// <summary>The order after dragging the app at <paramref name="from"/> to <paramref name="to"/>, as the keys to save.</summary>
    public static IReadOnlyList<string> Move(IReadOnlyList<LaunchpadApp> ordered, int from, int to)
    {
        var keys = ordered.Select(a => a.Key).ToList();
        if (from < 0 || from >= keys.Count)
            return keys;
        to = Math.Clamp(to, 0, keys.Count - 1);
        string key = keys[from];
        keys.RemoveAt(from);
        keys.Insert(to, key);
        return keys;
    }

    /// <summary>The cell a point falls in on a page laid out <paramref name="cell"/> apart from <paramref name="origin"/>; -1 outside.</summary>
    public static int CellAt(System.Windows.Point at, System.Windows.Point origin, System.Windows.Size cell, int count)
    {
        double x = (at.X - origin.X) / cell.Width, y = (at.Y - origin.Y) / cell.Height;
        if (x < 0 || y < 0 || x >= Columns || y >= Rows)
            return -1;
        int index = (int)y * Columns + (int)x;
        return index < count ? index : count - 1;
    }
}
