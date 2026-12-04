// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Chippi.App.Island;
using Chippi.Core.Modules;

namespace Chippi.Island.Tests;

/// <summary>
/// The open notch fits its page again when the page changes its own height, as System's overview does going to CPU. The
/// panel opens on a work area far off every screen, so nothing shows on the desktop (CI or an away session). The CI runner has
/// Windows' animations off, so the tests turn motion on themselves and run with the other reduced-motion tests.
/// </summary>
[Collection("ReducedMotion")]
public sealed class NotchResizeTests
{
    private static readonly MonitorArea Offscreen = new(default, new Rect(-20000, 0, 1920, 1080), new Rect(-20000, 0, 1920, 1032), 1);

    [Fact]
    public void FromTheOverviewToADetailPageTheNotchGrowsAndBack() => WpfTestThread.Run(() =>
    {
        // System's page as the island sees it: a title row that shows only on a detail page, over a body that's taller there.
        var title = new TextBlock { Text = "System", FontWeight = FontWeights.SemiBold };
        var header = new DockPanel { Children = { title } };
        var body = new Border { Height = 230 };
        var spec = new IslandTileSpec("system-monitor", "System", "Activity", 50, 0, () => body) { CreateHeader = () => header };
        var panel = new IslandPanelWindow { ActivateWindow = _ => { }, IsForegroundWindow = _ => true };
        var motion = Chippi.UI.Themes.Motion.Override;
        Chippi.UI.Themes.Motion.Override = false;
        try
        {
            panel.Initialize();
            panel.SetMedia(new IslandPanelTests.FakeMedia());
            panel.SetTiles(IslandTileContribution.Group([new IslandTileContribution("system-monitor", spec)]));
            panel.SetSpot(true);
            panel.SetNotch(true);
            var from = new Rect(-20000 + 900, 0, 120, 28);
            panel.Open(from, from, Offscreen);
            IslandWindowTests.Settle(panel);
            panel.ShowPage("system-monitor");
            IslandWindowTests.Settle(panel);
            double overview = Height(panel);
            // The band reads "System": the overview's own title and its row are gone, so the shape is the body's height.
            Assert.Equal(30 + 2 + 230 + 10, overview, 0);

            // CPU: the title row comes back and the body is taller. The shape follows, with the open's motion.
            title.Text = "CPU";
            body.Height = 270;
            IslandWindowTests.PumpUntil(() => panel.IsMorphing || Height(panel) != overview);
            IslandWindowTests.Settle(panel);
            double cpu = Height(panel);
            Assert.Equal(30 + 2 + IslandPage.HeaderHeight + IslandPage.Gap + 270 + 10, cpu, 0);

            // Back to the overview: it shrinks again.
            title.Text = "System";
            body.Height = 230;
            IslandWindowTests.PumpUntil(() => panel.IsMorphing || Height(panel) != cpu);
            IslandWindowTests.Settle(panel);
            Assert.Equal(overview, Height(panel), 0);
        }
        finally
        {
            panel.Close();
            Chippi.UI.Themes.Motion.Override = motion;
        }
    });

    [Fact]
    public void APageThatGrowsDuringAPageChangeDoesntJumpTheShape() => WpfTestThread.Run(() =>
    {
        var body = new Border { Height = 230 };
        var spec = new IslandTileSpec("system-monitor", "System", "Activity", 50, 0, () => body);
        var panel = new IslandPanelWindow { ActivateWindow = _ => { }, IsForegroundWindow = _ => true };
        var motion = Chippi.UI.Themes.Motion.Override;
        Chippi.UI.Themes.Motion.Override = false;
        try
        {
            panel.Initialize();
            panel.SetMedia(new IslandPanelTests.FakeMedia());
            panel.SetTiles(IslandTileContribution.Group([new IslandTileContribution("system-monitor", spec)]));
            panel.SetSpot(true);
            panel.SetNotch(true);
            var from = new Rect(-20000 + 900, 0, 120, 28);
            panel.Open(from, from, Offscreen);
            IslandWindowTests.Settle(panel);

            // The page change runs on a held clock: step it to 80%.
            long now = panel.Clock();
            var wall = panel.Clock;
            panel.Clock = () => now;
            try
            {
                // From Controls (the rail's height) to the taller page: step the clock a frame's worth at a time until a
                // rendered frame has the shape strictly between where it started and where it's heading. The clock moves
                // only after a frame has drawn the last step, so a runner that renders rarely can't skip past the middle.
                double start = Height(panel), target = 30 + 2 + 230 + 10;
                Assert.True(target > start + 20, $"{start}");
                int frames = 0, stepped = 0;
                EventHandler counted = (_, _) => frames++;
                CompositionTarget.Rendering += counted;
                try
                {
                    panel.ShowPage("system-monitor");
                    IslandWindowTests.PumpUntil(() =>
                    {
                        double h = Height(panel);
                        if (h > start + 1 && h < target - 1)
                            return true;
                        if (frames > stepped)
                        {
                            stepped = frames;
                            now += System.Diagnostics.Stopwatch.Frequency / 200; // 5 ms of a 180 ms page change
                        }
                        return false;
                    });
                }
                finally { CompositionTarget.Rendering -= counted; }
                Assert.True(panel.IsMorphing);
                double before = Height(panel);

                // The page grows mid-change: with the clock held, the shape stays where it's drawn.
                body.Height = 290;
                IslandWindowTests.Pump(TimeSpan.FromMilliseconds(100)); // frames render; the clock doesn't move
                Assert.Equal(before, Height(panel), 1);
                Assert.True(panel.IsMorphing);
            }
            finally { panel.Clock = wall; }

            // As time goes on it finishes the change, then follows the page to its new height.
            IslandWindowTests.Settle(panel);
            IslandWindowTests.PumpUntil(() => !panel.IsMorphing && Height(panel) > 30 + 2 + 280);
            IslandWindowTests.Settle(panel);
            Assert.Equal(30 + 2 + 290 + 10, Height(panel), 0);
        }
        finally
        {
            panel.Close();
            Chippi.UI.Themes.Motion.Override = motion;
        }
    });

    private static double Height(IslandPanelWindow panel) => ((FrameworkElement)panel.FindName("Shape")).Height;
}
