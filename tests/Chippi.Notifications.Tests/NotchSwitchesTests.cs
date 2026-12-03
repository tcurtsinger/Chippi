// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.App.Island;
using Chippi.Core.Modules;

namespace Chippi.Notifications.Tests;

/// <summary>The open notch's Controls home takes Keep awake and Microphone from the installed tiles' switches. Windowless.</summary>
public sealed class NotchSwitchesTests
{
    private static IslandTileGroup Group(string key, params IslandTileSpec[] specs) =>
        new(key, [.. specs.Select(s => new IslandTileContribution(key, s))]);

    private static IslandTileSpec Spec(string key, IslandTileToggle? toggle = null) =>
        new(key, key, "Circle", 50, 0, () => null!) { Toggle = toggle };

    private static bool Read(string what, Func<bool> read) => read();

    [Fact]
    public void KeepAwakeThenMicrophoneWhichIsOnWhileNotMuted()
    {
        bool awake = true, muted = true;
        var groups = new[]
        {
            Group("sound", Spec("sound.output"), Spec("sound.mic", new IslandTileToggle(() => muted, () => Task.CompletedTask, "Microphone"))),
            Group("keep-awake", Spec("keep-awake", new IslandTileToggle(() => awake, () => Task.CompletedTask))),
        };

        var switches = IslandPanelWindow.NotchSwitches(groups, Read);
        Assert.Equal(["Keep awake", "Microphone"], switches.Select(s => s.Name));
        Assert.True(switches[0].On);
        Assert.False(switches[1].On);
        Assert.Same(Chippi.UI.Controls.LucideIcons.MicOff, switches[1].Glyph);
        Assert.True(switches[1].Alert); // muted: the Critical disc
        Assert.False(switches[0].Alert || switches[0].Neutral); // Keep awake: the accent while on

        muted = false;
        switches = IslandPanelWindow.NotchSwitches(groups, Read);
        Assert.True(switches[1].On);
        Assert.Same(Chippi.UI.Controls.LucideIcons.Mic, switches[1].Glyph);
        Assert.False(switches[1].Alert);
        Assert.True(switches[1].Neutral); // live: plain, not lit
    }

    [Fact]
    public void AFeatureNotInstalledHasNoSwitch()
    {
        Assert.Empty(IslandPanelWindow.NotchSwitches([Group("scratchpad", Spec("scratchpad"))], Read));
        var awakeOnly = IslandPanelWindow.NotchSwitches([Group("keep-awake", Spec("keep-awake", new IslandTileToggle(() => false, () => Task.CompletedTask)))], Read);
        Assert.Equal(["Keep awake"], awakeOnly.Select(s => s.Name));
    }

    [Fact]
    public void ASwitchThatCantBeReadShowsOff()
    {
        static bool Fails(string what, Func<bool> read) => false; // the panel's Read gives its fallback
        var switches = IslandPanelWindow.NotchSwitches([Group("keep-awake", Spec("keep-awake", new IslandTileToggle(() => throw new InvalidOperationException(), () => Task.CompletedTask)))], Fails);
        Assert.False(switches.Single().On);
    }
}
