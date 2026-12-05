// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Features.MacDesktop.ControlCenter;
using Chippi.Features.MacDesktop.MenuBar;

namespace Chippi.Notifications.Tests;

/// <summary>
/// The Mac-style menu bar's items run the features' own commands and pages by key, and the feature that names them isn't
/// one the menu bar's project references: this holds its keys against theirs, so a renamed command isn't a dead button.
/// </summary>
public sealed class MenuBarItemKeysTests
{
    private static string Target(string id) => BarItems.Press(id).Target;

    private static string? Feature(string id) => BarItems.Find(id)!.Feature;

    [Fact]
    public void The_dock_and_the_bar_open_finder_by_its_own_keys()
    {
        Assert.Equal(Chippi.Features.Finder.FinderModule.Id, Chippi.Features.MacDesktop.Dock.DockFinder.Feature);
        Assert.Equal(Chippi.Features.Finder.FinderModule.NewWindowCommand, Chippi.Features.MacDesktop.Dock.DockFinder.NewWindow);
        Assert.Equal(Chippi.Features.Finder.FinderModule.AppId, Chippi.Features.MacDesktop.Dock.DockFinder.AppId);
    }

    [Fact]
    public void Launchpad_and_the_chippi_menu_open_activity_monitor_by_its_own_keys()
    {
        Assert.Equal(Chippi.Features.ActivityMonitor.ActivityMonitorModule.Id, Chippi.Features.MacDesktop.Launchpad.BundledApps.ActivityMonitorFeature);
        Assert.Equal(Chippi.Features.ActivityMonitor.ActivityMonitorModule.OpenCommand, Chippi.Features.MacDesktop.Launchpad.BundledApps.ActivityMonitorCommand);
        Assert.Equal(Chippi.Features.Notes.NotesModule.Id, Chippi.Features.MacDesktop.Launchpad.BundledApps.NotesFeature);
        Assert.Equal(Chippi.Features.Notes.NotesModule.OpenCommand, Chippi.Features.MacDesktop.Launchpad.BundledApps.NotesCommand);
        Assert.Equal(Chippi.Features.Notes.NotesModule.Id, Chippi.Features.MacDesktop.Dock.DockNotes.Feature);
        Assert.Equal(Chippi.Features.Notes.NotesModule.OpenCommand, Chippi.Features.MacDesktop.Dock.DockNotes.Open);
        Assert.Equal(Chippi.Features.Notes.NotesModule.AppId, Chippi.Features.MacDesktop.Dock.DockNotes.AppId);
    }

    [Fact]
    public void Launchpad_opens_clock_by_its_own_keys()
    {
        Assert.Equal(Chippi.Features.Clock.ClockModule.Id, Chippi.Features.MacDesktop.Launchpad.BundledApps.ClockFeature);
        Assert.Equal(Chippi.Features.Clock.ClockModule.OpenCommand, Chippi.Features.MacDesktop.Launchpad.BundledApps.ClockCommand);
    }

    [Fact]
    public void Launchpad_opens_calculator_by_its_own_keys()
    {
        Assert.Equal(Chippi.Features.Calculator.CalculatorModule.Id, Chippi.Features.MacDesktop.Launchpad.BundledApps.CalculatorFeature);
        Assert.Equal(Chippi.Features.Calculator.CalculatorModule.OpenCommand, Chippi.Features.MacDesktop.Launchpad.BundledApps.CalculatorCommand);
    }

    [Fact]
    public void Each_item_names_its_features_own_command_or_page()
    {
        Assert.Equal(Chippi.Features.CommandBar.CommandBarModule.OpenCommand, BarItems.SearchCommand);
        Assert.Equal(Chippi.Features.CommandBar.CommandBarModule.TileKey, Target(BarItems.Search));
        Assert.Equal(Chippi.Features.Clipboard.ClipboardFeatures.TileKey, Target(BarItems.Clipboard));
        Assert.Equal(Chippi.Features.Recording.RecordingModule.Page, Target(BarItems.Record));
        Assert.Equal(Chippi.Features.Recording.RecordingModule.Id + "/stop", BarItems.StopRecordingCommand);
        Assert.Equal(Chippi.Features.ScreenCapture.ScreenCaptureModule.Id + "/region", Target(BarItems.Capture));
        Assert.Equal(Chippi.Features.Sound.Mute.MicMuteModule.Id + "/toggle", Target(BarItems.Microphone));
        Assert.Equal(Chippi.Features.ScreenText.ScreenTextModule.Id + "/copy", Target(BarItems.CopyText));
        Assert.Equal(Chippi.Features.ColorPicker.ColorPickerModule.Id + "/pick", Target(BarItems.PickColor));
        Assert.Equal(Chippi.Features.KeepAwake.KeepAwakeModule.TileKey + "/toggle", Target(BarItems.KeepAwake));
        Assert.Equal(Chippi.Features.Displays.DisplaysModule.Id, Target(BarItems.Displays));
        Assert.Equal(Chippi.Features.SystemMonitor.SystemMonitorModule.TileKey, Target(BarItems.System));
        Assert.Equal(Chippi.Features.AgentUsage.AgentUsageModule.TileKey, Target(BarItems.Agents));
        Assert.Equal(Chippi.Features.QuickActions.QuickActionsModule.TileKey, Target(BarItems.Actions));
        Assert.Equal(Chippi.Features.Shelf.ShelfModule.Id, Target(BarItems.Shelf));
    }

