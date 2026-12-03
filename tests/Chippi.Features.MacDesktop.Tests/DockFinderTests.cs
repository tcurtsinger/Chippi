// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Actions;
using Chippi.Features.MacDesktop.Dock;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>The dock's Finder tile holds Finder's windows, by their app ID, so none shows as a "Chippi" app.</summary>
public sealed class DockFinderTests
{
    private static ListedWindow Window(nint handle, string title) =>
        new(handle, 7, "Chippi", title, @"C:\Chippi\Chippi.exe", false, 0);

    [Fact]
    public void Finders_windows_go_to_its_tile_and_the_rest_stay()
    {
        var finder1 = Window(1, "Downloads");
        var settings = Window(2, "Chippi Settings");
        var finder2 = Window(3, "Home");
        var (tile, others) = DockFinder.Split([finder1, settings, finder2], w => w.Handle is 1 or 3 ? "chippi.finder" : null);
        Assert.Equal([finder1, finder2], tile.Windows);
        Assert.Equal([settings], others);
        Assert.True(tile.Running);
        Assert.False(tile.Pinned); // not a pin: never written to the dock's pins
        Assert.Equal((DockFinder.Key, DockFinder.Launch, "Finder"), (tile.Key, tile.Launch, tile.Name));
        Assert.DoesNotContain(DockApps.Compose([], others, _ => null), app => app.Windows.Contains(finder1));
    }

    [Fact]
    public void With_no_finder_window_the_tile_is_there_and_not_running()
    {
        var (tile, others) = DockFinder.Split([Window(2, "Chippi Settings")], _ => null);
        Assert.False(tile.Running);
        Assert.Single(others);
    }
}
