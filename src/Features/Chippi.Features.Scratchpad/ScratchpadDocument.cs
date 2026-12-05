// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;

namespace Chippi.Features.Scratchpad;

/// <summary>
/// One note. The fields after <see cref="Text"/> came with Notes: old documents read them as defaults (no folder, not pinned, no times),
/// and the session stamps missing times when it loads.
/// </summary>
public sealed record ScratchpadNote(long Id, string Name, string Text)
{
    /// <summary>The folder's id; 0 for none.</summary>
    public long Folder { get; init; }
    public bool Pinned { get; init; }
    public DateTimeOffset? Created { get; init; }
    public DateTimeOffset? Modified { get; init; }

    /// <summary>When it went to Recently deleted; null while it's live.</summary>
    public DateTimeOffset? DeletedAt { get; init; }
}

public sealed record ScratchpadFolder(long Id, string Name);

public enum ScratchpadSurface { Widget, Settings, Notes }

/// <summary>
/// The complete saved document; names and bodies are sealed together, never settings. <see cref="Notes"/> holds the live notes, which
/// every view shows; <see cref="Deleted"/> holds Recently deleted, which only the Notes app shows.
/// </summary>
public sealed record ScratchpadDocument(long SelectedId, IReadOnlyList<ScratchpadNote> Notes)
{
    public const int MaximumNotes = 500;
    public const int MaximumNameLength = 40;
    public const int MaximumFolders = 100;

    /// <summary>
    /// A bound on Recently deleted only against a broken file: deleting never evicts a note before its 30 days (the 500 limit is for
    /// live notes), and at this many a delete is refused rather than losing one.
    /// </summary>
    public const int MaximumDeleted = 100_000;

    /// <summary>How long Recently deleted keeps a note.</summary>
    public static readonly TimeSpan KeepDeleted = TimeSpan.FromDays(30);

    // Old documents have one selection. Every view starts there until one of them moves.
    public long SettingsSelectedId { get; init; } = SelectedId;
    public long NotesSelectedId { get; init; } = SelectedId;
    public long LastIssuedId { get; init; }
    public IReadOnlyList<ScratchpadNote> Deleted { get; init; } = [];
    public IReadOnlyList<ScratchpadFolder> Folders { get; init; } = [];

    public static ScratchpadDocument Empty() => new(1, Array.AsReadOnly(new[] { new ScratchpadNote(1, "Note 1", "") }));

    [System.Text.Json.Serialization.JsonIgnore]
    public ScratchpadNote Selected => Current(ScratchpadSurface.Widget);

    public ScratchpadNote Current(ScratchpadSurface surface) =>
        Notes.Single(n => n.Id == CurrentId(surface));

    public long CurrentId(ScratchpadSurface surface) => surface switch
    {
        ScratchpadSurface.Widget => SelectedId,
        ScratchpadSurface.Settings => SettingsSelectedId,
        ScratchpadSurface.Notes => NotesSelectedId,
        _ => throw new ArgumentOutOfRangeException(nameof(surface))
    };

    public void Validate()
    {
        if (Notes is null || Notes.Count is < 1 or > MaximumNotes || Deleted is null || Deleted.Count > MaximumDeleted ||
            Folders is null || Folders.Count > MaximumFolders ||
            Notes.Concat(Deleted).Any(n => n is null || n.Id <= 0 || string.IsNullOrWhiteSpace(n.Name) ||
                n.Name.Length > MaximumNameLength || n.Text is null || n.Folder < 0) ||
            Folders.Any(f => f is null || f.Id <= 0 || string.IsNullOrWhiteSpace(f.Name) || f.Name.Length > MaximumNameLength) ||
            Folders.Select(f => f.Id).Distinct().Count() != Folders.Count ||
            Notes.Any(n => n.Folder != 0 && !Folders.Any(f => f.Id == n.Folder)) ||
            Notes.Concat(Deleted).Select(n => n.Id).Distinct().Count() != Notes.Count + Deleted.Count ||
            !Notes.Any(n => n.Id == SelectedId) || !Notes.Any(n => n.Id == SettingsSelectedId) ||
            !Notes.Any(n => n.Id == NotesSelectedId) || LastIssuedId < 0)
            throw new InvalidDataException("Invalid notes document");
    }

