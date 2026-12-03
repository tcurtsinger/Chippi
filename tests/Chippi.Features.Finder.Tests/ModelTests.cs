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
    public async Task Recycle_goes_through_the_shell_and_a_failure_says_so()
    {
        var ops = new Fixture.FakeOps();
        var model = Fixture.Model(services: Fixture.Services(ops: ops));
        await model.OpenAsync(Fixture.Downloads);
        model.Click(30, false, false);
        model.Click(31, true, false);
        ops.Answer = FileOpResult.Failed;
        await model.RecycleAsync();
        Assert.Equal($"recycle {model.Items[30].Path}|{model.Items[31].Path}", ops.Calls.Single());
        Assert.Equal("Recycle failed", model.Status);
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

    [Fact]
    public async Task Cut_and_paste_moves_and_copy_and_paste_copies()
    {
        var ops = new Fixture.FakeOps();
        var clipboard = new Fixture.FakeClipboard();
        var model = Fixture.Model(services: Fixture.Services(ops: ops, clipboard: clipboard));
        await model.OpenAsync(Fixture.Downloads);
        model.Click(30, false, false);
        string path = model.Items[30].Path;
        await model.CopyAsync(cut: true);
        Assert.True(model.IsCut(model.Items[30]));
        await model.OpenAsync(Fixture.Documents);
        await model.PasteAsync();
        Assert.Equal($"move {path} > {Fixture.Documents}", ops.Calls[^1]);
        clipboard.Content = ClipContent.FromFiles([path]);
        await model.PasteAsync();
        Assert.Equal($"copy {path} > {Fixture.Documents}", ops.Calls[^1]); // a cut pastes once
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
