// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Text;
using Chippi.Clipboard.Storage;
using Chippi.Clipboard.Tests;

namespace Chippi.Features.Scratchpad.Tests;

/// <summary>What Notes added to Scratchpad's store: folders, pins, times, Recently deleted and the 500-note limit. Temp stores and fixtures only.</summary>
public sealed class NotesStoreTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "chippi-notes-tests", Guid.NewGuid().ToString("N"));
    private string DatabasePath => Path.Combine(_directory, "notes.db");

    private sealed class TestProtector : IKeyProtector
    {
        public byte[] Protect(byte[] bytes) => bytes.Select(b => (byte)(b ^ 0x5A)).ToArray();
        public byte[] Unprotect(byte[] bytes) => Protect(bytes);
    }

    private sealed class MemoryStore(ScratchpadDocument saved) : IScratchpadStore
    {
        public ScratchpadDocument Saved { get; private set; } = saved;
        public int Writes { get; private set; }
        public ScratchpadDocument Load() => Saved;
        public void Save(ScratchpadDocument document) { Saved = document; Writes++; }
        public void Dispose() { }
    }

    public NotesStoreTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        if (Directory.Exists(_directory))
            Directory.Delete(_directory, recursive: true);
    }

    private static readonly DateTimeOffset Now = new(2026, 12, 4, 15, 0, 0, TimeSpan.Zero);

    [Fact]
    public void A_document_from_before_Notes_reads_with_defaults_and_gets_todays_times_once()
    {
        const string legacyJson = """
            {"SelectedId":8,"SettingsSelectedId":3,"Notes":[{"Id":3,"Name":"Draft","Text":"First body"},{"Id":8,"Name":"Plans","Text":"Other body"}]}
            """;
        using (var db = SealedDatabase.Open(DatabasePath, new TestProtector()))
        using (var command = db.Connection.CreateCommand())
        {
            command.CommandText = "CREATE TABLE scratchpad(id INTEGER PRIMARY KEY,payload BLOB); INSERT INTO scratchpad VALUES(1,$body)";
            command.Parameters.AddWithValue("$body", db.Seal(Encoding.UTF8.GetBytes(legacyJson), "scratchpad", 1));
            command.ExecuteNonQuery();
        }
        using var store = new ScratchpadStore(DatabasePath, new TestProtector());
        var old = store.Load();
        Assert.Empty(old.Folders);
        Assert.Empty(old.Deleted);
        Assert.Equal(8, old.NotesSelectedId);
        Assert.All(old.Notes, n => Assert.True(n is { Folder: 0, Pinned: false, Created: null, Modified: null, DeletedAt: null }));

        var loaded = old.Loaded(Now);
        Assert.All(loaded.Notes, n => Assert.Equal((Now, Now), (n.Created, n.Modified)));
        Assert.Same(loaded, loaded.Loaded(Now.AddDays(1)));
        store.Save(loaded);
        var again = store.Load();
        Assert.Equal(loaded.Notes.Select(n => (n.Id, n.Text, n.Created)), again.Notes.Select(n => (n.Id, n.Text, n.Created)));
    }

    [Fact]
    public void Folders_pins_and_times_survive_a_save_and_reload()
    {
        var document = ScratchpadDocument.Empty().Edit("Groceries").AddFolder(out var home).RenameFolder(home, "Home");
        document = document.Move(1, home).Pin(1, true).Add(ScratchpadSurface.Notes, home, "Plan the week").Stamp(document, Now);
        using (var store = new ScratchpadStore(DatabasePath, new TestProtector()))
        {
            store.Load();
            store.Save(document);
        }
        using var reopened = new ScratchpadStore(DatabasePath, new TestProtector());
        var read = reopened.Load();
        Assert.Equal("Home", Assert.Single(read.Folders).Name);
        Assert.True(read.Notes[0].Pinned);
        Assert.All(read.Notes, n => Assert.Equal(home, n.Folder));
        Assert.Equal(read.Notes[1].Id, read.NotesSelectedId);
        Assert.Equal(1, read.SelectedId);
        Assert.Equal(Now, read.Notes[1].Created);
    }

    [Fact]
    public void Delete_moves_to_Recently_deleted_and_Restore_brings_it_back_into_its_folder()
    {
        var document = ScratchpadDocument.Empty().Edit("Keep me").AddFolder(out var work);
        document = document.Move(1, work).Pin(1, true).Add(ScratchpadSurface.Notes, 0, "Second");
        var deleted = document.Delete(1).Stamp(document, Now);
        var gone = Assert.Single(deleted.Deleted);
        Assert.Equal((1L, Now, false), (gone.Id, gone.DeletedAt!.Value, gone.Pinned));
        Assert.DoesNotContain(deleted.Notes, n => n.Id == 1);
        deleted.Validate();

        var restored = deleted.Restore(1);
        Assert.Empty(restored.Deleted);
        var back = restored.Notes.Single(n => n.Id == 1);
        Assert.Equal((work, (DateTimeOffset?)null, "Keep me"), (back.Folder, back.DeletedAt, back.Text));

        var folderGone = deleted.DeleteFolder(work).Restore(1);
        Assert.Equal(0, folderGone.Notes.Single(n => n.Id == 1).Folder);
    }

    [Fact]
    public void A_blank_note_just_goes_and_the_last_note_leaves_a_new_one_in_every_view()
    {
        var document = ScratchpadDocument.Empty().Add(ScratchpadSurface.Notes);
        Assert.Empty(document.Delete(2).Deleted);

        var only = ScratchpadDocument.Empty().Edit("Last words").Delete(1);
        var fresh = Assert.Single(only.Notes);
        Assert.Equal(1, Assert.Single(only.Deleted).Id);
        Assert.Equal((fresh.Id, fresh.Id, fresh.Id), (only.SelectedId, only.SettingsSelectedId, only.NotesSelectedId));
        Assert.NotEqual(1, fresh.Id);
        only.Validate();
    }

    [Fact]
    public void Ids_stay_unique_across_live_deleted_and_folders_after_Empty()
    {
        var document = ScratchpadDocument.Empty().Edit("A").Add(ScratchpadSurface.Notes, 0, "B").Delete(2).EmptyDeleted();
        document = document.Add(ScratchpadSurface.Notes).AddFolder(out var folder);
        Assert.Equal(new long[] { 1, 3 }, document.Notes.Select(n => n.Id));
        Assert.Equal(4, folder);
    }

    [Fact]
    public void Notes_deleted_more_than_30_days_ago_are_purged_on_load()
    {
        var document = ScratchpadDocument.Empty().Edit("Live").Add(ScratchpadSurface.Notes, 0, "Old").Add(ScratchpadSurface.Notes, 0, "Recent");
        document = document.Delete(2).Stamp(document, Now.AddDays(-31)).Loaded(Now.AddDays(-31));
        var withRecent = document.Delete(3).Stamp(document, Now.AddDays(-29));
        var purged = withRecent.Loaded(Now);
        Assert.Equal(3, Assert.Single(purged.Deleted).Id);
        Assert.Same(purged, purged.Loaded(Now));
    }

    [Fact]
    public async Task The_session_stamps_edits_and_saves_a_purge_on_load()
    {
        var time = new ManualTime();
        time.Advance(TimeSpan.FromDays(40));
        var start = ScratchpadDocument.Empty().Edit("Live").Add(ScratchpadSurface.Notes, 0, "Old");
        var stored = start.Delete(2).Stamp(start, DateTimeOffset.UnixEpoch).Loaded(DateTimeOffset.UnixEpoch);
        var store = new MemoryStore(stored);
        await using var session = new ScratchpadSession(() => store, time);
        await session.LoadAsync();
        Assert.Empty(store.Saved.Deleted);
        Assert.Equal(1, store.Writes);

        time.Advance(TimeSpan.FromMinutes(5));
        await session.EditAsync(1, "Live, edited");
        await session.FlushAsync();
        var note = store.Saved.Notes.Single();
        Assert.Equal(time.GetUtcNow(), note.Modified);
        Assert.Equal(DateTimeOffset.UnixEpoch, note.Created);

        await session.ChangeAsync(d => d.Pin(1, true));
        Assert.Equal(time.GetUtcNow(), store.Saved.Notes.Single().Modified); // a pin isn't an edit
        time.Advance(TimeSpan.FromMinutes(1));
        await session.ChangeAsync(d => d.Pin(1, false));
        Assert.NotEqual(time.GetUtcNow(), store.Saved.Notes.Single().Modified);
    }

    [Fact]
    public void New_note_is_allowed_until_500_and_Restore_and_Duplicate_stop_there()
    {
        var document = ScratchpadDocument.Empty().Edit("Deleted soon").Add(ScratchpadSurface.Notes);
        document = document.Delete(1);
        while (document.Notes.Count < ScratchpadDocument.MaximumNotes)
            document = document.Add(ScratchpadSurface.Notes);
        document.Validate();
        Assert.Same(document, document.Add(ScratchpadSurface.Widget));
        Assert.Same(document, document.Duplicate(ScratchpadSurface.Notes, 2));
        Assert.Same(document, document.Restore(1));
        Assert.Contains(document.Delete(2).Restore(1).Notes, n => n.Id == 1);
    }

    [Fact]
    public void Recently_deleted_never_evicts_a_note_before_its_30_days_501_deletions_survive_a_reload()
    {
        var document = ScratchpadDocument.Empty().Edit("Stays");
        for (int i = 0; i < 501; i++)
        {
            var before = document;
            document = document.Add(ScratchpadSurface.Notes, 0, $"Deleted {i}");
            document = document.Delete(document.NotesSelectedId).Stamp(before, Now);
        }
        Assert.Equal(501, document.Deleted.Count);
        using (var store = new ScratchpadStore(DatabasePath, new TestProtector()))
        {
            store.Load();
            store.Save(document);
        }
        using var reopened = new ScratchpadStore(DatabasePath, new TestProtector());
        var read = reopened.Load().Loaded(Now.AddDays(29));
        Assert.Equal(501, read.Deleted.Count);
        Assert.Equal("Deleted 0", read.Deleted[0].Text);
        Assert.Empty(read.Loaded(Now.AddDays(31)).Deleted); // and they go once their 30 days are up
    }

    [Fact]
    public void Emptying_by_ids_keeps_a_note_deleted_after_the_question_opened()
    {
        var document = ScratchpadDocument.Empty().Edit("Live").Add(ScratchpadSurface.Notes, 0, "A").Add(ScratchpadSurface.Notes, 0, "B");
        document = document.Delete(2);
        var asked = document.Deleted.Select(n => n.Id).ToHashSet();
        document = document.Delete(3).EmptyDeleted(asked);
        Assert.Equal(3, Assert.Single(document.Deleted).Id);
        Assert.Contains(document.Restore(3).Notes, n => n.Id == 3);
    }

    [Fact]
    public void Duplicate_copies_the_text_and_folder_next_to_it_under_a_free_name()
    {
        var document = ScratchpadDocument.Empty().Edit("Agenda").AddFolder(out var work).Move(1, work).Add(ScratchpadSurface.Notes, 0, "Other");
        var copy = document.Duplicate(ScratchpadSurface.Notes, 1);
        Assert.Equal(new[] { "Agenda", "Agenda", "Other" }, copy.Notes.Select(n => n.Text));
        Assert.Equal(work, copy.Notes[1].Folder);
        Assert.Equal(copy.Notes[1].Id, copy.NotesSelectedId);
        Assert.Equal(3, copy.Notes.Select(n => n.Name).Distinct().Count());
    }

    [Fact]
    public void Deleting_a_folder_sends_its_notes_to_Recently_deleted()
    {
        var document = ScratchpadDocument.Empty().Edit("Outside").AddFolder(out var trip);
        document = document.Add(ScratchpadSurface.Notes, trip, "Flights").Add(ScratchpadSurface.Notes, trip, "Hotel");
        var after = document.DeleteFolder(trip);
        Assert.Empty(after.Folders);
        Assert.Equal(new[] { "Outside" }, after.Notes.Select(n => n.Text));
        Assert.Equal(new[] { "Flights", "Hotel" }, after.Deleted.Select(n => n.Text));
        after.Validate();
    }

    [Fact]
    public void A_note_in_a_missing_folder_or_a_duplicate_id_across_lists_is_refused()
    {
        var document = ScratchpadDocument.Empty().Edit("x");
        Assert.Throws<InvalidDataException>(() => (document with { Notes = [document.Notes[0] with { Folder = 9 }] }).Validate());
        Assert.Throws<InvalidDataException>(() => (document with { Deleted = [document.Notes[0]] }).Validate());
        Assert.Throws<InvalidDataException>(() => (document with { NotesSelectedId = 7 }).Validate());
    }

    [Fact]
    public async Task Scratchpad_and_Notes_share_one_session_and_the_last_to_let_go_saves_it()
    {
        var store = new MemoryStore(ScratchpadDocument.Empty().Loaded(DateTimeOffset.UnixEpoch));
        var sessions = new ScratchpadSessions();
        int opened = 0;
        IScratchpadStore Open() { opened++; return store; }
        var scratchpad = sessions.Acquire("notes.db", Open);
        var notes = sessions.Acquire("NOTES.DB", Open);
        Assert.Same(scratchpad.Session, notes.Session);
        await notes.Session.LoadAsync();
        await scratchpad.Session.LoadAsync();
        Assert.Equal(1, opened);

        await scratchpad.Session.EditAsync(1, "From the island");
        await scratchpad.DisposeAsync();
        await scratchpad.DisposeAsync();
        Assert.Equal("From the island", notes.Session.State.Document!.Notes[0].Text);
        await notes.Session.EditAsync(1, "From Notes");
        Assert.Equal(0, store.Writes);
        await notes.DisposeAsync();
        Assert.Equal("From Notes", store.Saved.Notes[0].Text);

        var next = sessions.Acquire("notes.db", Open);
        Assert.NotSame(notes.Session, next.Session);
        await next.DisposeAsync();
    }

    /// <summary>
    /// The brief's cost check: one save of 500 notes of 2 KB each into a temp store. <c>CHIPPI_NOTES_TIMINGS</c> names a report.
    /// </summary>
    [Fact]
    public void Saving_500_notes_of_2_KB_is_quick()
    {
        var body = string.Concat(Enumerable.Repeat("- [ ] Buy oat milk and **coffee** beans\n", 60))[..2048];
        var document = ScratchpadDocument.Empty().Edit(body);
        while (document.Notes.Count < ScratchpadDocument.MaximumNotes)
            document = document.Add(ScratchpadSurface.Notes, 0, body);
        document = document.Loaded(Now);
        using var store = new ScratchpadStore(DatabasePath, new TestProtector());
        store.Load();
        store.Save(document); // warm
        var times = new List<double>();
        for (int i = 0; i < 5; i++)
        {
            var edited = document.Edit(1 + i, body + i);
            var clock = Stopwatch.StartNew();
            store.Save(edited);
            times.Add(clock.Elapsed.TotalMilliseconds);
        }
        times.Sort();
        var load = Stopwatch.StartNew();
        Assert.Equal(ScratchpadDocument.MaximumNotes, store.Load().Notes.Count);
        var loadMs = load.Elapsed.TotalMilliseconds;
        if (Environment.GetEnvironmentVariable("CHIPPI_NOTES_TIMINGS") is { Length: > 0 } report)
            File.AppendAllText(report, $"save 500 x 2 KB: median {times[2]:0.0} ms, max {times[^1]:0.0} ms; load {loadMs:0.0} ms; file {new FileInfo(DatabasePath).Length / 1024} KB{Environment.NewLine}");
        Assert.InRange(times[2], 0, 2000);
    }
}
