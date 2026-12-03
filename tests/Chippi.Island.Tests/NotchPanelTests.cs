// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Media;
using Chippi.App.Island;

namespace Chippi.Island.Tests;

/// <summary>
/// The panel's macOS shell surfaces, on a panel that is built and never shown: the notch's mode doesn't follow the puck
/// back, and the spot on a second display is black in both themes.
/// </summary>
public sealed class NotchPanelTests
{
    [Fact]
    public void BackToThePuckThePanelIsTheWidgetsAgain() => WpfTestThread.Run(() =>
    {
        var panel = new IslandPanelWindow();
        panel.SetSpot(true);
        panel.SetNotch(true);
        Assert.True(panel.AtNotch);

        // Desktop style back to Windows: the island goes back to the puck.
        panel.SetSpot(false);
        Assert.False(panel.AtNotch);
        Assert.False(panel.IsBlack);
        Assert.Equal(Visibility.Collapsed, panel.Notch.Visibility);
        Assert.NotEqual(Colors.Black, (panel.ShapeFill.Background as SolidColorBrush)?.Color);
        Assert.Equal(new Thickness(1), panel.ShapeFill.BorderThickness);
        panel.Close();
    });

    [Fact]
    public void TheSpotOnASecondDisplayIsBlackWithDarkInkInEitherTheme() => WpfTestThread.Run(() =>
    {
        var panel = new IslandPanelWindow();
        panel.SetSpot(true); // docked, without the notch: a second display's spot
        Assert.False(panel.AtNotch);
        Assert.True(panel.IsBlack);
        Assert.Equal(Colors.Black, ((SolidColorBrush)panel.ShapeFill.Background).Color);
        Assert.Equal(new Thickness(0), panel.ShapeFill.BorderThickness);
        // The page's ink is the dark theme's, whichever theme the app is in.
        Assert.Equal(Colors.White, ((SolidColorBrush)panel.FindResource("IslandTextBrush")).Color);
        Assert.Equal(18, IslandPanelWindow.SpotRadius);
        panel.Close();
    });
}
