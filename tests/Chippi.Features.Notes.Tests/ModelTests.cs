// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Clipboard.Tests;
using Chippi.Features.Notes.Engine;
using Chippi.Features.Scratchpad;

namespace Chippi.Features.Notes.Tests;

/// <summary>The window's model over a memory store and a held clock: places, groups, search, the actions and Save failed.</summary>
public sealed class ModelTests
{
    internal sealed class MemoryStore(ScratchpadDocument saved) : IScratchpadStore
    {
        public ScratchpadDocument Saved { get; private set; } = saved;
        public bool FailWrite { get; set; }
        public ScratchpadDocument Load() => Saved;
        public void Save(ScratchpadDocument document)
        {
            if (FailWrite)
                throw new IOException("Invented write failure");
            Saved = document;
        }
        public void Dispose() { }
    }

    // A clock at noon local time on 2026-12-04.
    internal static ManualTime Noon()
    {
        var time = new ManualTime();
        var noon = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeZoneInfo.Local.GetUtcOffset(new DateTime(2026, 12, 4, 12, 0, 0)));
        time.Advance(noon - DateTimeOffset.UnixEpoch);
        return time;
    }

    /// <summary>Fixture notes timed today, this week and in November, one pinned, one in a folder, one deleted.</summary>
    internal static ScratchpadDocument Fixture(DateTimeOffset now)
    {
        var d = ScratchpadDocument.Empty().Edit("# Groceries\nOat milk, coffee, limes").AddFolder(out var work).RenameFolder(work, "Work");
        d = d.Add(ScratchpadSurface.Notes, work, "Router settings\nAdmin page at 192.168.1.1")
            .Add(ScratchpadSurface.Notes, 0, "Taxes 2026\nAdmin fee receipt")
            .Add(ScratchpadSurface.Notes, 0, "Old wifi password\nRouter admin moved");
        d = d.Pin(1, true).Delete(5);
        DateTimeOffset At(long id) => id switch { 1 => now.AddHours(-1), 3 => now.AddDays(-3), 4 => now.AddDays(-20), _ => now.AddDays(-2) };
        return d with
        {
            NotesSelectedId = 1,
            Notes = d.Notes.Select(n => n with { Created = At(n.Id), Modified = At(n.Id) }).ToArray(),
            Deleted = d.Deleted.Select(n => n with { Created = At(n.Id), Modified = At(n.Id), DeletedAt = now.AddDays(-2) }).ToArray(),
        };
    }

    private static async Task<(NotesModel Model, MemoryStore Store, ScratchpadSession Session, ManualTime Time)> Open()
    {
        var time = Noon();
        var store = new MemoryStore(Fixture(time.GetUtcNow()));
        var session = new ScratchpadSession(() => store, time);
        await session.LoadAsync();
        return (new NotesModel(session, time), store, session, time);
    }

    [Fact]
    public async Task The_list_puts_pinned_on_top_then_today_this_week_and_months()
    {
        var (model, _, session, _) = await Open();
        await using var _s = session;
        var groups = model.Groups();
        Assert.Equal(["Pinned", "Previous 7 days", "November"], groups.Select(g => g.Name));
        Assert.Equal("Groceries", groups[0].Rows.Single().Title);
        Assert.Equal("Oat milk, coffee, limes", groups[0].Rows.Single().Preview);
        Assert.Equal(["Router settings", "Taxes 2026"], groups[1].Rows.Concat(groups[2].Rows).Select(r => r.Title));
        Assert.Equal(("All notes", 3), model.Heading());
        Assert.Equal(["All notes 3", "Pinned 1", "Work 1", "Recently deleted 1"], model.Sidebar().Select(r => $"{r.Name} {r.Count}"));
    }

    [Fact]
    public async Task Recently_deleted_shows_how_long_ago_and_selects_in_this_window_only()
    {
        var (model, _, session, _) = await Open();
        await using var _s = session;
        model.Go(Place.Deleted);
        var row = model.Groups().Single().Rows.Single();
        Assert.Equal(("Old wifi password", "Deleted 2 days ago"), (row.Title, row.Preview));
        Assert.True(model.SelectedIsDeleted);
        Assert.Equal("Deleted 2 days ago", model.NoteDate(model.Selected!));
        await model.Restore(row.Id);
        Assert.Empty(model.Groups());
        model.Go(Place.All);
        Assert.Equal(4, model.Heading().Count);
    }

    [Fact]
    public async Task Search_looks_across_every_note_and_shows_the_words_around_the_match()
    {
        var (model, _, session, _) = await Open();
        await using var _s = session;
        model.Go(Place.In(session.State.Document!.Folders[0].Id));
        model.Search("admin");
        var results = Assert.Single(model.Groups());
        Assert.Equal("Results", results.Name);
        Assert.Equal(["Router settings", "Taxes 2026"], results.Rows.Select(r => r.Title).Order());
        Assert.Contains(results.Rows, r => r.Preview == "Admin fee receipt");
        Assert.Equal(("Search", 2), model.Heading());
    }

    [Fact]
    public async Task New_note_lands_where_the_list_looks_and_Delete_moves_it_to_Recently_deleted()
    {
        var (model, store, session, _) = await Open();
        await using var _s = session;
        var work = session.State.Document!.Folders[0].Id;
        model.Go(Place.In(work));
        Assert.True(await model.New());
        var added = model.Selected!;
        Assert.Equal((work, ""), (added.Folder, added.Text));
        model.Go(Place.Pinned);
        await model.New();
        Assert.True(model.Selected!.Pinned);

        await model.Edit(added.Id, "Standup notes");
        await model.Delete(added.Id);
        await session.FlushAsync();
        Assert.Contains(store.Saved.Deleted, n => n.Id == added.Id);
        Assert.DoesNotContain(store.Saved.Notes, n => n.Id == added.Id);
    }

    [Fact]
    public async Task Save_failed_shows_in_the_window_that_was_typed_in_until_Retry_saves()
    {
        var (model, store, session, time) = await Open();
        await using var _s = session;
        var other = new NotesModel(session, time);
        store.FailWrite = true;
        await model.Edit(1, "# Groceries\nOat milk");
        time.Advance(ScratchpadSession.SaveDelay);
        await session.FlushAsync();
        Assert.True(model.SaveFailed);
        Assert.False(other.SaveFailed);
        Assert.Equal("# Groceries\nOat milk", session.State.Document!.Notes[0].Text); // the text stays
        store.FailWrite = false;
        Assert.True(await model.Retry());
        Assert.False(model.SaveFailed);
    }

    [Fact]
    public void Times_and_buckets_read_as_the_mock_does()
    {
        var now = new DateTimeOffset(2026, 12, 4, 12, 0, 0, TimeSpan.Zero).ToLocalTime();
        Assert.Equal("Today", NotesModel.Bucket(now.AddHours(-2), now));
        Assert.Equal("Previous 7 days", NotesModel.Bucket(now.AddDays(-6), now));
        Assert.Equal(now.AddDays(-20).ToString("MMMM"), NotesModel.Bucket(now.AddDays(-20), now));
        Assert.EndsWith("2025", NotesModel.Bucket(now.AddYears(-1), now));
        Assert.Equal(now.AddDays(-3).ToString("ddd"), NotesModel.Time(now.AddDays(-3), now));
    }
}