    public ScratchpadDocument Edit(string text) => Edit(SelectedId, text);

    public ScratchpadDocument Edit(long id, string text)
    {
        var note = Notes.FirstOrDefault(n => n.Id == id);
        return note is null || note.Text == text ? this : Replace(note with { Text = text });
    }

    public ScratchpadDocument Rename(string name) => Rename(SelectedId, name);

    public ScratchpadDocument Rename(long id, string name)
    {
        var note = Notes.FirstOrDefault(n => n.Id == id);
        var trimmed = name.Trim();
        if (note is null || trimmed.Length == 0 || note.Name == trimmed)
            return this;
        if (trimmed.Length > MaximumNameLength)
            throw new ArgumentOutOfRangeException(nameof(name));
        return Replace(note with { Name = trimmed });
    }

    public ScratchpadDocument Select(long id) => Notes.Any(n => n.Id == id)
        ? Select(ScratchpadSurface.Widget, id) : throw new ArgumentOutOfRangeException(nameof(id));

    public ScratchpadDocument Select(ScratchpadSurface surface, long id)
    {
        if (CurrentId(surface) == id || !Notes.Any(n => n.Id == id))
            return this;
        return surface switch
        {
            ScratchpadSurface.Widget => this with { SelectedId = id },
            ScratchpadSurface.Settings => this with { SettingsSelectedId = id },
            _ => this with { NotesSelectedId = id },
        };
    }

    public ScratchpadDocument Add() => Add(ScratchpadSurface.Widget);

    public ScratchpadDocument Add(ScratchpadSurface surface) => Add(surface, 0, "");

    /// <summary>A new note in <paramref name="folder"/> (0 for none), selected in <paramref name="surface"/>; unchanged at the limit.</summary>
    public ScratchpadDocument Add(ScratchpadSurface surface, long folder, string text)
    {
        if (Notes.Count >= MaximumNotes)
            return this;
        if (folder != 0 && !Folders.Any(f => f.Id == folder))
            folder = 0;
        var id = checked(HighestId() + 1);
        var added = this with
        {
            LastIssuedId = id,
            Notes = Array.AsReadOnly(Notes.Append(new ScratchpadNote(id, FreeName(), text) { Folder = folder }).ToArray())
        };
        return added.Select(surface, id);
    }

    /// <summary>A copy of a live note after it, selected in <paramref name="surface"/>; unchanged at the limit.</summary>
    public ScratchpadDocument Duplicate(ScratchpadSurface surface, long id)
    {
        var index = IndexOf(id);
        if (index < 0 || Notes.Count >= MaximumNotes)
            return this;
        var source = Notes[index];
        var copyId = checked(HighestId() + 1);
        var copy = new ScratchpadNote(copyId, FreeName(), source.Text) { Folder = source.Folder };
        var notes = Notes.ToList();
        notes.Insert(index + 1, copy);
        return (this with { LastIssuedId = copyId, Notes = notes.AsReadOnly() }).Select(surface, copyId);
    }

    public ScratchpadDocument DeleteSelected() => Delete(SelectedId);

    /// <summary>
    /// Moves a live note to Recently deleted (a blank one just goes). The last live note leaves a new blank one in its place; a full
    /// Recently deleted drops its oldest.
    /// </summary>
    public ScratchpadDocument Delete(long id)
    {
        var index = IndexOf(id);
        if (index < 0)
            return this;
        var note = Notes[index];
        var highestId = HighestId();
        bool blank = string.IsNullOrWhiteSpace(note.Text);
        if (!blank && Deleted.Count >= MaximumDeleted)
            return this;
        var deleted = blank ? Deleted : Array.AsReadOnly(Deleted.Append(note with { DeletedAt = null, Pinned = false }).ToArray());
        if (Notes.Count == 1)
        {
            var replacement = checked(highestId + 1);
            return this with
            {
                SelectedId = replacement,
                SettingsSelectedId = replacement,
                NotesSelectedId = replacement,
                LastIssuedId = replacement,
                Notes = Array.AsReadOnly(new[] { new ScratchpadNote(replacement, "Note 1", "") }),
                Deleted = deleted,
            };
        }
        var remaining = Notes.Where(n => n.Id != id).ToArray();
        var neighbor = remaining[Math.Min(index, remaining.Length - 1)].Id;
        return this with
        {
            SelectedId = SelectedId == id ? neighbor : SelectedId,
            SettingsSelectedId = SettingsSelectedId == id ? neighbor : SettingsSelectedId,
            NotesSelectedId = NotesSelectedId == id ? neighbor : NotesSelectedId,
            LastIssuedId = highestId,
            Notes = Array.AsReadOnly(remaining),
            Deleted = deleted,
        };
    }

