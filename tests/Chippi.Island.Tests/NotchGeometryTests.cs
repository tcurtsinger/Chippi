// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using Chippi.App.Island;

namespace Chippi.Island.Tests;

/// <summary>The macOS shell's notch, open: where it sits and where a page goes in it. Pure arithmetic: no window is shown.</summary>
public sealed class NotchGeometryTests
{
    [Fact]
    public void ItHangsFromTheTopOfTheDisplaysMiddle()
    {
        var panel = IslandGeometry.NotchPanelRect(new Rect(0, 0, 1920, 1080), 1, 256);
        Assert.Equal(new Rect(750, 0, 420, 30 + 2 + 256 + 10), panel);
    }

    [Fact]
    public void ItScalesWithTheDisplayAndFollowsItsPlace()
    {
        // 2560 × 1440 at 150%, to the left of the main display.
        var panel = IslandGeometry.NotchPanelRect(new Rect(-2560, -200, 2560, 1440), 1.5, 200);
        Assert.Equal(new Size(420 * 1.5, (30 + 2 + 200 + 10) * 1.5), panel.Size);
        Assert.Equal(-200, panel.Top);
        Assert.Equal(-1280, panel.Left + panel.Width / 2, 0);
    }

    [Fact]
    public void OnADisplayTooSmallItShrinksToFit()
    {
        var monitor = new Rect(0, 0, 400, 240);
        var panel = IslandGeometry.NotchPanelRect(monitor, 1, 256);
        Assert.True(panel.Left >= 8 - 1e-6 && panel.Right <= 400 - 8 + 1e-6, $"{panel}");
        Assert.True(panel.Bottom <= 240 - 8 + 1e-6, $"{panel}");
    }

    [Fact]
    public void ASecondPressOnTheNotchClosesIt()
    {
        var notch = new Rect(900, 0, 120, 28); // at rest, under the open notch
        Assert.True(IslandGeometry.PressClosesNotch(new Point(960, 10), left: true, peeking: false, atNotch: true, notch));
        // Elsewhere on the open notch (the rail, a page) the press is the page's.
        Assert.False(IslandGeometry.PressClosesNotch(new Point(780, 120), left: true, peeking: false, atNotch: true, notch));
        Assert.False(IslandGeometry.PressClosesNotch(new Point(960, 10), left: false, peeking: false, atNotch: true, notch));
        Assert.False(IslandGeometry.PressClosesNotch(new Point(960, 10), left: true, peeking: true, atNotch: true, notch));
        // The spot on a second display, or no notch showing.
        Assert.False(IslandGeometry.PressClosesNotch(new Point(960, 10), left: true, peeking: false, atNotch: false, notch));
        Assert.False(IslandGeometry.PressClosesNotch(new Point(960, 10), left: true, peeking: false, atNotch: true, null));
    }

    [Fact]
    public void APageSitsRightOfTheRailUnderTheBand()
    {
        var content = IslandGeometry.NotchContent(256);
        Assert.Equal(new Rect(44, 32, 366, 256), content);
        Assert.Equal(IslandGeometry.NotchWidth - IslandGeometry.NotchBody.Right, content.Right);
    }
}
