// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using Chippi.Features.Notes.Editor;
using Chippi.Features.Scratchpad;

namespace Chippi.Features.Notes.Engine;

/// <summary>Where the list looks: every note, the pinned ones, one folder, or Recently deleted.</summary>
public readonly record struct Place(PlaceKind Kind, long Folder = 0)
{
    public static Place All => new(PlaceKind.All);
    public static Place Pinned => new(PlaceKind.Pinned);
    public static Place Deleted => new(PlaceKind.Deleted);
    public static Place In(long folder) => new(PlaceKind.Folder, folder);
}

public enum PlaceKind { All, Pinned, Folder, Deleted }

/// <summary>A sidebar row: a place, its name and how many notes it holds.</summary>
public sealed record SideRow(Place Place, string Name, int Count);

/// <summary>A list row: the note's title (its first line), its time, its first words, and whether it's pinned.</summary>
public sealed record NoteRow(long Id, string Title, string Time, string Preview, bool Pinned);

/// <summary>A heading in the list (Pinned, Today, Previous 7 days, a month, Results) and its rows.</summary>
public sealed record NoteGroup(string Name, IReadOnlyList<NoteRow> Rows);

/// <summary>
/// The Notes window's model: a third view on Scratchpad's session (the island page and Settings are the others). It keeps where the
/// list looks, the search and the selection; everything else is the shared document. Pure over the session and a clock.
/// </summary>
public sealed class NotesModel
{
    private readonly ScratchpadSession _session;
    private readonly TimeProvider _time;
    private readonly Dictionary<long, (string Text, string Title, string Preview)> _read = [];
    private long _deletedSelected;
    private bool _changedHere;

    public NotesModel(ScratchpadSession session, TimeProvider? time = null)
    {
        _session = session;
        _time = time ?? TimeProvider.System;
    }

    public ScratchpadSession Session => _session;

    public Place Place { get; private set; } = Place.All;

    /// <summary>The search, across every live note; empty for none.</summary>
    public string Query { get; private set; } = "";

    public bool Searching => Query.Length > 0;

    public ScratchpadDocument? Document => _session.State.Document;

    public bool LoadFailed => _session.State.LoadFailed;

    /// <summary>
    /// "Save failed" shows in this window only when it changed something since the last good save: typing, or any action here (a
    /// folder renamed, a note moved, one deleted with nothing left selected).
    /// </summary>
    public bool SaveFailed => _changedHere && _session.State.SaveFailed;

    /// <summary>Whether Restore has room: off at 500 live notes, on again once one goes.</summary>
    public bool CanRestore => Document?.CanRestore == true;

    /// <summary>The selected note: a live one, or in Recently deleted, a deleted one; null when the list is empty.</summary>
    public ScratchpadNote? Selected
    {
        get
        {
            if (Document is not { } doc)
                return null;
            if (Place.Kind == PlaceKind.Deleted && !Searching)
                return doc.Deleted.FirstOrDefault(n => n.Id == _deletedSelected) ?? Shown(doc).FirstOrDefault();
            var shown = Shown(doc);
            return shown.FirstOrDefault(n => n.Id == doc.NotesSelectedId) ?? shown.FirstOrDefault();
        }
    }

    public bool SelectedIsDeleted => Place.Kind == PlaceKind.Deleted && !Searching && Selected is not null;

    public string Title(ScratchpadNote note) => Read(note).Title;

    // ---- the panes ----

    public IReadOnlyList<SideRow> Sidebar()
    {
        if (Document is not { } doc)
            return [];
        var rows = new List<SideRow>
        {
            new(Place.All, "All notes", doc.Notes.Count),
            new(Place.Pinned, "Pinned", doc.Notes.Count(n => n.Pinned)),
        };
        rows.AddRange(doc.Folders.Select(f => new SideRow(Place.In(f.Id), f.Name, doc.Notes.Count(n => n.Folder == f.Id))));
        rows.Add(new(Place.Deleted, "Recently deleted", doc.Deleted.Count));
        return rows;
    }

    /// <summary>The list's heading and its count.</summary>
    public (string Name, int Count) Heading()
    {
        if (Document is not { } doc)
            return ("All notes", 0);
        if (Searching)
            return ("Search", Shown(doc).Count);
        var name = Place.Kind switch
        {
            PlaceKind.Pinned => "Pinned",
            PlaceKind.Deleted => "Recently deleted",
            PlaceKind.Folder => doc.Folders.FirstOrDefault(f => f.Id == Place.Folder)?.Name ?? "All notes",
            _ => "All notes",
        };
        return (name, Shown(doc).Count);
    }

