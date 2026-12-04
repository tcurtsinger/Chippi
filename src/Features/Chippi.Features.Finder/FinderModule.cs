// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Interop;
using Chippi.Core.Actions;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Shell;
using Chippi.Features.Finder.Views;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder;

/// <summary>
/// Finder: the macOS shell's file browser. Opened from the dock's Finder tile and the bar's menu (its two commands); each
/// window remembers its place, size, sidebar width and each folder's view in the module's settings.
/// </summary>
public sealed class FinderModule : IFeatureModule
{
    public const string Id = "finder";

    /// <summary>Brings the last Finder window to the front, or opens one.</summary>
    public const string OpenCommand = "finder/open";

    /// <summary>Opens a new Finder window (the dock's New window, the bar's New Finder window).</summary>
    public const string NewWindowCommand = "finder/new";

    /// <summary>Finder windows' AppUserModelID: the dock and the taskbar group them apart from Chippi's own windows.</summary>
    public const string AppId = "Chippi.Finder";

    private readonly List<FinderWindow> _windows = [];
    private ModuleContext? _context;
    private ShellThumbnails? _thumbnails;
    private CutBoard? _cut;
    private readonly ShellKinds _kinds = new();
    private readonly ShellFileOps _ops = new();
    private FinderSettings _settings = new();

    public FeatureDescriptor Descriptor { get; } = new(Id, "Finder", "A file browser for the macOS shell", FeatureGroup.Desktop)
    {
        Icon = nameof(LucideIcons.Folder),
        Presets = PresetMembership.PowerUser,
    };

    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        _context = context;
        _settings = context.Settings.Get<FinderSettings>().Validated();
        _thumbnails = new ShellThumbnails();
        _cut = context.Clipboard is { } clipboard ? new CutBoard(clipboard) : null;
        context.Ui.AddCommands(() =>
        [
            new ChippiCommand(OpenCommand, "Finder", nameof(LucideIcons.Folder), () => { Open(newWindow: false); return Task.CompletedTask; })
                { Words = "files folders browse explorer", Detail = "Finder" },
            new ChippiCommand(NewWindowCommand, "New Finder window", nameof(LucideIcons.Folder), () => { Open(newWindow: true); return Task.CompletedTask; })
                { Words = "files folders browse explorer", Detail = "Finder" },
        ]);
        return Task.CompletedTask;
    }

    public Task StopAsync(CancellationToken ct)
    {
        foreach (var window in _windows.ToList())
            window.Close();
        _windows.Clear();
        _thumbnails?.Dispose();
        _thumbnails = null;
        return Task.CompletedTask;
    }

    private void Open(bool newWindow)
    {
        if (_context is null || _thumbnails is null)
            return;
        if (!newWindow && _windows.LastOrDefault() is { } last)
        {
            if (last.WindowState == WindowState.Minimized)
                last.WindowState = WindowState.Normal;
            last.Activate();
            return;
        }
        var context = _context;
        var thumbnails = _thumbnails;
        var tabs = new FinderTabs(() => new FinderModel(Services(context, thumbnails), () => _settings, Save));
        var model = tabs.Active;
        var window = new FinderWindow(tabs);
        window.SourceInitialized += (_, _) => ShellExtras.SetAppId(new WindowInteropHelper(window).Handle, AppId);
        window.Closed += (_, _) => _windows.Remove(window);
        _windows.Add(window);
        // A second window opens a little down and right of the first, as Finder's do.
        if (_windows.Count > 1 && _windows[^2] is { WindowState: WindowState.Normal } before)
        {
            window.WindowStartupLocation = WindowStartupLocation.Manual;
            window.Left = before.Left + 24;
            window.Top = before.Top + 24;
        }
        window.Show();
        window.Activate();
        string start = new WindowsPlaces().Folder(SidebarKind.Home) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        _ = model.OpenAsync(start);
    }

    private FinderServices Services(ModuleContext context, IThumbnails thumbnails) => new(new WindowsPlaces(), thumbnails, _kinds, _ops)
    {
        Clipboard = context.Clipboard,
        Cut = _cut,
        Watch = true,
        Launch = target => Run(context, pc => pc.Open(target), "Open failed"),
        ShowInExplorer = path => Run(context, pc => pc.LaunchExecutable(new ExecutableLaunch(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"")), "Show in Explorer failed"),
        OpenWith = ShellExtras.OpenWith,
        Eject = ShellExtras.Eject,
        ShortcutTarget = ShellExtras.ShortcutTarget,
    };

    private static void Run(ModuleContext context, Action<IActionPc> act, string failed)
    {
        if (context.Actions is not { } pc)
            return;
        try { act(pc); }
        catch (ActionFailure ex) { Log.Warn($"Finder: {failed}", ex); }
    }

    // Every window shares the one settings section: the last change wins, as each window's view of a folder is the newest.
    private void Save(FinderSettings settings)
    {
        _settings = settings;
        try { _context?.Settings.Save(settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn("Finder: saving settings failed", ex);
        }
    }
}
