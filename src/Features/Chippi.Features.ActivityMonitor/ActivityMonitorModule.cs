// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using Chippi.Core.Actions;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.Features.ActivityMonitor.Engine;
using Chippi.Features.ActivityMonitor.Views;
using Chippi.UI.Controls;

namespace Chippi.Features.ActivityMonitor;

/// <summary>
/// Activity Monitor: the macOS shell's process viewer (Shared/activity-monitor-brief.md). A bundled app opened from Launchpad, Spotlight and
/// the bar's Chippi menu (its one command). One window; it reads the PC only while it shows.
/// </summary>
public sealed class ActivityMonitorModule : IFeatureModule
{
    public const string Id = "activity-monitor";

    /// <summary>Brings the window to the front, or opens it.</summary>
    public const string OpenCommand = "activity-monitor/open";

    /// <summary>The window's AppUserModelID: the taskbar groups it apart from Chippi's own windows.</summary>
    public const string AppId = "Chippi.ActivityMonitor";

    /// <summary>Finder's feature id and folder verb (Chippi.Features.Finder, which this project doesn't reference).</summary>
    internal const string FinderFeature = "finder", FinderVerb = "finder";

    private readonly Func<IActivityPc> _pc;
    private ModuleContext? _context;
    private ActivityMonitorSettings _settings = new();
    private AmWindow? _window;
    private IActivityPc? _open;

    /// <param name="pc">The PC it reads, for the tests; the real one otherwise.</param>
    public ActivityMonitorModule(Func<IActivityPc>? pc = null) => _pc = pc ?? (() => new WindowsActivityPc());

    public FeatureDescriptor Descriptor { get; } = new(Id, "Activity Monitor", "Every process, live", FeatureGroup.Desktop)
    {
        Icon = nameof(LucideIcons.Activity),
        Presets = PresetMembership.PowerUser,
    };

    public bool IsRunning => _context is not null;

    /// <summary>The window, for the tests.</summary>
    internal AmWindow? Window => _window;

    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        _context = context;
        _settings = context.Settings.Get<ActivityMonitorSettings>().Validated();
        context.Ui.AddCommands(() =>
        [
            new ChippiCommand(OpenCommand, "Activity Monitor", nameof(LucideIcons.Activity), () => { Open(); return Task.CompletedTask; })
                { Words = "processes task manager cpu memory end", Detail = "App" },
        ]);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        _window?.Close();
        _window = null;
        _context = null;
        (_open as IDisposable)?.Dispose();
        _open = null;
        return Task.CompletedTask;
    }

    /// <summary>The command: the window to the front, or a new one, opened already filled.</summary>
    public void Open() => _ = OpenAsync();

    private bool _opening;

    internal async Task OpenAsync()
    {
        if (_context is not { } context || _opening)
            return;
        if (_window is { } shown)
        {
            if (shown.WindowState == WindowState.Minimized)
                shown.WindowState = WindowState.Normal;
            shown.Activate();
            return;
        }
        _opening = true;
        try
        {
            // One reader while the feature runs: a second opening finds its counters warm.
            var pc = _open ??= _pc();
            var model = new AmModel(pc, () => context.Admin);
            AmSnapshot first;
            try { first = await Task.Run(pc.Read); }
            catch (Exception ex)
            {
                Log.Warn("Activity Monitor: reading processes failed", ex);
                first = new([], new(), DateTimeOffset.MinValue);
            }
            if (_context is null)
                return;
            model.Apply(first);
            var window = _window = new AmWindow(model, () => _settings, Save, Icon)
            {
                ShowInFinder = path => ShowInFinder(context, path),
                CommandLine = p => pc.CommandLine(p.Pid, p.StartTime),
            };
            window.SourceInitialized += (_, _) => WindowAppId.Set(new WindowInteropHelper(window).Handle, AppId);
            window.Closed += (_, _) =>
            {
                if (_window == window)
                    _window = null;
            };
            window.Show();
            window.Activate();
        }
        finally { _opening = false; }
    }

    private static async Task<ImageSource?> Icon(string path, int pixels) => await AppIcon.LoadFittedAsync(path, Math.Clamp(pixels, 16, 64));

    // In Finder while it runs (a window at the folder); else Explorer, with the file selected.
    private static void ShowInFinder(ModuleContext context, string path)
    {
        string folder = Path.GetDirectoryName(path) ?? path;
        if (context.IsFeatureRunning(FinderFeature) && context.Activation.Route(["--" + FinderVerb, folder]))
            return;
        if (context.Actions is not { } pc)
            return;
        try
        {
            pc.LaunchExecutable(new ExecutableLaunch(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\""));
        }
        catch (ActionFailure ex) { Log.Warn("Activity Monitor: Show in Explorer failed", ex); }
    }

    private void Save(ActivityMonitorSettings settings)
    {
        _settings = settings;
        try { _context?.Settings.Save(settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn("Activity Monitor: saving settings failed", ex);
        }
    }
}
