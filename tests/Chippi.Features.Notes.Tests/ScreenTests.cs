// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Windows;
using Chippi.Clipboard.Tests;
using Chippi.Features.Notes.Engine;
using Chippi.Features.Notes.Views;
using Chippi.Features.Scratchpad;
using Chippi.Island.Tests;

namespace Chippi.Features.Notes.Tests;

/// <summary>
/// The window's view laid out offscreen over fixture notes like the mock's: every state as a shot with <c>CHIPPI_ISLAND_SHOTS</c>
/// (<c>notes-*.png</c>, light with <c>CHIPPI_SHOTS_THEME=light</c>), and with <c>CHIPPI_NOTES_TIMINGS</c> the times to open with 500
/// notes, switch notes and type into a long note. Nothing shows; nothing touches Travis's notes.
/// </summary>
public sealed class ScreenTests
{
    private static readonly string? Shots = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is { Length: > 0 } s ? s : null;
    private static readonly string? Timings = Environment.GetEnvironmentVariable("CHIPPI_NOTES_TIMINGS") is { Length: > 0 } t ? t : null;

    /// <summary>The mock's notes, folders and Recently deleted, timed around noon on 2026-12-04.</summary>
    internal static ScratchpadDocument MockDocument(DateTimeOffset now)
    {
        var d = ScratchpadDocument.Empty().Edit(EditorTests.MockNote);
        d = d.AddFolder(out var work).RenameFolder(work, "Work").AddFolder(out var home).RenameFolder(home, "Home").AddFolder(out var ideas).RenameFolder(ideas, "Ideas");
        var notes = new (string Text, long Folder, double DaysAgo, bool Pinned)[]
        {
            ("Groceries\n- [ ] Oat milk\n- [ ] Coffee\n- [ ] Limes", home, 0.12, true),
            ("Router settings\nAdmin page at 192.168.1.1. Guest network off.", home, 3, false),
            ("Fantasy lineup\nBench the Thursday starter", 0, 4, false),
            ("Gift ideas\nHeadphones for Sam", ideas, 5, true),
            ("Taxes 2026\nMileage log in Documents. Admin fee receipt.", work, 6.5, false),
            ("Book list\nThe Overstory, Piranesi", ideas, 15, false),
            ("Travel: Denver\nFlight Fri 7:40", work, 22, true),
        };
        foreach (var n in notes)
            d = d.Add(ScratchpadSurface.Notes, n.Folder, n.Text);
        foreach (var gone in new[] { "Old wifi password\nRouter admin moved to the new password.", "Meeting 11/30\nAgenda", "Shopping\nBatteries", "Draft email\nHi" })
        {
            d = d.Add(ScratchpadSurface.Notes, 0, gone);
            d = d.Delete(d.NotesSelectedId);
        }
        var days = new Dictionary<long, double> { [1] = 0.02 };
        int i = 0;
        foreach (var note in d.Notes.Skip(1))
            days[note.Id] = notes[i++].DaysAgo;
        var deletedDays = new[] { 2.0, 4, 8, 14 };
        return d with
        {
            NotesSelectedId = 1,
            Notes = d.Notes.Select((n, k) => n with
            {
                Created = now.AddDays(-days[n.Id]), Modified = now.AddDays(-days[n.Id]),
                Pinned = k > 0 && notes[k - 1].Pinned,
            }).ToArray(),
            Deleted = d.Deleted.Select((n, k) => n with { Created = now.AddDays(-deletedDays[k] - 1), Modified = now.AddDays(-deletedDays[k] - 1), DeletedAt = now.AddDays(-deletedDays[k]) }).ToArray(),
        };
    }

    private sealed class Rig : IAsyncDisposable
    {
        public required ModelTests.MemoryStore Store { get; init; }
        public required ScratchpadSession Session { get; init; }
        public required NotesView View { get; init; }
        public required ManualTime Time { get; init; }

        public void Lay(double width = 1300, double height = 800)
        {
            for (int i = 0; i < 2; i++)
            {
                View.Measure(new Size(width, height));
                View.Arrange(new Rect(0, 0, width, height));
                View.UpdateLayout();
            }
            View.Editor.TextArea.TextView.EnsureVisualLines();
        }

        public void Settle(Task task)
        {
            WpfTestThread.Wait(task);
            View.Redraw();
            Lay();
        }

        public ValueTask DisposeAsync() => Session.DisposeAsync();
    }