    /// <summary>Back from Recently deleted, at the end, in its folder if that's still there; unchanged at the limit.</summary>
    public ScratchpadDocument Restore(long id)
    {
        var note = Deleted.FirstOrDefault(n => n.Id == id);
        if (note is null || Notes.Count >= MaximumNotes)
            return this;
        var restored = note with
        {
            DeletedAt = null,
            Folder = Folders.Any(f => f.Id == note.Folder) ? note.Folder : 0,
        };
        return this with
        {
            Notes = Array.AsReadOnly(Notes.Append(restored).ToArray()),
            Deleted = Array.AsReadOnly(Deleted.Where(n => n.Id != id).ToArray()),
        };
    }

    public ScratchpadDocument EmptyDeleted() => Deleted.Count == 0 ? this : this with { Deleted = [], LastIssuedId = HighestId() };

    /// <summary>Removes only these notes from Recently deleted: the ones Empty asked about, not any deleted since.</summary>
    public ScratchpadDocument EmptyDeleted(IReadOnlyCollection<long> ids)
    {
        if (!Deleted.Any(n => ids.Contains(n.Id)))
            return this;
        return this with { Deleted = Array.AsReadOnly(Deleted.Where(n => !ids.Contains(n.Id)).ToArray()), LastIssuedId = HighestId() };
    }

    /// <summary>Whether Restore has room: false at <see cref="MaximumNotes"/> live notes.</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool CanRestore => Notes.Count < MaximumNotes;

    public ScratchpadDocument Pin(long id, bool pinned)
    {
        var note = Notes.FirstOrDefault(n => n.Id == id);
        return note is null || note.Pinned == pinned ? this : Replace(note with { Pinned = pinned });
    }

    /// <summary>Into a folder (0 for none).</summary>
    public ScratchpadDocument Move(long id, long folder)
    {
        var note = Notes.FirstOrDefault(n => n.Id == id);
        if (note is null || note.Folder == folder || (folder != 0 && !Folders.Any(f => f.Id == folder)))
            return this;
        return Replace(note with { Folder = folder });
    }

    /// <summary>A new folder named "New Folder" (numbered when that's taken), last; unchanged at the limit.</summary>
    public ScratchpadDocument AddFolder(out long id)
    {
        id = 0;
        if (Folders.Count >= MaximumFolders)
            return this;
        id = checked(HighestId() + 1);
        var name = "New Folder";
        for (int n = 2; Folders.Any(f => f.Name == name); n++)
            name = $"New Folder {n}";
        return this with { LastIssuedId = id, Folders = Array.AsReadOnly(Folders.Append(new ScratchpadFolder(id, name)).ToArray()) };
    }

    public ScratchpadDocument RenameFolder(long id, string name)
    {
        var folder = Folders.FirstOrDefault(f => f.Id == id);
        var trimmed = name.Trim();
        if (folder is null || trimmed.Length == 0 || folder.Name == trimmed)
            return this;
        if (trimmed.Length > MaximumNameLength)
            throw new ArgumentOutOfRangeException(nameof(name));
        return this with { Folders = Array.AsReadOnly(Folders.Select(f => f.Id == id ? f with { Name = trimmed } : f).ToArray()) };
    }

