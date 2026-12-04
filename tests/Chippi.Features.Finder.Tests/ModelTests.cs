// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Clipboard;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Shell;

namespace Chippi.Features.Finder.Tests;

/// <summary>A Finder window's state without the window, over the fixture PC: nothing is read from disk or changed.</summary>
public sealed class ModelTests
{
    [Fact]
    public async Task A_folder_opens_sorted_with_its_status_and_title()
    {
        var model = Fixture.Model();
        await model.OpenAsync(Fixture.Downloads);
        Assert.Equal(5000, model.Items.Count);
        Assert.True(model.Items.Take(24).All(i => i.IsFolder));
        Assert.Equal("Downloads", model.Title);
        Assert.Equal("5,000 items, 412 GB available", model.Status);
    }

    [Fact]
    public async Task Back_forward_and_up_keep_their_places()
    {
        var model = Fixture.Model();
        await model.OpenAsync(Fixture.Home);
        await model.OpenAsync(Fixture.Downloads);
        await model.BackAsync();
        Assert.Equal(Fixture.Home, model.Location);
        await model.ForwardAsync();
        Assert.Equal(Fixture.Downloads, model.Location);
        await model.UpAsync();
        Assert.Equal(Fixture.Home, model.Location);
        Assert.Equal([Fixture.Downloads], model.Selected.Select(s => s.Path)); // the folder it came from
    }

    [Fact]
    public async Task Clicks_select_one_add_and_range()
    {
        var model = Fixture.Model();
        await model.OpenAsync(Fixture.Downloads);
        model.Click(30, false, false);
        model.Click(33, false, true);
        Assert.Equal(4, model.Selected.Count);
        model.Click(40, true, false);
        Assert.Equal(5, model.Selected.Count);
        model.Click(40, true, false);
        Assert.Equal(4, model.Selected.Count);
        Assert.StartsWith("4 of 5,000 selected", model.Status);
        model.Move(10, shift: false);
        Assert.Equal(50, model.Focus);
        Assert.Single(model.Selected);
        model.SelectAll();
        Assert.Equal(5000, model.Selected.Count);
    }

