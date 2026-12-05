// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Chippi.Features.MacDesktop.ControlCenter;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.Launchpad;
using Chippi.Features.MacDesktop.Shell;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// What each shell window's first frame shows, set while it's hidden (Travis, 2026-12-04: Downloads flashed mid-screen, Control Center and Launchpad
/// flashed whole, before opening). Nothing here shows a window: the stack and Control Center are built and prepared but never shown, the backdrops
/// are placed hidden and never revealed, and the places are pure.
/// </summary>
public sealed class FirstFrameTests
{
    private static readonly Rect Display = new(0, 0, 2880, 1620);

    [Fact]
    public void A_stack_goes_over_its_tile_and_stays_inside_the_display()
    {
        // 300 x 400 DIPs at 150% over a bottom tile: centred on it, its card 12 above it (the shadow room hangs below).
        var size = new Size(300, 400);
        var at = StackWindow.Bounds(size, new Point(1440, 1500), DockEdge.Bottom, 1.5, Display);
        Assert.Equal(new Rect(1440 - 225, 1500 - 600 - 18 + 60, 450, 600), at);
        // Over the leftmost tile it's held inside the display, its shadow room allowed past the edge.
        Assert.Equal(-60, StackWindow.Bounds(size, new Point(10, 1500), DockEdge.Bottom, 1.5, Display).X);
        // Beside a side dock: right of a left dock, left of a right one, centred on the tile.
        var left = StackWindow.Bounds(size, new Point(100, 800), DockEdge.Left, 1.5, Display);
        Assert.Equal((100 + 18 - 60, 800 - 300.0), (left.X, left.Y));
        var right = StackWindow.Bounds(size, new Point(2780, 800), DockEdge.Right, 1.5, Display);
        Assert.Equal(2780 - 450 - 18 + 60, right.X);
    }

    [Fact]
    public void A_preview_hangs_over_its_icon_inside_the_display()
    {
        var size = new Size(280, 200);
        var at = DockPreview.Bounds(size, new Point(1440, 1500), DockEdge.Bottom, 1.5, Display);
        Assert.Equal((1440 - 210.0, 420.0, 300.0), (at.X, at.Width, at.Height));
        Assert.Equal(0, DockPreview.Bounds(size, new Point(20, 1500), DockEdge.Bottom, 1.5, Display).X);
        Assert.Equal(2880 - 420, DockPreview.Bounds(size, new Point(2870, 1500), DockEdge.Bottom, 1.5, Display).X);
    }

    [Fact]
    public void A_stack_starts_its_rise_clear_and_8_off_before_it_shows() => IconStyleTests.OnSta(() =>
    {
        using var pictures = new Chippi.UI.Controls.ShellThumbnails("first-frame test");
        string root = Directory.CreateTempSubdirectory("chippi-first-frame-").FullName;
        try
        {
            var card = new StackCard(new DockStack(root, StackSort.DateAdded), [], PreviewPalette.For(false), "Open in Finder", (_, _) => null);
            var window = new StackWindow(card, new Point(1440, 1500), DockEdge.Bottom, 1.5, pictures, _ => { }, () => { });
            window.StartRise();
            var (x, y, opacity) = window.FirstFrame;
            if (Chippi.UI.Themes.Motion.IsReduced)
                Assert.Equal((0.0, 0.0, 1.0), (x, y, opacity));
            else
                Assert.Equal((0.0, 8.0, 0.0), (x, y, opacity));
            Assert.False(window.IsVisible);
            // Never closed: its Closed releases the shared MenuFocus, which would make that window on this test's thread.
        }
        finally { Directory.Delete(root, recursive: true); }
    });