    /// <summary>
    /// Removes a folder; its notes go to Recently deleted. All or nothing: when they don't all fit there, the folder and every note in it
    /// stay as they are (the same document).
    /// </summary>
    public ScratchpadDocument DeleteFolder(long id)
    {
        if (!Folders.Any(f => f.Id == id))
            return this;
        int moving = Notes.Count(n => n.Folder == id && !string.IsNullOrWhiteSpace(n.Text));
        if (Deleted.Count + moving > MaximumDeleted)
            return this;
        var document = this;
        foreach (var note in Notes.Where(n => n.Folder == id))
            document = document.Delete(note.Id);
        return document with
        {
            LastIssuedId = document.HighestId(),
            Folders = Array.AsReadOnly(document.Folders.Where(f => f.Id != id).ToArray()),
        };
    }

    /// <summary>
    /// After a load: notes deleted more than <see cref="KeepDeleted"/> ago go, and notes from before Notes get today's times. The same
    /// document when nothing changed.
    /// </summary>
    public ScratchpadDocument Loaded(DateTimeOffset now)
    {
        bool expired = Deleted.Any(n => n.DeletedAt is { } at && now - at > KeepDeleted);
        bool untimed = Notes.Concat(Deleted).Any(n => n.Created is null || n.Modified is null) || Deleted.Any(n => n.DeletedAt is null);
        if (!expired && !untimed)
            return this;
        ScratchpadNote Timed(ScratchpadNote n) => n.Created is null || n.Modified is null
            ? n with { Created = n.Created ?? n.Modified ?? now, Modified = n.Modified ?? now }
            : n;
        return this with
        {
            LastIssuedId = HighestId(),
            Notes = Array.AsReadOnly(Notes.Select(Timed).ToArray()),
            Deleted = Array.AsReadOnly(Deleted
                .Where(n => n.DeletedAt is not { } at || now - at <= KeepDeleted)
                .Select(n => Timed(n) with { DeletedAt = n.DeletedAt ?? now }).ToArray()),
        };
    }

    /// <summary>
    /// Times what changed from <paramref name="previous"/>: a new note is created and modified now, a note whose text changed is
    /// modified now, and a note that just went to Recently deleted is deleted now. The same document when nothing needs it.
    /// </summary>
    public ScratchpadDocument Stamp(ScratchpadDocument previous, DateTimeOffset now)
    {
        Dictionary<long, ScratchpadNote>? before = null;
        ScratchpadNote[]? notes = null;
        for (int i = 0; i < Notes.Count; i++)
        {
            var note = Notes[i];
            if (i < previous.Notes.Count && ReferenceEquals(previous.Notes[i], note))
                continue;
            before ??= previous.Notes.ToDictionary(n => n.Id);
            ScratchpadNote stamped = note;
            if (!before.TryGetValue(note.Id, out var old))
                stamped = note with { Created = note.Created ?? now, Modified = now };
            else if (old.Text != note.Text)
                stamped = note with { Created = note.Created ?? now, Modified = now };
            if (!ReferenceEquals(stamped, note))
                (notes ??= [.. Notes])[i] = stamped;
        }
        ScratchpadNote[]? deleted = null;
        for (int i = 0; i < Deleted.Count; i++)
        {
            if (Deleted[i].DeletedAt is null)
                (deleted ??= [.. Deleted])[i] = Deleted[i] with { DeletedAt = now };
        }
        if (notes is null && deleted is null)
            return this;
        return this with
        {
            Notes = notes is null ? Notes : Array.AsReadOnly(notes),
            Deleted = deleted is null ? Deleted : Array.AsReadOnly(deleted),
        };
    }

    private int IndexOf(long id)
    {
        for (int i = 0; i < Notes.Count; i++)
        {
            if (Notes[i].Id == id)
                return i;
        }
        return -1;
    }

    private string FreeName()
    {
        var names = Notes.Select(n => n.Name).ToHashSet();
        var number = Notes.Count + 1;
        while (names.Contains($"Note {number}"))
            number++;
        return $"Note {number}";
    }

    private long HighestId() => Math.Max(LastIssuedId, Math.Max(
        Notes.Concat(Deleted).Max(n => n.Id), Folders.Count == 0 ? 0 : Folders.Max(f => f.Id)));

    private ScratchpadDocument Replace(ScratchpadNote note) =>
        this with { Notes = Array.AsReadOnly(Notes.Select(n => n.Id == note.Id ? note : n).ToArray()) };
}
