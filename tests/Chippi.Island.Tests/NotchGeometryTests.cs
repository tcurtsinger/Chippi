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
    public void APageSitsRightOfTheRailUnderTheBand()
    {
        var content = IslandGeometry.NotchContent(256);
        Assert.Equal(new Rect(44, 32, 366, 256), content);
        Assert.Equal(IslandGeometry.NotchWidth - IslandGeometry.NotchBody.Right, content.Right);
    }
}