    private static Rig Open(ScratchpadDocument? document = null)
    {
        bool light = WpfTestThread.ShotsTheme == "Light";
        var time = ModelTests.Noon();
        var store = new ModelTests.MemoryStore(document ?? MockDocument(time.GetUtcNow()));
        var session = new ScratchpadSession(() => store, time);
        WpfTestThread.Wait(session.LoadAsync());
        var view = new NotesView(new NotesModel(session, time), NotesPalette.For(light), 210, 300);
        var rig = new Rig { Store = store, Session = session, View = view, Time = time };
        rig.Lay();
        return rig;
    }

    private static void Shoot(Rig rig, string board)
    {
        if (Shots is null)
            return;
        Directory.CreateDirectory(Shots);
        rig.Lay();
        EditorTests.Save(rig.View, Path.Combine(Shots, $"notes-{board}-{(WpfTestThread.ShotsTheme == "Light" ? "light" : "dark")}.png"));
    }

    [Fact]
    public void Every_state_lays_out_and_shoots() => WpfTestThread.Run(() =>
    {
        var rig = Open();
        try
        {
            Assert.Equal("All notes", rig.View.Model.Heading().Name);
            Shoot(rig, "open");

            rig.View.ShowStyles();
            Assert.True(rig.View.OverlayShown);
            Shoot(rig, "aa");
            rig.View.HideOverlay();

            // Where a right-click on the row puts it: the row of a note in the middle pane, not the editor.
            var target = rig.Session.State.Document!.Notes[3].Id;
            rig.Settle(rig.View.Model.Select(target)); // a right-click selects its note, as NotesList does
            var at = rig.View.RowPoint(target);
            Assert.NotNull(at);
            Assert.InRange(at!.Value.X, 210, 510);
            rig.View.ShowNoteMenu(target, at.Value);
            Shoot(rig, "rc");
            rig.View.HideOverlay();

            rig.View.Find("admin");
            rig.Lay();
            Assert.Equal(("Search", 2), rig.View.Model.Heading());
            Assert.Equal("admin", rig.View.Editor.Highlight);
            Shoot(rig, "find");
            rig.View.Find("");

            rig.View.Go(Place.Deleted);
            rig.Lay();
            Assert.True(rig.View.Editor.IsReadOnly);
            Shoot(rig, "del");
            rig.View.AskEmpty();
            Assert.NotNull(rig.View.AskConfirm);
            Shoot(rig, "emp");
            rig.View.HideOverlay();

            rig.View.Go(Place.All);
            rig.Store.FailWrite = true;
            rig.View.Editor.CaretOffset = rig.View.Editor.Document.TextLength;
            rig.View.Editor.TextArea.PerformTextInput("!");
            rig.Settle(rig.Session.FlushAsync());
            Assert.True(rig.View.Model.SaveFailed);
            Shoot(rig, "fail");
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    [Fact]
    public void Typing_in_the_window_edits_the_shared_note_and_another_views_edit_shows_here() => WpfTestThread.Run(() =>
    {
        var rig = Open();
        try
        {
            rig.View.Editor.CaretOffset = rig.View.Editor.Document.TextLength;
            rig.View.Editor.TextArea.PerformTextInput("\n- [ ] Ship Notes");
            Assert.EndsWith("- [ ] Ship Notes", rig.Session.State.Document!.Notes[0].Text);

            // The island types into the same note: the window takes the text.
            rig.Settle(rig.Session.EditAsync(1, "# Replaced from the island"));
            Assert.Equal("# Replaced from the island", rig.View.Editor.Text);
            Assert.Equal("Replaced from the island", ((NoteRow)rig.View.Model.Groups().SelectMany(g => g.Rows).First(r => r.Id == 1)).Title);
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    [Fact]
    public void Delete_needs_no_question_and_Empty_asks_with_Cancel_first() => WpfTestThread.Run(() =>
    {
        var rig = Open();
        try
        {
            int deleted = rig.Session.State.Document!.Deleted.Count;
            rig.View.DeleteSelected();
            rig.Settle(rig.Session.FlushAsync());
            Assert.Equal(deleted + 1, rig.Session.State.Document!.Deleted.Count);
            Assert.False(rig.View.OverlayShown);

            rig.View.Go(Place.Deleted);
            rig.View.AskEmpty();
            rig.View.HideOverlay(); // Cancel
            Assert.Equal(deleted + 1, rig.Session.State.Document!.Deleted.Count);
            rig.View.AskEmpty();
            rig.View.AskConfirm!.Press();
            rig.Settle(rig.Session.FlushAsync());
            Assert.Empty(rig.Store.Saved.Deleted);
            Assert.False(rig.View.OverlayShown);
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    /// <summary>Opening with 500 notes, switching notes and a keystroke in a long note (<c>CHIPPI_NOTES_TIMINGS</c>).</summary>
    [Fact]
    public void Five_hundred_notes_open_and_switch_quickly() => WpfTestThread.Run(() =>
    {
        var time = ModelTests.Noon();
        var now = time.GetUtcNow();
        var body = string.Concat(Enumerable.Repeat("- [ ] Buy oat milk and **coffee** beans\n", 60))[..2048];
        var d = ScratchpadDocument.Empty().Edit("# First\n" + body);
        while (d.Notes.Count < ScratchpadDocument.MaximumNotes)
            d = d.Add(ScratchpadSurface.Notes, 0, $"# Note {d.Notes.Count}\n{body}");
        d = d with { Notes = d.Notes.Select((n, i) => n with { Created = now.AddHours(-i * 3), Modified = now.AddHours(-i * 3) }).ToArray() };
        var long_ = string.Concat(Enumerable.Repeat("A line of a long note with **bold** and `code` in it.\n", 2000));
        d = d.Edit(1, long_);

        var clock = Stopwatch.StartNew();
        var rig = Open(d);
        double open = clock.Elapsed.TotalMilliseconds;
        try
        {
            var ids = rig.Session.State.Document!.Notes.Select(n => n.Id).Skip(1).Take(10).ToArray();
            var switches = new List<double>();
            foreach (var id in ids)
            {
                clock.Restart();
                rig.Settle(rig.View.Model.Select(id));
                switches.Add(clock.Elapsed.TotalMilliseconds);
            }
            rig.Settle(rig.View.Model.Select(1));
            var keys = new List<double>();
            rig.View.Editor.CaretOffset = 1000;
            for (int i = 0; i < 20; i++)
            {
                clock.Restart();
                rig.View.Editor.TextArea.PerformTextInput("x");
                rig.View.Redraw();
                rig.Lay();
                keys.Add(clock.Elapsed.TotalMilliseconds);
            }
            switches.Sort();
            keys.Sort();
            if (Timings is not null)
                File.AppendAllText(Timings, $"open with 500 notes: {open:0} ms; switch notes: median {switches[switches.Count / 2]:0.0} ms, max {switches[^1]:0.0} ms; keystroke in a 2,000-line note: median {keys[keys.Count / 2]:0.0} ms, max {keys[^1]:0.0} ms{Environment.NewLine}");
            Assert.InRange(switches[switches.Count / 2], 0, 1000);
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    [Fact]
    public void Empty_deletes_only_the_notes_its_question_counted() => WpfTestThread.Run(() =>
    {
        var rig = Open();
        try
        {
            rig.View.Go(Place.Deleted);
            int counted = rig.Session.State.Document!.Deleted.Count;
            rig.View.AskEmpty();
            // The island deletes note B while "Delete N notes?" is open.
            long b = rig.Session.State.Document!.Notes.Last().Id;
            WpfTestThread.Wait(rig.Session.ChangeAsync(d => d.Delete(b)));
            Assert.Equal(counted + 1, rig.Session.State.Document!.Deleted.Count);
            rig.View.AskConfirm!.Press();
            rig.Settle(rig.Session.FlushAsync());
            var left = Assert.Single(rig.Store.Saved.Deleted);
            Assert.Equal(b, left.Id);
            rig.Settle(rig.View.Model.Restore(b));
            Assert.Contains(rig.Store.Saved.Notes, n => n.Id == b);
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    [Fact]
    public void A_failed_write_after_a_folder_rename_or_with_no_note_left_shows_Save_failed_until_Retry() => WpfTestThread.Run(() =>
    {
        var rig = Open();
        try
        {
            var doc = rig.Session.State.Document!;
            var ideas = doc.Folders.Single(f => f.Name == "Ideas").Id;
            rig.Store.FailWrite = true;
            rig.Settle(rig.View.Model.RenameFolder(ideas, "Someday"));
            Assert.True(rig.View.Model.SaveFailed);
            Assert.True(rig.View.SaveFailedShown);
            rig.Store.FailWrite = false;
            rig.Settle(rig.View.Model.Retry());
            Assert.False(rig.View.SaveFailedShown);
            Assert.Equal("Someday", rig.Store.Saved.Folders.Single(f => f.Id == ideas).Name);

            // Deleting every note in a folder leaves none selected; a failed write still shows.
            rig.View.Go(Place.In(ideas));
            rig.Store.FailWrite = true;
            foreach (var note in rig.Session.State.Document!.Notes.Where(n => n.Folder == ideas).ToArray())
                rig.Settle(rig.View.Model.Delete(note.Id));
            Assert.Null(rig.View.Model.Selected);
            Assert.True(rig.View.SaveFailedShown);
            rig.Store.FailWrite = false;
            rig.Settle(rig.View.Model.Retry());
            Assert.False(rig.View.SaveFailedShown);
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    [Fact]
    public void Restore_is_off_at_500_live_notes_and_on_again_once_there_is_room() => WpfTestThread.Run(() =>
    {
        var time = ModelTests.Noon();
        var d = ScratchpadDocument.Empty().Edit("Gone soon").Add(ScratchpadSurface.Notes, 0, "Second");
        d = d.Delete(1);
        while (d.Notes.Count < ScratchpadDocument.MaximumNotes)
            d = d.Add(ScratchpadSurface.Notes, 0, $"Note {d.Notes.Count}");
        var rig = Open(d.Loaded(time.GetUtcNow()));
        try
        {
            rig.View.Go(Place.Deleted);
            rig.Lay();
            Assert.False(rig.View.RestoreButton!.IsEnabled);
            rig.View.ShowNoteMenu(1, new Point(300, 100));
            Assert.False(rig.View.MenuShown!.Single(r => r.Name == "Restore").Enabled);
            rig.View.HideOverlay();
            Assert.Single(rig.Session.State.Document!.Deleted); // still there

            WpfTestThread.Wait(rig.Session.ChangeAsync(x => x.Delete(x.Notes.Last().Id))); // a blank-ish note goes: room for one
            rig.View.Redraw();
            rig.Lay();
            Assert.True(rig.View.RestoreButton!.IsEnabled);
            rig.View.RestoreButton.Press();
            rig.Settle(rig.Session.FlushAsync());
            Assert.Contains(rig.Store.Saved.Notes, n => n.Id == 1 && n.Text == "Gone soon");
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    [Fact]
    public void A_right_click_selects_its_note_before_the_menu_opens() => WpfTestThread.Run(() =>
    {
        var rig = Open();
        try
        {
            var target = rig.Session.State.Document!.Notes[3].Id;
            Assert.NotEqual(target, rig.View.Model.Selected!.Id);
            var row = rig.View.RowOf(target)!;
            row.RaiseEvent(new System.Windows.Input.MouseButtonEventArgs(System.Windows.Input.Mouse.PrimaryDevice, 0, System.Windows.Input.MouseButton.Right)
                { RoutedEvent = UIElement.MouseRightButtonUpEvent });
            rig.Settle(rig.Session.FlushAsync());
            Assert.Equal(target, rig.View.Model.Selected!.Id);
            Assert.Contains(rig.View.MenuShown!, r => r.Name == "Delete");
            rig.View.MenuShown!.Single(r => r.Name == "Delete").Act();
            rig.Settle(rig.Session.FlushAsync());
            Assert.Contains(rig.Store.Saved.Deleted, n => n.Id == target);
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });

    [Fact]
    public void A_folder_whose_notes_dont_all_fit_in_Recently_deleted_stays_with_its_notes_and_says_Delete_failed() => WpfTestThread.Run(() =>
    {
        var time = ModelTests.Noon();
        var now = time.GetUtcNow();
        var d = ScratchpadDocument.Empty().Edit("Outside").AddFolder(out var trip);
        d = d.Add(ScratchpadSurface.Notes, trip, "Flights").Add(ScratchpadSurface.Notes, trip, "Hotel");
        // One free slot in Recently deleted, two notes in the folder.
        var full = Enumerable.Range(0, ScratchpadDocument.MaximumDeleted - 1)
            .Select(i => new ScratchpadNote(1000 + i, "Old", "Old") { Created = now, Modified = now, DeletedAt = now }).ToArray();
        d = (d with { Deleted = full }).Loaded(now);
        Assert.Same(d, d.DeleteFolder(trip));
        var rig = Open(d);
        try
        {
            WpfTestThread.Wait(rig.View.DeleteFolderAsync(trip));
            rig.Lay();
            var doc = rig.Session.State.Document!;
            Assert.Contains(doc.Folders, f => f.Id == trip);
            Assert.Equal(2, doc.Notes.Count(n => n.Folder == trip));
            Assert.Equal(ScratchpadDocument.MaximumDeleted - 1, doc.Deleted.Count);
            Assert.True(rig.View.Says("Delete failed"));
        }
        finally { WpfTestThread.Wait(rig.DisposeAsync().AsTask()); }
    });
}
