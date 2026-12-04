// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Features.Finder.Views;
using Chippi.Island.Tests;

namespace Chippi.Features.Finder.Tests;

/// <summary>A window's tabs over the fixture PC, and the strip laid out offscreen.</summary>
public sealed class TabsTests
{
    private static FinderTabs Tabs(Fixture.SettingsStore? store = null)
    {
        store ??= new Fixture.SettingsStore();
        return new FinderTabs(() => Fixture.Model(store));
    }

    [Fact]
    public async Task A_new_tab_opens_where_the_showing_one_is_and_goes_after_it()
    {
        using var tabs = Tabs();
        await tabs.Active.OpenAsync(Fixture.Downloads);
        var second = tabs.New();
        Assert.Equal(1, tabs.Index);
        Assert.Same(second, tabs.Active);
        await second.ReloadAsync();
        Assert.Equal(Fixture.Downloads, second.Location);
        await second.OpenAsync(Fixture.Home);
        tabs.Select(0);
        var third = tabs.New(Fixture.Documents);
        Assert.Equal([Fixture.Downloads, Fixture.Documents, Fixture.Home], tabs.All.Select(t => t.Location));
        Assert.Equal(1, tabs.Index);
        Assert.Same(third, tabs.Active);
    }

    [Fact]
    public void Closing_keeps_a_neighbour_showing_and_the_last_tab_closes_the_window()
    {
        using var tabs = Tabs();
        tabs.New();
        tabs.New();
        Assert.Equal(2, tabs.Index);
        Assert.True(tabs.Close());
        Assert.Equal(1, tabs.Index);
        Assert.True(tabs.Close(0)); // one before the showing tab
        Assert.Equal(0, tabs.Index);
        Assert.Single(tabs.All);
        Assert.False(tabs.Close());
        Assert.Single(tabs.All);
    }

    [Fact]
    public void Ctrl_Tab_goes_round()
    {
        using var tabs = Tabs();
        tabs.New();
        tabs.New();
        tabs.Step(1);
        Assert.Equal(0, tabs.Index);
        tabs.Step(-1);
        Assert.Equal(2, tabs.Index);
    }

    [Fact]
    public void The_strip_shows_with_two_tabs_named_by_their_folders() => WpfTestThread.Run(() =>
    {
        using var tabs = Tabs();
        WpfTestThread.Wait(tabs.Active.OpenAsync(Fixture.Downloads));
        {
            var strip = new TabStrip(tabs, FinderPalette.Dark);
            tabs.Changed += strip.Show;
            Assert.Equal(Visibility.Collapsed, strip.Visibility);
            WpfTestThread.Wait(tabs.New(Fixture.Home).ReloadAsync());
            Assert.Equal(Visibility.Visible, strip.Visibility);
            Assert.Equal(["Downloads", "Home"], strip.Shown.Names);
            Assert.Equal(1, strip.Shown.Showing);
            WpfTestThread.Wait(tabs.Active.OpenAsync(Fixture.Documents));
            Assert.Equal("Documents", strip.Shown.Names[1]); // renamed by its folder
            tabs.Close();
            Assert.Equal(Visibility.Collapsed, strip.Visibility);
        }
    });

    [Fact]
    public void Render_three_tabs()
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        string theme = WpfTestThread.ShotsTheme.ToLowerInvariant();
        WpfTestThread.Run(() =>
        {
            using var tabs = Tabs();
            var palette = FinderPalette.For(theme == "light");
            WpfTestThread.Wait(tabs.Active.OpenAsync(Fixture.Downloads));
            WpfTestThread.Wait(tabs.New(Fixture.Documents).ReloadAsync());
            WpfTestThread.Wait(tabs.New(Fixture.Home).ReloadAsync());
            tabs.Select(1);
            var strip = new TabStrip(tabs, palette);
            var view = new FinderView(tabs.Active, palette, glass: false) { Width = 1060, Height = 640 };
            view.TabsHost.Content = strip;
            view.Measure(new Size(1060, 640));
            view.Arrange(new Rect(0, 0, 1060, 640));
            view.UpdateLayout();
            var bitmap = new RenderTargetBitmap(2120, 1280, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(view);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var stream = File.Create(Path.Combine(output, $"finder-tabs-{theme}.png"));
            encoder.Save(stream);
        });
    }
}
