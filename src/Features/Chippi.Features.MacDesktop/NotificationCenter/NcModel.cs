// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Diagnostics;

namespace Chippi.Features.MacDesktop.NotificationCenter;

/// <summary>
/// Notification Center's notifications over a <see cref="INotificationSource"/>: the groups, which stacks are expanded, what's unread,
/// and clearing. Only the newest read lands; a failed read keeps what showed and is logged once until a read works again.
/// </summary>
public sealed class NcModel(INotificationSource source)
{
    private readonly HashSet<uint> _seen = [];
    private readonly HashSet<string> _expanded = new(StringComparer.OrdinalIgnoreCase);
    private IReadOnlyList<Note> _notes = [];
    private long _reads;
    private bool _readFailed;

    /// <summary>Null until the first read.</summary>
    public NcAccess? Access { get; private set; }

    public IReadOnlyList<Note> Notes => _notes;

    public IReadOnlyList<NoteGroup> Groups { get; private set; } = [];

    /// <summary>Notifications that came since the panel last showed them.</summary>
    public int Unread => _notes.Count(n => !_seen.Contains(n.Id));

    /// <summary>The groups, the access or the unread count changed.</summary>
    public event Action? Changed;

    public bool IsExpanded(string appId) => _expanded.Contains(appId);

    /// <summary>Reads Windows once. True when what shows changed.</summary>
    public async Task<bool> RefreshAsync(CancellationToken token = default)
    {
        long read = ++_reads;
        NcAccess access;
        IReadOnlyList<Note> notes;
        try
        {
            access = await source.AccessAsync();
            notes = access == NcAccess.Allowed ? await source.ReadAsync(token) : [];
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            if (!_readFailed)
                Log.Warn("Notification Center: reading Windows' notifications failed", ex);
            _readFailed = true;
            return false;
        }
        if (read != _reads)
            return false; // a newer read started
        _readFailed = false;
        // Whole notes, not ids: Windows updates a toast in place under its id (a new title or body), and the card shows the new text.
        bool same = Access == access && notes.Count == _notes.Count && notes.OrderBy(n => n.Id).SequenceEqual(_notes.OrderBy(n => n.Id));
        Access = access;
        if (same)
            return false;
        Set(notes);
        return true;
    }

    /// <summary>The panel shows them: nothing showing is unread now.</summary>
    public void MarkSeen()
    {
        int before = Unread;
        foreach (var note in _notes)
            _seen.Add(note.Id);
        if (before != 0)
            Changed?.Invoke();
    }

    /// <summary>A press on a stack: expands it, or Show less folds it.</summary>
    public void Toggle(string appId)
    {
        if (!_expanded.Remove(appId))
            _expanded.Add(appId);
        Changed?.Invoke();
    }

    /// <summary>× on a card: removed from Windows too. False when Windows refused; the card stays.</summary>
    public bool Clear(Note note) => Remove([note]) == 1;

    /// <summary>A group's Clear: that app's notifications. How many went.</summary>
    public int ClearGroup(string appId) => Remove([.. _notes.Where(n => string.Equals(n.AppId, appId, StringComparison.OrdinalIgnoreCase))]);

    /// <summary>Clear all, once confirmed. How many went.</summary>
    public int ClearAll() => Remove([.. _notes]);

    private int Remove(IReadOnlyList<Note> notes)
    {
        var gone = new HashSet<uint>();
        foreach (var note in notes)
        {
            bool removed;
            try { removed = source.Remove(note.Id); }
            catch (Exception ex)
            {
                Log.Warn("Notification Center: clearing a notification failed", ex);
                removed = false;
            }
            if (removed)
                gone.Add(note.Id);
        }
        if (gone.Count > 0)
            Set([.. _notes.Where(n => !gone.Contains(n.Id))]);
        return gone.Count;
    }

    private void Set(IReadOnlyList<Note> notes)
    {
        _notes = notes;
        Groups = NcRules.Group(notes);
        _seen.IntersectWith(notes.Select(n => n.Id));
        _expanded.RemoveWhere(app => !Groups.Any(g => g.IsStack && string.Equals(g.AppId, app, StringComparison.OrdinalIgnoreCase)));
        Changed?.Invoke();
    }
}
