// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Calculation;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Features.Calculator.Tests;

public sealed class ModuleTests
{
    private sealed class Ui : IModuleUi
    {
        public List<ChippiCommand> Commands { get; } = [];
        public IIslandTile AddIslandTile(IslandTileSpec spec) => new IslandTileContribution(CalculatorModule.Id, spec);
        public void SetSettingsPage(Func<string?, object> createView) { }
        public void AddCommands(Func<IReadOnlyList<ChippiCommand>> commands) => Commands.AddRange(commands());
    }

    private sealed class Settings : IModuleSettings
    {
        public object? Stored;
        public T Get<T>() where T : class, new() => Stored as T ?? new();
        public void Save<T>(T value) where T : class => Stored = value;
    }

    private sealed class Island : IIslandPublisher
    { public void Publish(IslandActivity activity) { } public void Clear(string key) { } public void ReportSuccess(string? message = null) { } }

    [Fact]
    public async Task It_offers_its_one_command_in_the_desktop_group_and_reads_its_settings_checked()
    {
        var ui = new Ui();
        var settings = new Settings { Stored = new CalculatorSettings { View = (CalcMode)42, Measure = "Length", From = "kg", To = "mi", Angles = AngleUnit.Radians } };
        var module = new CalculatorModule();
        Assert.Equal(FeatureGroup.Desktop, module.Descriptor.Group);
        await module.StartAsync(new ModuleContext(CalculatorModule.Id, settings, NullLogger.Instance, new Island(), ui), default);
        var command = Assert.Single(ui.Commands);
        Assert.Equal(CalculatorModule.OpenCommand, command.Key);
        Assert.Equal(CalcMode.Basic, module.Settings.View);
        Assert.Equal(("km", "mi"), (module.Settings.From, module.Settings.To));
        Assert.Equal(AngleUnit.Radians, module.Settings.Angles);
        await module.StopAsync(default);
        Assert.False(module.IsRunning);
    }
}