    /// <summary>The list: pinned notes on top, then Today, Previous 7 days and each month, newest first; one Results group for a search.</summary>
    public IReadOnlyList<NoteGroup> Groups()
    {
        if (Document is not { } doc)
            return [];
        var now = _time.GetLocalNow();
        var notes = Shown(doc).OrderByDescending(n => Place.Kind == PlaceKind.Deleted && !Searching ? n.DeletedAt : n.Modified).ThenByDescending(n => n.Id).ToList();
        if (Searching)
            return notes.Count == 0 ? [] : [new("Results", notes.Select(n => Row(n, now, Query)).ToArray())];
        if (Place.Kind == PlaceKind.Deleted)
            return notes.Count == 0 ? [] : [new("Recently deleted", notes.Select(n => Row(n, now)).ToArray())];
        var groups = new List<NoteGroup>();
        var pinned = Place.Kind == PlaceKind.Pinned ? [] : notes.Where(n => n.Pinned).ToList();
        if (pinned.Count > 0)
            groups.Add(new("Pinned", pinned.Select(n => Row(n, now)).ToArray()));
        foreach (var bucket in notes.Except(pinned).GroupBy(n => Bucket(n.Modified ?? now, now)))
            groups.Add(new(bucket.Key, bucket.Select(n => Row(n, now)).ToArray()));
        return groups;
    }

    /// <summary>The note's own heading: the date it was last edited, or for a deleted note, how long ago it went.</summary>
    public string NoteDate(ScratchpadNote note)
    {
        var now = _time.GetLocalNow();
        if (note.DeletedAt is { } deleted)
        {
            int days = (int)Math.Floor((now - deleted).TotalDays);
            return days switch { < 1 => "Deleted today", 1 => "Deleted 1 day ago", _ => $"Deleted {days} days ago" };
        }
        var at = (note.Modified ?? now).ToLocalTime();
        return at.ToString("MMMM d, yyyy 'at' ", CultureInfo.CurrentCulture) + at.ToString("t", CultureInfo.CurrentCulture);
    }

    private NoteRow Row(ScratchpadNote note, DateTimeOffset now, string? query = null)
    {
        var read = Read(note);
        string preview = note.DeletedAt is not null && query is null ? NoteDate(note) : query is null ? read.Preview : Around(note.Text, query) ?? read.Preview;
        var time = note.DeletedAt is { } deleted && query is null ? deleted : note.Modified ?? now;
        return new(note.Id, read.Title, Time(time, now), preview, note.Pinned && note.DeletedAt is null);
    }

