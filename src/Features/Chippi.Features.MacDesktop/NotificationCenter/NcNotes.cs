// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;

namespace Chippi.Features.MacDesktop.NotificationCenter;

/// <summary>One of Windows' notifications as Notification Center shows it: its app, when it came, its title and text.</summary>
public sealed record Note(uint Id, string AppId, string AppName, DateTimeOffset Created, string Title, string Body);

/// <summary>Whether Windows lets Chippi read notifications.</summary>
public enum NcAccess { Allowed, Denied, Unavailable }

/// <summary>
/// Windows' notifications (<see cref="WindowsNotifications"/>), or a test's. Read, remove one, remove all: Chippi sends nothing, and
/// a removal clears it from Windows' own Notification Center too.
/// </summary>
public interface INotificationSource
{
    /// <summary>Whether reading is allowed now; asks Windows once when it hasn't been decided.</summary>
    Task<NcAccess> AccessAsync();

    /// <summary>The toasts Windows holds now. Throws when Windows refuses the read.</summary>
    Task<IReadOnlyList<Note>> ReadAsync(CancellationToken token);

    /// <summary>Removes one from Windows. False when Windows refused.</summary>
    bool Remove(uint id);
}

/// <summary>
/// Notification Center's source in dev profiles and tests: allowed and empty, removing nothing. Nothing reads Travis's real notifications
/// unless he approves the run (CHIPPI_NOTIFICATIONS_LIVE=1).
/// </summary>
public sealed class QuietNotifications : INotificationSource
{
    public Task<NcAccess> AccessAsync() => Task.FromResult(NcAccess.Allowed);

    public Task<IReadOnlyList<Note>> ReadAsync(CancellationToken token) => Task.FromResult<IReadOnlyList<Note>>([]);

    public bool Remove(uint id) => false;
}

/// <summary>One app's notifications, newest first.</summary>
public sealed record NoteGroup(string AppId, string AppName, IReadOnlyList<Note> Notes)
{
    public DateTimeOffset Newest => Notes[0].Created;

    /// <summary>Two or more: a stack, expanded by a press.</summary>
    public bool IsStack => Notes.Count > 1;
}

/// <summary>Notification Center's pure rules: groups, times, polling.</summary>
public static class NcRules
{
    /// <summary>By app, each newest first, the app with the newest first.</summary>
    public static IReadOnlyList<NoteGroup> Group(IEnumerable<Note> notes) =>
        [.. notes
            .GroupBy(n => n.AppId, StringComparer.OrdinalIgnoreCase)
            .Select(g =>
            {
                var sorted = g.OrderByDescending(n => n.Created).ThenByDescending(n => n.Id).ToList();
                return new NoteGroup(g.Key, sorted[0].AppName, sorted);
            })
            .OrderByDescending(g => g.Newest)
            .ThenBy(g => g.AppName, StringComparer.CurrentCultureIgnoreCase)];

    /// <summary>"now" under a minute, "4m" under an hour, then the time today, else the day.</summary>
    public static string Time(DateTimeOffset created, DateTimeOffset now, CultureInfo? culture = null)
    {
        culture ??= CultureInfo.CurrentCulture;
        var age = now - created;
        if (age < TimeSpan.FromMinutes(1))
            return "now";
        if (age < TimeSpan.FromHours(1))
            return $"{(int)age.TotalMinutes}m";
        var local = created.ToLocalTime();
        var today = now.ToLocalTime().Date;
        if (local.Date == today)
            return local.ToString("t", culture);
        if (local.Date == today.AddDays(-1))
            return "Yesterday";
        return local.ToString(local.Year == today.Year ? "MMM d" : "d", culture);
    }

    public static readonly TimeSpan OpenPoll = TimeSpan.FromSeconds(1.5), ClosedPoll = TimeSpan.FromSeconds(5);

    /// <summary>How often Windows is read: 1.5 s while the panel is open; 5 s while it's closed and the bar shows the unread count; else never.</summary>
    public static TimeSpan? Poll(bool open, bool unreadCount) => open ? OpenPoll : unreadCount ? ClosedPoll : null;

    /// <summary>The card's two lines: the title alone, or what follows it.</summary>
    public static (string Title, string Body) Lines(IReadOnlyList<string> texts)
    {
        var parts = texts.Select(t => t.Trim()).Where(t => t.Length > 0).ToList();
        return parts.Count switch
        {
            0 => ("", ""),
            1 => (parts[0], ""),
            _ => (parts[0], string.Join("\n", parts.Skip(1))),
        };
    }
}