    [Fact]
    public void Launchpad_drops_the_last_fade_that_held_it_whole() => IconStyleTests.OnSta(() =>
    {
        var view = new Border();
        // The last open's fade ends holding 1, which outranks any value set later.
        view.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.Zero));
        Assert.True(view.HasAnimatedProperties);
        LaunchpadWindow.StartFade(view, reduced: false);
        Assert.Equal(0, view.Opacity);
        Assert.False(view.HasAnimatedProperties);
        LaunchpadWindow.StartFade(view, reduced: true);
        Assert.Equal(1, view.Opacity);
    });

    [Fact]
    public void Over_the_glass_Launchpad_is_whole_before_it_shows_and_without_it_it_fades() => IconStyleTests.OnSta(() =>
    {
        // Lux's Sandbox recording, #403: the glass shows after the first frame, so that frame must hold the whole grid, never a clear one.
        var view = new Border();
        view.BeginAnimation(UIElement.OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.Zero));
        LaunchpadWindow.StartFade(view, reduced: false, glass: true);
        Assert.Equal(1, view.Opacity);
        Assert.False(view.HasAnimatedProperties);
        LaunchpadWindow.StartFade(view, reduced: false, glass: false);
        Assert.Equal(0, view.Opacity);
    });

    [Fact]
    public void Control_Center_starts_rolled_up_and_whole_only_with_reduced_motion() => IconStyleTests.OnSta(() =>
    {
        var rig = new ControlCenterViewTests.Rig();
        var window = new ControlCenterWindow(rig.Model, _ => false);
        window.UseArea(new Rect(0, 0, 2880, 1560), 1.5);
        window.PrepareFirstFrame(reduced: false);
        var clip = Assert.IsType<RectangleGeometry>(window.PanelClip);
        Assert.True(clip.Rect.Height <= 0.5, $"first frame shows {clip.Rect.Height} DIPs of the panel");
        window.PrepareFirstFrame(reduced: true);
        Assert.Null(window.PanelClip);
        Assert.False(window.IsVisible);
        window.Close();
    });

    [Fact]
    public void A_backdrop_placed_hidden_stays_hidden_until_revealed() => IconStyleTests.OnSta(() =>
    {
        // Transparency effects off (or the acrylic refused): there's no backdrop, and nothing to check.
        using var dock = DockBackdrop.Create(light: false);
        if (dock is not null)
        {
            dock.Place(0, new Rect(100, 100, 400, 300), 20, show: false);
            Assert.False(Native.IsWindowVisible(dock.Handle));
        }
        using var glass = Chippi.UI.Controls.AcrylicBackdrop.Create(light: false, "first-frame test glass");
        if (glass is not null)
        {
            glass.Place(0, new Rect(100, 100, 400, 300), 20, show: false);
            Assert.False(Native.IsWindowVisible(glass.Handle));
        }
    });

    [Fact]
    public void Glass_waits_for_the_window_s_first_drawn_frame()
    {
        // Lux's Sandbox recording, #403: glass shown with the window sat blank (Spotlight) or white (Force Quit) until WPF drew the content.
        EventHandler? frames = null;
        var drawn = new Chippi.UI.Controls.AfterFirstFrame(h => frames += h, h => frames -= h);
        int revealed = 0;
        drawn.Run(() => revealed++);
        frames!(null, EventArgs.Empty); // before the first frame is drawn
        Assert.Equal(0, revealed);
        frames!(null, EventArgs.Empty); // after it
        Assert.Equal(1, revealed);
        Assert.Null(frames);
        Assert.False(drawn.Waiting);

        // Hidden before its first frame: nothing shows.
        drawn.Run(() => revealed++);
        drawn.Cancel();
        Assert.Null(frames);
        Assert.Equal(1, revealed);
    }

    [Fact]
    public void Launchpad_has_its_window_and_glass_before_the_first_open() => IconStyleTests.OnSta(() =>
    {
        // Lux's cold opens, #403: the glass made on the press came a sample after the grid. Made ahead, hidden, a cold open is a warm one.
        var settings = new LaunchpadTests.MemorySettings { Value = new MacDesktopSettings { Style = DesktopStyle.Windows, MenuBar = false, Dock = false, LaunchpadShortcut = null, ForceQuitShortcut = null } };
        var module = new MacDesktopModule(canTakeTaskbar: () => false);
        module.StartAsync(new Chippi.Core.Modules.ModuleContext(MacDesktopModule.Id, settings, Microsoft.Extensions.Logging.Abstractions.NullLogger.Instance,
            new Chippi.Core.Island.IslandActivityHub().CreatePublisher(MacDesktopModule.Id), new LaunchpadTests.Ui())
        { Shortcuts = new Chippi.Core.Shortcuts.ShortcutService(new LaunchpadTests.Registrar()) }, default).GetAwaiter().GetResult();
        try
        {
            var window = module.PrepareLaunchpad();
            Assert.NotNull(window);
            Assert.False(window.IsOpen);
            Assert.False(window.IsVisible);
            // With transparency effects off there's no glass at all, before or after.
            using var probe = DockBackdrop.Create(light: false);
            Assert.Equal(probe is not null, window.HasGlass);
            Assert.Same(window, module.PrepareLaunchpad());
        }
        finally { module.StopAsync(default).GetAwaiter().GetResult(); }
    });

    [Fact]
    public void Launchpad_never_shows_its_grid_without_its_glass()
    {
        // Quinn, #403: the grid shown a frame before the glass is the grid over the desktop Lux caught on cold opens.
        EventHandler? frames = null;
        var drawn = new Chippi.UI.Controls.AfterFirstFrame(h => frames += h, h => frames -= h);
        bool grid = false, glass = false, open = true;
        LaunchpadWindow.RevealTogether(drawn, () => open, () => grid = true, () => glass = true);
        for (int step = 0; step < 4; step++)
        {
            Assert.False(grid && !glass, $"step {step}: the grid shows without its glass");
            Assert.Equal(grid, glass);
            frames?.Invoke(null, EventArgs.Empty);
        }
        Assert.True(grid && glass);

        // Dismissed before its first frame: neither shows.
        grid = glass = false;
        LaunchpadWindow.RevealTogether(drawn, () => open, () => grid = true, () => glass = true);
        open = false;
        frames?.Invoke(null, EventArgs.Empty);
        frames?.Invoke(null, EventArgs.Empty);
        Assert.False(grid || glass);
    }
}