    [Fact]
    public async Task Views_and_sort_are_saved_for_every_window()
    {
        var store = new Fixture.SettingsStore();
        var one = Fixture.Model(store);
        var two = Fixture.Model(store);
        await one.OpenAsync(Fixture.Downloads);
        await two.OpenAsync(Fixture.Home);
        one.SetView(ViewMode.List);
        two.AddFavorite(@"C:\"); // a drive: already in the sidebar, nothing added
        one.Sort(SortColumn.Size);
        Assert.Equal(ViewMode.List, store.Value.ViewOf(Fixture.Downloads));
        Assert.Equal(SortColumn.Size, store.Value.SortBy);
        one.Sort(SortColumn.Size);
        Assert.False(store.Value.SortAscending);
        Assert.Equal(ViewMode.List, two.Settings.ViewOf(Fixture.Downloads)); // the other window sees it
        Assert.True(one.Items.Take(24).All(i => i.IsFolder)); // folders stay first either way
    }

    [Fact]
    public async Task A_failed_change_says_so_in_the_status_line()
    {
        var ops = new Fixture.FakeOps { Answer = FileOpResult.Failed };
        var model = Fixture.Model(services: Fixture.Services(ops: ops));
        await model.OpenAsync(Fixture.Downloads);
        model.Click(30, false, false);
        await model.CompressAsync();
        Assert.Equal($"compress {model.Items[30].Path}", ops.Calls.Single());
        Assert.Equal("Compress failed", model.Status);
    }

    [Fact]
    public async Task A_new_folder_is_selected_and_renamed_in_place()
    {
        var ops = new Fixture.FakeOps { Made = Fixture.Downloads + @"\Projects" };
        var model = Fixture.Model(services: Fixture.Services(ops: ops));
        await model.OpenAsync(Fixture.Downloads);
        await model.NewFolderAsync();
        Assert.Equal($"new {Fixture.Downloads}", ops.Calls.Single());
        Assert.Equal(ops.Made, model.Renaming?.Path);
        await model.RenameAsync(model.Renaming!, "Work ");
        Assert.Equal($"rename {ops.Made} > Work", ops.Calls[^1]);
        Assert.Null(model.Renaming);
    }

    private static async Task<(FinderModel One, FinderModel Two, Fixture.FakeOps Ops, Fixture.FakeClipboard Clipboard, string Path)> Cut()
    {
        var ops = new Fixture.FakeOps();
        var clipboard = new Fixture.FakeClipboard();
        var services = Fixture.Services(ops: ops, clipboard: clipboard); // one Finder, two windows
        var one = Fixture.Model(services: services);
        var two = Fixture.Model(services: services);
        await one.OpenAsync(Fixture.Downloads);
        await two.OpenAsync(Fixture.Documents);
        one.Click(30, false, false);
        await one.CopyAsync(cut: true);
        return (one, two, ops, clipboard, one.Items[30].Path);
    }

    [Fact]
    public async Task A_cut_pastes_as_a_move_in_any_finder_window()
    {
        var (one, two, ops, clipboard, path) = await Cut();
        Assert.True(one.IsCut(one.Items[30]));
        await two.PasteAsync();
        Assert.Equal($"move {path} > {Fixture.Documents}", ops.Calls[^1]);
        Assert.False(one.IsCut(one.Items[30]));
        Assert.Equal(0, clipboard.Listening);
        Assert.True(clipboard.Content!.IsEmpty); // used up, as Explorer does
        int calls = ops.Calls.Count;
        await two.PasteAsync(); // a file saved at the old path since is never moved
        Assert.Equal(calls, ops.Calls.Count);
    }

    [Fact]
    public async Task A_copy_made_elsewhere_after_a_cut_pastes_as_a_copy()
    {
        var (one, _, ops, clipboard, path) = await Cut();
        clipboard.CopyElsewhere(ClipContent.FromFiles([path])); // Explorer copies the same file
        Assert.False(one.IsCut(one.Items[30]));
        await one.OpenAsync(Fixture.Documents);
        await one.PasteAsync();
        Assert.Equal($"copy {path} > {Fixture.Documents}", ops.Calls[^1]);
    }

    [Fact]
    public async Task A_copy_in_finder_after_a_cut_pastes_as_a_copy()
    {
        var (one, two, ops, _, path) = await Cut();
        await one.CopyAsync(cut: false);
        await two.PasteAsync();
        Assert.Equal($"copy {path} > {Fixture.Documents}", ops.Calls[^1]);
    }

    [Fact]
    public async Task The_same_file_copied_from_another_chippi_feature_pastes_as_a_copy()
    {
        var (_, two, ops, clipboard, path) = await Cut();
        Assert.True(clipboard.Content!.Cut);
        clipboard.WriteFromChippi(ClipContent.FromFiles([path])); // Shelf copies the same file: no listener hears it
        await two.PasteAsync();
        Assert.Equal($"copy {path} > {Fixture.Documents}", ops.Calls[^1]);
    }

    [Fact]
    public async Task A_cut_made_in_explorer_pastes_as_a_move()
    {
        var ops = new Fixture.FakeOps();
        var clipboard = new Fixture.FakeClipboard();
        var model = Fixture.Model(services: Fixture.Services(ops: ops, clipboard: clipboard));
        await model.OpenAsync(Fixture.Documents);
        clipboard.CopyElsewhere(ClipContent.FromFiles([@"C:\Users\Travis\Desktop\a.txt"]) with { Cut = true });
        await model.PasteAsync();
        Assert.Equal($@"move C:\Users\Travis\Desktop\a.txt > {Fixture.Documents}", ops.Calls.Single());
    }

    [Fact]
    public async Task An_older_move_finishing_leaves_a_newer_cut_alone()
    {
        var (one, two, ops, clipboard, first) = await Cut();
        ops.Hold = new TaskCompletionSource();
        var paste = two.PasteAsync(); // the Shell's conflict question is open for the first cut
        one.Click(31, false, false);
        await one.CopyAsync(cut: true); // meanwhile the first window cuts another file
        string second = one.Items[31].Path;
        ops.Hold.SetResult();
        await paste;
        Assert.Equal($"move {first} > {Fixture.Documents}", ops.Calls[0]);
        Assert.True(one.IsCut(one.Items[31])); // still dimmed
        Assert.Equal([second], clipboard.Content!.Files);
        ops.Hold = null;
        await two.PasteAsync();
        Assert.Equal($"move {second} > {Fixture.Documents}", ops.Calls[^1]);
    }

    [Fact]
    public async Task An_older_move_finishing_leaves_a_newer_cut_of_the_same_files()
    {
        var (one, two, ops, clipboard, path) = await Cut();
        ops.Hold = new TaskCompletionSource();
        var paste = two.PasteAsync();
        await one.CopyAsync(cut: true); // the same file, cut again: a newer copy
        ops.Hold.SetResult();
        await paste;
        Assert.True(clipboard.Content!.Cut);
        Assert.Equal([path], clipboard.Content.Files);
        ops.Hold = null;
        await two.PasteAsync();
        Assert.Equal([$"move {path} > {Fixture.Documents}", $"move {path} > {Fixture.Documents}"], ops.Calls);
    }

    [Fact]
    public async Task A_cut_whose_clear_was_busy_never_moves_again()
    {
        var (one, two, ops, clipboard, path) = await Cut();
        clipboard.BusyWrites = 1; // another app holds the clipboard as the move finishes
        await two.PasteAsync();
        Assert.True(clipboard.Content!.Cut); // still on the clipboard
        // A new file is saved at the old path; pasting again must not move it.
        await one.OpenAsync(Fixture.Home);
        await one.PasteAsync();
        Assert.Equal([$"move {path} > {Fixture.Documents}"], ops.Calls);
        Assert.True(clipboard.Content!.IsEmpty); // the clear was tried again, and took
        // A newer cut still moves.
        await one.OpenAsync(Fixture.Downloads);
        one.Click(30, false, false);
        await one.CopyAsync(cut: true);
        await two.PasteAsync();
        Assert.Equal($"move {path} > {Fixture.Documents}", ops.Calls[^1]);
        Assert.Equal(2, ops.Calls.Count);
    }

    [Fact]
    public async Task A_cancelled_move_keeps_the_cut()
    {
        var (_, two, ops, _, path) = await Cut();
        ops.Answer = new FileOpResult(FileOpOutcome.Cancelled);
        await two.PasteAsync();
        ops.Answer = FileOpResult.Done;
        await two.PasteAsync();
        Assert.Equal([$"move {path} > {Fixture.Documents}", $"move {path} > {Fixture.Documents}"], ops.Calls);
    }

    [Fact]
    public async Task Recycle_sends_the_selection_to_the_bin()
    {
        var ops = new Fixture.FakeOps();
        var model = Fixture.Model(services: Fixture.Services(ops: ops));
        await model.OpenAsync(Fixture.Downloads);
        model.Click(30, false, false);
        string path = model.Items[30].Path;
        await model.RecycleAsync();
        Assert.True(FinderModel.RecycleOffered);
        Assert.Equal([$"recycle {path}"], ops.Calls);
    }

    [Fact]
    public async Task A_recycle_the_bin_refuses_says_so()
    {
        var ops = new Fixture.FakeOps { Answer = FileOpResult.Failed };
        var model = Fixture.Model(services: Fixture.Services(ops: ops));
        await model.OpenAsync(Fixture.Downloads);
        model.Click(30, false, false);
        await model.RecycleAsync();
        Assert.Equal("Recycle failed", model.Status);
    }

    [Fact]
    public async Task Recycle_with_nothing_selected_does_nothing()
    {
        var ops = new Fixture.FakeOps();
        var model = Fixture.Model(services: Fixture.Services(ops: ops));
        await model.OpenAsync(Fixture.Downloads);
        await model.RecycleAsync();
        Assert.Empty(ops.Calls);
    }

    [Fact]
    public async Task A_move_into_its_own_folder_does_nothing()
    {
        var ops = new Fixture.FakeOps();
        var model = Fixture.Model(services: Fixture.Services(ops: ops));
        await model.OpenAsync(Fixture.Downloads);
        await model.TransferAsync([model.Items[30].Path], Fixture.Downloads, move: true);
        await model.TransferAsync([Fixture.Downloads], Fixture.Downloads, move: false);
        Assert.Empty(ops.Calls);
        Assert.True(FinderModel.DropMoves([@"C:\a.txt"], @"C:\b"));
        Assert.False(FinderModel.DropMoves([@"E:\a.txt"], @"C:\b"));
    }

    [Fact]
    public async Task Favorites_add_once_and_come_out()
    {
        var store = new Fixture.SettingsStore();
        string folder = Directory.CreateTempSubdirectory("finder-fav-").FullName;
        try
        {
            var model = Fixture.Model(store);
            await model.OpenAsync(Fixture.Home);
            Assert.True(model.AddFavorite(folder));
            Assert.False(model.AddFavorite(folder));
            Assert.Contains(model.Sidebar, r => r.Kind == SidebarKind.Added && r.Path == folder);
            model.RemoveFavorite(folder);
            Assert.Empty(store.Value.Favorites);
        }
        finally { Directory.Delete(folder); }
    }
}