    // A search row shows the words around the first match.
    private static string? Around(string text, string query)
    {
        int at = text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase);
        if (at < 0)
            return null;
        int lineStart = text.LastIndexOf('\n', Math.Max(0, at - 1)) + 1;
        int lineEnd = text.IndexOf('\n', at);
        var line = text[lineStart..(lineEnd < 0 ? text.Length : lineEnd)].TrimEnd('\r');
        var style = NoteMarkdown.Line(line);
        return NoteMarkdown.Plain(line[Math.Min(style.Marker, line.Length)..]).Trim();
    }

    internal static string Bucket(DateTimeOffset at, DateTimeOffset now)
    {
        var day = at.ToLocalTime().Date;
        var today = now.ToLocalTime().Date;
        if (day >= today)
            return "Today";
        if (day > today.AddDays(-7))
            return "Previous 7 days";
        return day.Year == today.Year
            ? day.ToString("MMMM", CultureInfo.CurrentCulture)
            : day.ToString("MMMM yyyy", CultureInfo.CurrentCulture);
    }

    internal static string Time(DateTimeOffset at, DateTimeOffset now)
    {
        var local = at.ToLocalTime();
        var today = now.ToLocalTime().Date;
        if (local.Date >= today)
            return local.ToString("t", CultureInfo.CurrentCulture);
        if (local.Date > today.AddDays(-7))
            return local.ToString("ddd", CultureInfo.CurrentCulture);
        return local.Year == today.Year
            ? local.ToString("MMM d", CultureInfo.CurrentCulture)
            : local.ToString("MMM d, yyyy", CultureInfo.CurrentCulture);
    }

    private IReadOnlyList<ScratchpadNote> Shown(ScratchpadDocument doc)
    {
        if (Searching)
            return doc.Notes.Where(n => n.Text.Contains(Query, StringComparison.CurrentCultureIgnoreCase)).ToList();
        return Place.Kind switch
        {
            PlaceKind.Pinned => doc.Notes.Where(n => n.Pinned).ToList(),
            PlaceKind.Folder => doc.Notes.Where(n => n.Folder == Place.Folder).ToList(),
            PlaceKind.Deleted => doc.Deleted,
            _ => doc.Notes,
        };
    }

    // Titles and previews are read once per text: typing in one note re-reads only that note.
    private (string Title, string Preview) Read(ScratchpadNote note)
    {
        if (_read.TryGetValue(note.Id, out var read) && ReferenceEquals(read.Text, note.Text))
            return (read.Title, read.Preview);
        var title = NoteMarkdown.Title(note.Text);
        var preview = NoteMarkdown.Preview(note.Text);
        _read[note.Id] = (note.Text, title, preview);
        return (title, preview);
    }

    // ---- what the window does ----

    public void Go(Place place)
    {
        Place = place;
        Query = "";
    }

    public void Search(string query) => Query = query.Trim();

    /// <summary>Selects a row: in Recently deleted, only this window's; otherwise the Notes view's selection in the document.</summary>
    public Task Select(long id)
    {
        if (Place.Kind == PlaceKind.Deleted && !Searching)
        {
            _deletedSelected = id;
            return Task.CompletedTask;
        }
        return Change(d => d.Select(ScratchpadSurface.Notes, id));
    }

    // Every change this window makes goes through here, so a write that fails shows Save failed here.
    private Task<bool> Change(Func<ScratchpadDocument, ScratchpadDocument> change)
    {
        _changedHere = true;
        return _session.ChangeAsync(change);
    }

    public Task Edit(long id, string text)
    {
        _changedHere = true;
        return _session.EditAsync(id, text);
    }

    /// <summary>A new note where the list looks (in its folder, pinned in Pinned), selected; nothing at 500.</summary>
    public async Task<bool> New()
    {
        if (Document is not { } doc || doc.Notes.Count >= ScratchpadDocument.MaximumNotes)
            return false;
        if (Place.Kind == PlaceKind.Deleted || Searching)
            Go(Place.All);
        long folder = Place.Kind == PlaceKind.Folder ? Place.Folder : 0;
        bool pin = Place.Kind == PlaceKind.Pinned;
        return await Change(d =>
        {
            var added = d.Add(ScratchpadSurface.Notes, folder, "");
            return pin && !ReferenceEquals(added, d) ? added.Pin(added.NotesSelectedId, true) : added;
        });
    }

    public bool CanAdd => Document is { } doc && doc.Notes.Count < ScratchpadDocument.MaximumNotes;

    /// <summary>To Recently deleted, no question; for a deleted note nothing (Empty removes them).</summary>
    public Task Delete(long id) => Change(d => d.Delete(id));

    public Task Restore(long id) => Change(d => d.Restore(id));

    /// <summary>What Empty would delete, taken when its question opens.</summary>
    public IReadOnlyList<long> DeletedIds() => Document?.Deleted.Select(n => n.Id).ToArray() ?? [];

    /// <summary>Empty: deletes only <paramref name="ids"/> (the notes its question counted), never one deleted since.</summary>
    public Task Empty(IReadOnlyList<long> ids) => Change(d => d.EmptyDeleted(ids.ToHashSet()));

    public Task Pin(long id, bool pinned) => Change(d => d.Pin(id, pinned));

    public Task Move(long id, long folder) => Change(d => d.Move(id, folder));

    public Task Duplicate(long id) => Change(d => d.Duplicate(ScratchpadSurface.Notes, id));

    public async Task<long> AddFolder()
    {
        long id = 0;
        await Change(d => d.AddFolder(out id));
        return id;
    }

    public Task RenameFolder(long id, string name) => Change(d => d.RenameFolder(id, name));

    /// <summary>Deletes a folder, its notes to Recently deleted; false ("Delete failed") when they don't all fit, and nothing changes.</summary>
    public async Task<bool> DeleteFolder(long id)
    {
        await Change(d => d.DeleteFolder(id));
        if (Document?.Folders.Any(f => f.Id == id) == true)
            return false;
        if (Place == Place.In(id))
            Go(Place.All);
        return true;
    }

    /// <summary>Retry after "Save failed": writes again; on success the message goes.</summary>
    public async Task<bool> Retry()
    {
        bool saved = await _session.FlushAsync();
        if (saved)
            _changedHere = false;
        return saved;
    }

    /// <summary>The session said a save went through: this window's "Save failed" goes.</summary>
    public void Saw(ScratchpadState state)
    {
        if (!state.SaveFailed && !state.HasChanges)
            _changedHere = false;
    }
}
