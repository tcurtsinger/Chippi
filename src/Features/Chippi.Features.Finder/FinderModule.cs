// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Interop;
using Chippi.Core.Actions;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.Core.Shortcuts;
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

    /// <summary><c>Chippi.exe --finder "C:\folder"</c>: the folder verb Open folders in Finder registers.</summary>
    public const string OpenVerb = "finder";

    /// <summary>The shortcut's name in Settings › Shortcuts.</summary>
    public const string ShortcutName = "Finder";

    private readonly Func<bool> _realFolders;
    private readonly Func<IFolderKeys>? _folderKeys;
    private FolderTakeover? _folders;
    private bool _foldersTaken;
    private IHotkey? _hotkey;

    /// <param name="realFolders">
    /// True only for the real profile's Chippi.exe: Open folders in Finder then changes the user's folder classes. Otherwise
    /// it changes <see cref="MemoryFolderKeys"/>.
    /// </param>
    /// <param name="folderKeys">The folder classes, for the tests.</param>
    public FinderModule(Func<bool>? realFolders = null, Func<IFolderKeys>? folderKeys = null)
    {
        _realFolders = realFolders ?? (() => false);
        _folderKeys = folderKeys;
    }

    /// <summary>Whether the macOS shell is on; Open folders in Finder holds only while it is. Set by the app.</summary>
    public Func<bool> ShellOn { get; set; } = () => true;

    public bool IsRunning => _context is not null;

    /// <summary>Open folders in Finder, as saved.</summary>
    public bool OpensFolders => _settings.OpensFolders;

    /// <summary>Whether Finder holds the folders now (switch on, shell on, running).</summary>
    public bool HoldsFolders => _foldersTaken;

    /// <summary>The switch, or its feature, changed.</summary>
    public event Action? Changed;

    /// <summary>The folder classes it changes, for the tests.</summary>
    internal IFolderKeys? FolderKeys { get; private set; }

    /// <summary>Turns Open folders in Finder on or off: null when it did, else "Save failed".</summary>
    public string? SetOpensFolders(bool on)
    {
        if (_settings.OpensFolders == on)
            return null;
        var next = _settings with { OpensFolders = on };
        try { _context?.Settings.Save(next); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn("Finder: saving settings failed", ex);
            return "Save failed";
        }
        var before = _settings;
        _settings = next;
        if (!ApplyFolders())
        {
            if (on)
            {
                // Couldn't take them (and what it changed is put back): the switch stays off.
                _settings = before;
                try { _context?.Settings.Save(before); }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException) { Log.Warn("Finder: saving settings failed", ex); }
            }
            Changed?.Invoke();
            return "Change failed";
        }
        Changed?.Invoke();
        return null;
    }

    /// <summary>The macOS shell turned on or off.</summary>
    public void ShellChanged()
    {
        bool was = _foldersTaken;
        ApplyFolders();
        if (_foldersTaken != was)
            Changed?.Invoke();
    }

    /// <summary>
    /// Takes the folders while the switch and the shell are on, and puts them back otherwise, also when only a journal says
    /// they're out (a partial take, a crash). False when that failed; an unreadable journal is kept for the next try.
    /// </summary>
    private bool ApplyFolders()
    {
        if (_folders is not { } folders)
            return true;
        bool want = _context is not null && _settings.OpensFolders && ShellOn();
        if (want)
        {
            if (!_foldersTaken)
                _foldersTaken = folders.TakeOver();
            return _foldersTaken;
        }
        return GiveBackFolders();
    }

    private bool GiveBackFolders()
    {
        if (_folders is not { } folders || (!_foldersTaken && !folders.Pending))
            return true;
        try
        {
            folders.GiveBack();
            _foldersTaken = false;
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warn("Finder: putting the folders back failed", ex);
            _foldersTaken = false; // the journal stays: the next give-back tries again
            return false;
        }
    }

    /// <summary>
    /// A folder Windows opened with Finder's verb: a new window there. What Finder can't list (a special shell folder, a
    /// path that's gone) opens in Explorer.
    /// </summary>
    private void OpenFolder(IReadOnlyList<string> arguments)
    {
        if (arguments.Count == 0 || _context is not { } context)
            return;
        // A drive root's quoted %1 ("C:\") reaches here as C:" by Windows' quoting rules: read it as the root.
        string target = arguments[0].TrimEnd('"');
        if (target.Length == 2 && target[1] == ':')
            target += "\\";
        if (Directory.Exists(target))
        {
            Open(newWindow: true, target);
            return;
        }
        Run(context, pc => pc.LaunchExecutable(new ExecutableLaunch(
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{target}\"")), "Open in Explorer failed");
    }

    private readonly List<FinderWindow> _windows = [];
    private ModuleContext? _context;
    private FinderThumbnails? _thumbnails;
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
        _thumbnails = new FinderThumbnails();
        _cut = context.Clipboard is { } clipboard ? new CutBoard(clipboard) : null;
        bool real = _realFolders();
        FolderKeys = _folderKeys?.Invoke() ?? (real ? new WindowsFolderKeys() : new MemoryFolderKeys());
        string journal = real ? FolderJournal.DefaultPath : Path.Combine(context.DataDirectory, "folder-verbs.json");
        string exe = Environment.ProcessPath is { } process && Path.IsPathFullyQualified(process) && !process.Contains('"')
            ? Chippi.Core.SystemIntegration.ExplorerRegistration.StableExecutable(process) : "Chippi.exe";
        _folders = new FolderTakeover(FolderKeys, new FolderJournal(journal), exe);
        context.Activation.Register(OpenVerb, OpenFolder);
        AddShortcut(context);
        ApplyFolders();
        Changed?.Invoke();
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
        // Quitting puts the folders back; the next start takes them again.
        GiveBackFolders();
        _foldersTaken = false;
        _folders = null;
        _hotkey?.Dispose();
        _hotkey = null;
        _context = null;
        Changed?.Invoke();
        _thumbnails?.Dispose();
        _thumbnails = null;
        return Task.CompletedTask;
    }

    /// <summary>The Finder shortcut, listed in Settings › Shortcuts, set or not.</summary>
    private void AddShortcut(ModuleContext context)
    {
        IHotkey key = null!;
        void Pressed() => Open(newWindow: false);
        string? Save(KeyShortcut? keys)
        {
            var old = _settings.Shortcut;
            if (keys != null && !key.Register(keys, Pressed))
                return key.Error;
            var next = _settings with { Shortcut = keys };
            try
            {
                context.Settings.Save(next);
                _settings = next;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                if (old != null) key.Register(old, Pressed); else key.Unregister();
                return "Save failed";
            }
            if (keys == null)
                key.Unregister();
            return null;
        }
        key = _hotkey = context.Shortcuts.Add(Id, ShortcutName, new ShortcutEdits(() => _settings.Shortcut, Save, () => Save(null)) { Icon = nameof(LucideIcons.Folder) });
        if (_settings.Shortcut is { } shortcut)
            key.Register(shortcut, Pressed);
    }

    private void Open(bool newWindow, string? folder = null)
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
        string start = folder ?? new WindowsPlaces().Folder(SidebarKind.Home) ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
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