    [Fact]
    public void Each_item_needs_the_feature_that_runs_it()
    {
        Assert.Equal(Chippi.Features.CommandBar.CommandBarModule.Id, Feature(BarItems.Search));
        Assert.Equal(Chippi.Features.Clipboard.ClipboardHistoryModule.Id, Feature(BarItems.Clipboard));
        Assert.Equal(Chippi.Features.AgentUsage.AgentUsageModule.Id, Feature(BarItems.Agents));
        Assert.Equal(Chippi.Features.ScreenCapture.ScreenCaptureModule.Id, Feature(BarItems.Capture));
        Assert.Equal(Chippi.Features.Recording.RecordingModule.Id, Feature(BarItems.Record));
        Assert.Equal(Chippi.Features.Sound.Mute.MicMuteModule.Id, Feature(BarItems.Microphone));
        Assert.Equal(Chippi.Features.ScreenText.ScreenTextModule.Id, Feature(BarItems.CopyText));
        Assert.Equal(Chippi.Features.ColorPicker.ColorPickerModule.Id, Feature(BarItems.PickColor));
        Assert.Equal(Chippi.Features.Displays.DisplaysModule.Id, Feature(BarItems.Displays));
        Assert.Equal(Chippi.Features.Shelf.ShelfModule.Id, Feature(BarItems.Shelf));
        Assert.Equal(Chippi.Features.QuickActions.QuickActionsModule.Id, Feature(BarItems.Actions));
        Assert.Equal(Chippi.App.Island.IslandHost.KeepAwakeModuleId, Feature(BarItems.KeepAwake));
    }

    private static string Runs(string tile) => CcTiles.Runs(tile)!.Value.Key;

    private static string? TileFeature(string tile) => CcTiles.Find(tile)!.Feature;

    [Fact]
    public void Each_control_center_tile_names_its_features_own_command_or_page()
    {
        Assert.Equal(Chippi.Features.KeepAwake.KeepAwakeModule.TileKey + "/toggle", Runs(CcTiles.KeepAwake));
        Assert.Equal(Chippi.Features.Sound.Mute.MicMuteModule.Id + "/toggle", Runs(CcTiles.Mic));
        Assert.Equal(Chippi.Features.ScreenCapture.ScreenCaptureModule.Id + "/region", Runs(CcTiles.Capture));
        Assert.Equal(Chippi.Features.Recording.RecordingModule.Page, Runs(CcTiles.Record));
        Assert.Equal(Chippi.Features.Displays.DisplaysModule.Id, Runs(CcTiles.Displays));
        Assert.Equal(Chippi.Features.ColorPicker.ColorPickerModule.Id + "/pick", Runs(CcTiles.PickColor));
        Assert.Equal(Chippi.Features.ScreenText.ScreenTextModule.Id + "/copy", Runs(CcTiles.CopyText));
        Assert.Equal(Chippi.Features.Clipboard.ClipboardFeatures.TileKey, Runs(CcTiles.Clipboard));
        Assert.Equal(Chippi.Features.Shelf.ShelfModule.Id, Runs(CcTiles.Shelf));
        Assert.Equal(CcModel.AudioRouting, new Chippi.Features.Sound.Routing.AudioRoutingModule().Descriptor.Id);
    }

    [Fact]
    public void Each_control_center_tile_needs_the_feature_that_runs_it()
    {
        Assert.Equal(Chippi.App.Island.IslandHost.KeepAwakeModuleId, TileFeature(CcTiles.KeepAwake));
        Assert.Equal(Chippi.Features.Sound.Mute.MicMuteModule.Id, TileFeature(CcTiles.Mic));
        Assert.Equal(Chippi.Features.ScreenCapture.ScreenCaptureModule.Id, TileFeature(CcTiles.Capture));
        Assert.Equal(Chippi.Features.Recording.RecordingModule.Id, TileFeature(CcTiles.Record));
        Assert.Equal(Chippi.Features.Displays.DisplaysModule.Id, TileFeature(CcTiles.Displays));
        Assert.Equal(Chippi.Features.Displays.DisplaysModule.Id, TileFeature(CcTiles.Display));
        Assert.Equal(Chippi.Features.ColorPicker.ColorPickerModule.Id, TileFeature(CcTiles.PickColor));
        Assert.Equal(Chippi.Features.ScreenText.ScreenTextModule.Id, TileFeature(CcTiles.CopyText));
        Assert.Equal(Chippi.Features.Clipboard.ClipboardHistoryModule.Id, TileFeature(CcTiles.Clipboard));
        Assert.Equal(Chippi.Features.Shelf.ShelfModule.Id, TileFeature(CcTiles.Shelf));
    }
}
