// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Modules;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>The macOS shell's Settings home (Travis, 2026-12-03): its own Desktop group at the top, under the id saved settings use.</summary>
public sealed class SettingsHomeTests
{
    [Fact]
    public void IsTheMacOsShellInTheDesktopGroupUnderItsOldId()
    {
        var descriptor = new MacDesktopModule().Descriptor;

        Assert.Equal(("mac-desktop", "macOS shell", FeatureGroup.Desktop), (descriptor.Id, descriptor.Name, descriptor.Group));
    }

    [Fact]
    public void DesktopIsTheFirstGroup()
    {
        Assert.Equal(FeatureGroup.Desktop, Enum.GetValues<FeatureGroup>()[0]);
        Assert.Equal("Desktop", FeatureGroup.Desktop.DisplayName());
    }
}
