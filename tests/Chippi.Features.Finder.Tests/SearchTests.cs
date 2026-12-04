// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows.Input;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Views;
using Chippi.Island.Tests;

namespace Chippi.Features.Finder.Tests;

/// <summary>Search by name: the index query (pure), the window's model over a fake index, and the field and scope bar offscreen.</summary>
public sealed class SearchTests
{
    [Fact]
    public void The_query_matches_names_in_the_folder_and_below()
    {
        string sql = WindowsSearch.Sql("  report ", @"C:\Users\me\Downloads\")!;
        Assert.Contains("System.FileName LIKE '%report%'", sql);
        Assert.Contains(@"SCOPE='file:C:\Users\me\Downloads\'", sql);
        Assert.StartsWith($"SELECT TOP {WindowsSearch.Most} ", sql);
        Assert.Contains(" SCOPE='file:'", WindowsSearch.Sql("report", null)!);
        Assert.Null(WindowsSearch.Sql("   ", null));
    }

    [Fact]
    public void Quotes_and_wildcards_are_matched_literally()
    {
        Assert.Equal("it''s [%]50[_]off[[]1]", WindowsSearch.Like("it's %50_off[1]"));
        Assert.Contains(@"SCOPE='file:C:\Bob''s\'", WindowsSearch.Sql("a", @"C:\Bob's")!);
    }

    [Fact]
    public async Task A_search_lists_names_in_the_folder_and_ends_back_there()
    {
        var services = Fixture.Services();
        var search = (Fixture.FakeSearch)services.Search;
        var model = Fixture.Model(services: services);
        await model.OpenAsync(Fixture.Downloads);
        await model.SearchAsync("invoice");
        Assert.Equal("invoice", model.Query);
        Assert.False(model.SearchesThisPc);
        Assert.Equal(("invoice", Fixture.Downloads), search.Asked[^1]);
        Assert.NotEmpty(model.Items);
        Assert.All(model.Items, i => Assert.Contains("Invoice", i.Name));
        Assert.Equal($"{model.Items.Count:N0} items", model.Status);
        Assert.Equal(Fixture.Downloads, model.Location);

        await model.SearchAsync("invoice", thisPc: true);
        Assert.True(model.SearchesThisPc);
        Assert.Equal(("invoice", (string?)null), search.Asked[^1]);

        await model.EndSearchAsync();
        Assert.Null(model.Query);
        Assert.Equal(5000, model.Items.Count);
    }

    [Fact]
    public async Task Going_somewhere_ends_the_search_and_empty_text_ends_it_too()
    {
        var model = Fixture.Model();
        await model.OpenAsync(Fixture.Downloads);
        await model.SearchAsync("demo");
        await model.OpenAsync(Fixture.Home);
        Assert.Null(model.Query);
        Assert.Equal(6, model.Items.Count);
        await model.SearchAsync("demo");
        await model.SearchAsync(" ");
        Assert.Null(model.Query);
        Assert.Equal(6, model.Items.Count);
    }

    [Fact]
    public async Task An_older_search_never_lands_over_a_newer_one()
    {
        var services = Fixture.Services();
        var search = (Fixture.FakeSearch)services.Search;
        var model = Fixture.Model(services: services);
        await model.OpenAsync(Fixture.Downloads);
        search.Hold();
        var older = model.SearchAsync("demo");
        search.Hold(); // the newer one runs free once released
        var newer = model.SearchAsync("lease");
        search.Release();
        await Task.WhenAll(older, newer);
        Assert.Equal("lease", model.Query);
        Assert.All(model.Items, i => Assert.Contains("Lease", i.Name));
    }

    [Fact]
    public async Task A_failed_search_says_so()
    {
        var services = Fixture.Services();
        ((Fixture.FakeSearch)services.Search).Error = "Search failed";
        var model = Fixture.Model(services: services);
        await model.OpenAsync(Fixture.Downloads);
        await model.SearchAsync("demo");
        Assert.Empty(model.Items);
        Assert.Equal("Search failed", model.Status);
    }

    [Fact]
    public void The_scope_bar_shows_while_searching_and_Esc_ends_it() => WpfTestThread.Run(() =>
    {
        var model = Fixture.Model();
        var view = new FinderView(model, FinderPalette.Dark, glass: false) { Width = 1060, Height = 640 };
        WpfTestThread.Wait(model.OpenAsync(Fixture.Downloads));
        Assert.False(view.Scope.Shown);
        view.SearchField.Text = "notes";
        WpfTestThread.Wait(model.SearchAsync("notes"));
        Assert.Equal((true, false), view.Scope);
        WpfTestThread.Wait(model.SearchAsync("notes", thisPc: true));
        Assert.Equal((true, true), view.Scope);
        Assert.True(view.Key(Key.Escape, ModifierKeys.None));
        WpfTestThread.Wait(model.ReloadAsync());
        Assert.Null(model.Query);
        Assert.Equal("", view.SearchField.Text);
        Assert.False(view.Scope.Shown);
        Assert.Equal(5000, model.Items.Count);
    });
}
