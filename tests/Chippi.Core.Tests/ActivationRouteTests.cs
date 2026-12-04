// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Modules;

namespace Chippi.Core.Tests;

/// <summary>A module runs another module's verb in-process (the dock's stacks open a folder in Finder this way).</summary>
public sealed class ActivationRouteTests
{
    [Fact]
    public void A_module_routes_another_modules_verb_and_gets_false_for_none()
    {
        var router = new ActivationRouter();
        IModuleActivation finder = new ActivationRouter.ModuleActivation(router, "finder");
        IModuleActivation dock = new ActivationRouter.ModuleActivation(router, "mac-desktop");
        IReadOnlyList<string>? got = null;
        finder.Register("finder", args => got = args);
        Assert.True(dock.Route(["--finder", @"C:\Stacks\Photos"]));
        Assert.Equal([@"C:\Stacks\Photos"], got);
        Assert.False(dock.Route(["--nobody", "x"]));
    }
}
