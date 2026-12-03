// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.App.Island;
using Chippi.Core.Modules;

namespace Chippi.Island.Tests;

/// <summary>The open notch's band and rail, built without a window. With CHIPPI_ISLAND_SHOTS it saves notch-chrome.png.</summary>
public sealed class NotchChromeTests
{
    private static IslandTileGroup Tile(string key, string name, string icon) =>
        new(key, [new IslandTileContribution(key, new IslandTileSpec(key, name, icon, 50, 0, () => new Border()))]);

    // Installed in grid order, which isn't the rail's; Keep awake isn't on the rail.
    private static readonly IReadOnlyList<IslandTileGroup> Tiles =
    [
        Tile("keep-awake", "Awake", "Coffee"),
        Tile("scratchpad", "Scratchpad", "NotebookPen"),
        Tile("system-monitor", "System", "Activity"),
        Tile("clipboard", "Clipboard", "ClipboardList"),
        Tile("agent-usage", "Agents", "Gauge"),
    ];

    [Fact]
    public void TheRailListsControlsNowPlayingThenTheInstalledPagesInItsOrder()
    {
        var pages = IslandPanelWindow.RailPages(Tiles);
        Assert.Equal(["Controls", "Now Playing", "Clipboard", "Agents", "System", "Scratchpad"], pages.Select(p => p.Name));
        Assert.Equal([null, IslandPanelWindow.NowPlayingKey, "clipboard", "agent-usage", "system-monitor", "scratchpad"], pages.Select(p => p.Key));
    }

    [Fact]
    public void TheLitPageNamesTheBandAndIsTheRailsOneTabStop() => WpfTestThread.Run(() =>
    {
        var chrome = new NotchChrome();
        chrome.SetPages(IslandPanelWindow.RailPages(Tiles));
        Assert.Equal(["Controls", "Now Playing", "Clipboard", "Agents", "System", "Scratchpad", "Settings"], chrome.RailNames);

        // Six pages and Settings, 29 apart, and the divider: the open notch is never shorter.
        Assert.Equal(7 * 29 + 7, chrome.RailHeight);
        var open = IslandGeometry.NotchPanelRect(new Rect(0, 0, 1920, 1080), 1, Math.Max(120, chrome.RailHeight));
        Assert.Equal(30 + 2 + chrome.RailHeight + 10, open.Height);

        chrome.Light(null);
        Assert.Equal("Controls", chrome.Title);
        Assert.Equal(["Controls"], chrome.RailButtons.Where(b => b.IsTabStop).Select(b => System.Windows.Automation.AutomationProperties.GetName(b)));

        chrome.Light("system-monitor");
        Assert.Equal("System", chrome.Title);
        Assert.Equal(["System"], chrome.RailButtons.Where(b => b.IsTabStop).Select(b => System.Windows.Automation.AutomationProperties.GetName(b)));

        string? asked = "none";
        chrome.PageAsked += key => asked = key;
        chrome.RailButtons[2].RaiseEvent(new RoutedEventArgs(System.Windows.Controls.Primitives.ButtonBase.ClickEvent));
        Assert.Equal("clipboard", asked);
        Assert.False(chrome.Pinned);

        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is { Length: > 0 } folder)
        {
            var shape = new Border { Width = 420, Height = 300, Background = Brushes.Black, CornerRadius = new CornerRadius(0, 0, 20, 20), Child = chrome };
            shape.Measure(new Size(420, 300));
            shape.Arrange(new Rect(0, 0, 420, 300));
            shape.UpdateLayout();
            var bitmap = new RenderTargetBitmap(840, 600, 192, 192, PixelFormats.Pbgra32);
            bitmap.Render(shape);
            var png = new PngBitmapEncoder();
            png.Frames.Add(BitmapFrame.Create(bitmap));
            Directory.CreateDirectory(folder);
            using var file = File.Create(Path.Combine(folder, "notch-chrome.png"));
            png.Save(file);
        }
    });
}
