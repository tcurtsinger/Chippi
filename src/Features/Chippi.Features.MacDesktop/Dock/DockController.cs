// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Threading;
using Chippi.Core.Actions;
using Chippi.Core.Diagnostics;
using Chippi.Core.Input;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Actions;
using Chippi.UI.Controls;
using Chippi.UI.Displays;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// The dock on the main display (docs/mac-style/brief.md, Dock): Start, the pins, the running apps that aren't pinned, a
/// divider, Downloads and the Recycle Bin. Follows the windows with WinEvent hooks, read again at most every 150 ms. Every
/// launch, window change and key goes through the shared action PC.
/// </summary>
internal sealed class DockController : IDisposable
{
    private readonly MacShell _shell;
    private readonly MacDesktopModule _module;
    private readonly Dispatcher _dispatcher;
    private readonly WindowsWindowList _list = new();
    private readonly DispatcherTimer _settle;
    private readonly Native.WinEventProc _proc;
    private readonly List<nint> _hooks = [];
    private readonly Dictionary<nint, string> _appIds = [];
    private readonly Dictionary<nint, int> _appIdMisses = [];
    private readonly HashSet<nint> _known = [];
    private readonly List<string> _order = [];
    private DockWindow? _window;
    private TaskbarBadgeReader? _badges;
    private IReadOnlyList<TaskbarButton> _buttons = [];
    private IInputRegistration? _keys;
    private bool _disposed;

    public IReadOnlyList<DockApp> Apps { get; private set; } = [];

    private readonly Dictionary<nint, long> _minimizedSince = [];
    private long _reads;

    /// <summary>Each minimized window with its app while Minimize into is Dock, oldest first; else empty.</summary>
    public IReadOnlyList<(ListedWindow Window, DockApp App)> Minimized { get; private set; } = [];

    /// <summary>The last apps closed that aren't pinned, shown after a divider while Recent apps is on; else empty.</summary>
    public IReadOnlyList<DockApp> Recent { get; private set; } = [];

    /// <summary>The Finder tile with its windows, while the Finder feature runs; else null.</summary>
    public DockApp? Finder { get; private set; }

    public MacDesktopSettings Settings => _module.Settings;

    /// <summary>The Launchpad tile's click.</summary>
    public void ToggleLaunchpad() => _module.ToggleLaunchpad();

    /// <summary>The pointer reached the Launchpad tile.</summary>
    public void WarmLaunchpad() => _module.WarmLaunchpad();

    public MacShell Shell => _shell;

    public static string Downloads => KnownFolder(new Guid("374DE290-123F-4565-9164-39C4925E467B"))
        ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");

    public const string RecycleBin = "::{645FF040-5081-101B-9F08-00AA002F954E}";

    public DockController(MacShell shell, MacDesktopModule module)
    {
        _shell = shell;
        _module = module;
        _dispatcher = Dispatcher.CurrentDispatcher;
        _settle = new DispatcherTimer(TimeSpan.FromMilliseconds(150), DispatcherPriority.Background, (_, _) => { _settle!.Stop(); ReadWindows(); }, _dispatcher);
        _settle.Stop();
        _proc = (_, type, window, objectId, _, _, _) =>
        {
            if (objectId == 0 && window != 0 && !_settle.IsEnabled && Matters(type, window))
                _settle.Start();
        };
    }

    /// <summary>
    /// Whether an event can change the dock. The hooks hear every window of every app: tooltips, menus, child windows and
    /// each change of a title. Only an app's own window appearing, leaving or coming forward moves anything here.
    /// </summary>
    private bool Matters(uint type, nint window)
    {
        if (type is Native.EventSystemForeground or Native.EventSystemMinimizeStart or Native.EventSystemMinimizeEnd)
            return true;
        if (_known.Contains(window))
            return type != Native.EventObjectNameChange; // a title is read when a menu or preview opens, not kept
        if (type is Native.EventObjectDestroy or Native.EventObjectHide)
            return false; // not one the dock shows
        // Shown or named: a window the dock doesn't have yet (one with no title isn't listed until it gets one).
        return Native.GetAncestor(window, 2 /* GA_ROOT */) == window
            && (Native.GetWindowLongPtr(window, Native.GwlExStyle) & (nint)Native.WsExToolWindow) == 0;
    }

    public void Start()
    {
        AppNames.CatalogRead += OnCatalogRead;
        AppNames.ReadCatalog();
        if (Settings.Pins is null)
        {
            // The first start brings the taskbar's pins over.
            var imported = DockPins.FromTaskbar();
            Save(Settings with { Pins = imported });
            Log.Info($"macOS shell: brought {imported.Count} pins over from the taskbar");
        }
        foreach (var (min, max) in new[] { (Native.EventSystemForeground, Native.EventSystemForeground), (Native.EventSystemMinimizeStart, Native.EventSystemMinimizeEnd),
            (Native.EventObjectDestroy, Native.EventObjectHide), (Native.EventObjectNameChange, Native.EventObjectNameChange) })
        {
            nint hook = Native.SetWinEventHook(min, max, 0, _proc, 0, 0, Native.WinEventOutOfContext | Native.WinEventSkipOwnProcess);
            if (hook != 0)
                _hooks.Add(hook);
        }
        _window = new DockWindow(this);
        _window.Show();
        ReadWindows();
        _badges = new TaskbarBadgeReader(buttons => _dispatcher.BeginInvoke(() =>
        {
            if (_disposed)
                return;
            _buttons = buttons;
            _window?.RefreshBadges();
        }));
        _badges.Start();
        if (_shell.Context.Input is { } input)
        {
            var keys = new DockKeys(index => _dispatcher.BeginInvoke(() => OpenNumber(index)));
            try { _keys = keys.Registration = input.Add(keys); }
            catch (Exception ex)
            {
                // Windows refused the hook: the dock works, only its keys don't.
                Log.Warn("macOS shell: Win+number for the dock failed", ex);
            }
        }
    }

    /// <summary>Win+1 to Win+9: the dock's apps in order, as a click opens them.</summary>
    private void OpenNumber(int index)
    {
        if (_disposed || index < 0 || index >= Apps.Count)
            return;
        Click(Apps[index]);
    }

    public void SettingsChanged()
    {
        ReadWindows();
        _window?.SettingsChanged();
    }

    public void RefreshDisplays() => _window?.Place();

    /// <summary>A running app that isn't pinned is called what the Start menu calls it, as on the menu bar.</summary>
    private static string? Named(ListedWindow window, string? appId) =>
        window.Executable.Length > 0 ? AppNames.Name(window.Executable, appId) : null;

    private void OnCatalogRead() => _dispatcher.BeginInvoke(ReadWindows);

    private void ReadWindows()
    {
        if (_disposed)
            return;
        var windows = _list.Read();
        var pins = (Settings.Pins ?? []).Select(DockPins.Read).ToArray();
        _known.Clear();
        foreach (var window in windows)
            _known.Add(window.Handle);
        foreach (var gone in _appIds.Keys.Where(h => !_known.Contains(h)).ToArray())
            _appIds.Remove(gone);
        foreach (var gone in _appIdMisses.Keys.Where(h => !_known.Contains(h)).ToArray())
            _appIdMisses.Remove(gone);
        Finder = null;
        if (_shell.Context.IsFeatureRunning(DockFinder.Feature))
            (Finder, windows) = DockFinder.Split(windows, AppId);
        var before = Apps;
        Apps = DockApps.Arrange(DockApps.Compose(pins, windows, AppId, Named), _order);
        // Apps that closed and weren't pinned: the last three, for Recent apps (remembered whether it's on or not).
        var remembered = Settings.Recent ?? [];
        var recent = before.Count == 0 ? remembered : DockApps.Remember(remembered, before, Apps);
        // An app whose windows moved to another desktop hasn't closed: asked again over every desktop before it's kept.
        if (!recent.SequenceEqual(remembered, StringComparer.OrdinalIgnoreCase))
            recent = DockApps.Remember(remembered, before, DockApps.Compose(pins, _list.Read(includeOtherDesktops: true), AppId, Named));
        Recent = Settings.RecentApps ? DockApps.Recent(recent, Apps, DockPins.Read) : [];
        IReadOnlyList<DockApp> all = Finder is { } finderApp ? [.. Apps, finderApp] : Apps;
        Minimized = Settings.MinimizeInto == DockMinimize.Dock ? DockApps.Minimized(all, _minimizedSince, ++_reads) : [];
        _window?.SetApps(Apps);
        if (!recent.SequenceEqual(remembered, StringComparer.OrdinalIgnoreCase))
            Save(Settings with { Recent = recent });
    }

    /// <summary>
    /// A window's AppUserModelID, kept once read. One that has none yet is read again the next few times (apps set it
    /// late), then taken to have none, so a desktop app's windows aren't asked on every read.
    /// </summary>
    private string? AppId(ListedWindow window)
    {
        if (_appIds.TryGetValue(window.Handle, out var known))
            return known;
        int misses = _appIdMisses.GetValueOrDefault(window.Handle);
        if (misses >= 20)
            return null;
        var id = ShellProperties.AppId(window);
        if (id is not null)
            _appIds[window.Handle] = id;
        else
            _appIdMisses[window.Handle] = misses + 1;
        return id;
    }

    /// <summary>
    /// The red badge on a running app's icon, as its hidden taskbar button has it: null for none, "" for a dot, else the
    /// count (<see cref="DockBadges.Read"/>).
    /// </summary>
    public string? BadgeOf(DockApp app) =>
        DockBadges.Find(app, _buttons, w => _appIds.GetValueOrDefault(w.Handle), FolderOf) is { } button
            ? DockBadges.Read(button.Help, app.Windows.Select(w => w.Title))
            : null;

    private readonly Dictionary<Guid, string?> _folders = [];

    private string? FolderOf(Guid id)
    {
        if (!_folders.TryGetValue(id, out var path))
            _folders[id] = path = KnownFolder(id);
        return path;
    }

    /// <summary>Saves the dock's settings; false when the write failed (logged), so the caller can keep what it had.</summary>
    private bool Save(MacDesktopSettings settings)
    {
        try
        {
            _ = _module.ApplyAsync(settings);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn("macOS shell: saving the dock failed", ex);
            return false;
        }
    }

    // ----- Clicks -----

    /// <summary>Not running, it opens; running, it comes to the front; its window in front minimizes, as on the taskbar.</summary>
    public void Click(DockApp app)
    {
        var (action, window) = DockApps.OnClick(app, Native.GetForegroundWindow());
        switch (action)
        {
            case DockClick.Minimize:
                _shell.Window(window, WindowAction.Minimize);
                break;
            case DockClick.Show:
                Activate(window);
                break;
            // Its windows may all be on another desktop: Windows goes there rather than opening a second copy.
            case DockClick.Launch when Everywhere(app) is { Running: true } away:
                Activate(away.Windows[0].Handle);
                break;
            default:
                Launch(app.Launch);
                break;
        }
    }

    /// <summary>
    /// Brings the window to the front, un-minimized if it was. The dock never takes the foreground, so Windows may refuse it
    /// the right to give it away; ForegroundRight earns it.
    /// </summary>
    public void Activate(nint window)
    {
        if (!ForegroundRight.Show(window))
            Log.Warn("macOS shell: a window didn't come to the front");
    }

    /// <summary>The app with its windows on every desktop, matched as the dock matches them; null when it has none.</summary>
    private DockApp? Everywhere(DockApp app)
    {
        var pins = (Settings.Pins ?? []).Select(DockPins.Read).ToArray();
        return DockApps.Compose(pins, _list.Read(includeOtherDesktops: true), AppId, Named).FirstOrDefault(a => a.Key == app.Key);
    }

    public void Launch(string target, string arguments = "")
    {
        if (target == DockFinder.Launch)
        {
            RunCommand(DockFinder.NewWindow);
            return;
        }
        if (_shell.Pc is not { } pc)
            return;
        try
        {
            if (target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && Path.IsPathFullyQualified(target))
                pc.LaunchExecutable(new ExecutableLaunch(target, arguments));
            else if (target.StartsWith(@"shell:AppsFolder\", StringComparison.OrdinalIgnoreCase))
                pc.LaunchRegisteredApp(target[@"shell:AppsFolder\".Length..]);
            else
                pc.Open(target);
        }
        catch (ActionFailure ex)
        {
            Log.Warn($"macOS shell: opening {Path.GetFileName(target)} failed", ex);
            _window?.ShowStatus("Open failed");
        }
    }

    public void OpenStart() => _ = _shell.TapAsync(0x5B);

    /// <summary>Runs a feature's command by its key (Finder's New window).</summary>
    private void RunCommand(string key)
    {
        if (_shell.Context.Commands().FirstOrDefault(c => c.Key == key) is not { } command)
        {
            Log.Warn($"macOS shell: nothing runs {key}");
            return;
        }
        _ = Do();

        async Task Do()
        {
            try { await command.Run(); }
            catch (Exception ex) { Log.Warn($"macOS shell: {key} failed", ex); }
        }
    }

    // ----- Show desktop -----

    /// <summary>Windows' own Show desktop (the taskbar's corner, Win+D): a second call brings the windows back.</summary>
    public void ToggleDesktop()
    {
        try
        {
            var type = Type.GetTypeFromProgID("Shell.Application");
            object? shell = type is null ? null : Activator.CreateInstance(type);
            if (shell is null)
                throw new InvalidOperationException("No Shell.Application");
            try
            {
                type!.InvokeMember("ToggleDesktop", System.Reflection.BindingFlags.InvokeMethod, null, shell, null);
                Log.Info("macOS shell: show desktop toggled");
            }
            finally { Marshal.ReleaseComObject(shell); }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or System.Reflection.TargetInvocationException or MissingMethodException)
        {
            Log.Warn("macOS shell: show desktop failed", ex);
            _window?.ShowStatus("Show desktop failed");
        }
    }

    // ----- Icons -----

    private string IconFolder => Path.Combine(_shell.Context.DataDirectory, DockIcons.FolderName);

    /// <summary>The icon picked for the app with Change icon, while its copy is there; else null.</summary>
    public string? CustomIcon(DockApp app) =>
        Settings.CustomIcons?.GetValueOrDefault(DockApps.Key(app.Launch)) is { } path && File.Exists(path) ? path : null;

    /// <summary>The icon the app's tile shows: the one picked for it, or its own.</summary>
    public string IconOf(DockApp app) => CustomIcon(app) ?? app.Launch;

    private void ChangeIcon(DockApp app)
    {
        var dialog = new Microsoft.Win32.OpenFileDialog { Filter = DockIcons.Filter, CheckFileExists = true };
        if (dialog.ShowDialog() != true || !DockIcons.Accepts(dialog.FileName))
            return;
        string kept;
        try { kept = DockIcons.Keep(dialog.FileName, IconFolder, app.Launch, DateTime.UtcNow); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            Log.Warn("macOS shell: keeping a dock icon failed", ex);
            _window?.ShowStatus("Change failed");
            return;
        }
        SetIcon(app, kept);
    }

    /// <summary>
    /// Keeps <paramref name="kept"/> as the app's icon (null: its own again). Whichever copy the module's committed settings
    /// name after the save is kept and the other deleted, so a failed save keeps the old icon.
    /// </summary>
    private void SetIcon(DockApp app, string? kept)
    {
        string key = DockApps.Key(app.Launch);
        var icons = new Dictionary<string, string>(Settings.CustomIcons ?? new Dictionary<string, string>());
        icons.TryGetValue(key, out var old);
        if (kept is null)
            icons.Remove(key);
        else
            icons[key] = kept;
        var next = Settings with { CustomIcons = icons.Count == 0 ? null : icons };
        if (!DockIcons.Swap(old, kept, IconFolder, () => Save(next), () => Settings.CustomIcons?.GetValueOrDefault(key)))
            _window?.ShowStatus(kept is null ? "Reset failed" : "Change failed");
    }

    // ----- Menus -----

    public IReadOnlyList<BarMenuItem> Menu(DockApp app)
    {
        var items = new List<BarMenuItem>();
        if (app.Windows.Count > 1)
        {
            foreach (var window in app.Windows.Take(12))
                items.Add(new BarMenuItem(window.Title.Length > 0 ? window.Title : app.Name) { Run = () => Activate(window.Handle) });
            items.Add(BarMenuItem.Separator);
        }
        items.Add(app.Running
            ? new BarMenuItem("New window") { Run = () => Launch(app.Launch) }
            : new BarMenuItem("Open") { Run = () => Launch(app.Launch) });
        bool finder = app.Key == DockFinder.Key;
        if (!finder)
            items.Add(app.Pinned
                ? new BarMenuItem("Remove from Dock") { Run = () => Unpin(app.Launch, offerUndo: true) }
                : new BarMenuItem("Keep in Dock") { Run = () => Pin(app.Launch, null) });
        if (File.Exists(app.Path))
            items.Add(new BarMenuItem("Show in Explorer") { Run = () => ShowInExplorer(app.Path) });
        if (!finder)
        {
            items.Add(new BarMenuItem("Change icon…") { Run = () => ChangeIcon(app) });
            if (CustomIcon(app) is not null)
                items.Add(new BarMenuItem("Reset icon") { Run = () => SetIcon(app, null) });
        }
        if (app.Running)
        {
            items.Add(BarMenuItem.Separator);
            items.Add(new BarMenuItem(app.Windows.Count == 1 ? "Close window" : "Close windows") { Run = () => CloseAll(app) });
            if (!finder)
                items.Add(new BarMenuItem("Quit") { Run = () => Quit(app) });
        }
        return items;
    }

    // ----- Stacks -----

    private ShellThumbnails? _pictures;

    /// <summary>The stacks' file pictures, read on threads of their own and kept, shared by every stack.</summary>
    public ShellThumbnails Pictures => _pictures ??= new ShellThumbnails("Dock stacks");

    /// <summary>The dock's stacks: the saved folders, or Downloads.</summary>
    public IReadOnlyList<DockStack> Stacks => DockStacks.Of(Settings, Downloads);

    private bool FinderRuns => _shell.Context.IsFeatureRunning(DockFinder.Feature);

    /// <summary>The stack's own button: Open in Finder while Finder runs, else Open in Explorer.</summary>
    public string OpenFolderLabel => FinderRuns ? "Open in Finder" : "Open in Explorer";

    /// <summary>Opens <paramref name="folder"/> in Finder while it runs (its own verb, in this process), else in Explorer.</summary>
    public void OpenFolder(string folder)
    {
        if (FinderRuns && _shell.Context.Activation.Route(["--" + DockFinder.Verb, folder]))
            return;
        try { _shell.Pc?.LaunchExecutable(new ExecutableLaunch(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"\"{folder}\"")); }
        catch (ActionFailure ex)
        {
            Log.Warn("macOS shell: opening a stack's folder failed", ex);
            _window?.ShowStatus("Open failed");
        }
    }

    /// <summary>What the stack's tile shows: its newest file's icon, or the folder's own (Downloads' arrow) while it's empty.</summary>
    public static Task<string> StackIconAsync(DockStack stack) => Task.Run(() =>
        DockStacks.Read(stack.Folder, StackSort.DateAdded, 1) is [var newest] ? newest.Path : stack.Folder);

    /// <summary>A stack's right-click menu: Sort by, Show as, Open, Remove.</summary>
    public IReadOnlyList<BarMenuItem> StackMenu(DockStack stack) =>
    [
        new BarMenuItem("Sort by") { Children = () => [.. Enum.GetValues<StackSort>().Select(sort => new BarMenuItem(SortLabel(sort)) { Checked = Current(stack).Sort == sort, Run = () => ChangeStack(stack.Folder, s => s with { Sort = sort }) })] },
        new BarMenuItem("Show as") { Children = () => [.. Enum.GetValues<StackView>().Select(view => new BarMenuItem(view.ToString()) { Checked = Current(stack).View == view, Run = () => ChangeStack(stack.Folder, s => s with { View = view }) })] },
        new BarMenuItem(OpenFolderLabel) { Run = () => OpenFolder(stack.Folder) },
        BarMenuItem.Separator,
        new BarMenuItem("Remove") { Run = () => RemoveStack(stack.Folder) },
    ];

    private static string SortLabel(StackSort sort) => sort switch { StackSort.Name => "Name", StackSort.Kind => "Kind", _ => "Date added" };

    private DockStack Current(DockStack stack) => Stacks.FirstOrDefault(s => DockStacks.Same(s.Folder, stack.Folder)) ?? stack;

    public void ChangeStack(string folder, Func<DockStack, DockStack> change) => Save(Settings with { Stacks = DockStacks.Change(Stacks, folder, change) });

    public void RemoveStack(string folder) => Save(Settings with { Stacks = DockStacks.Remove(Stacks, folder) });

    /// <summary>Folders dropped on the dock's right side become stacks; false when the drop holds anything but folders.</summary>
    public bool AddStacks(IReadOnlyList<string> dropped)
    {
        if (DockStacks.Addable(dropped, Stacks, Directory.Exists) is not { } folders)
            return false;
        var stacks = Stacks;
        foreach (var folder in folders)
            stacks = DockStacks.Add(stacks, folder);
        if (!ReferenceEquals(stacks, Stacks))
            Save(Settings with { Stacks = stacks });
        return true;
    }

    /// <summary>Whether the Recycle Bin holds anything; null when Windows can't say.</summary>
    public static bool? RecycleBinFull()
    {
        var info = new RecycleBinInfo { Size = Marshal.SizeOf<RecycleBinInfo>() };
        return SHQueryRecycleBin(null, ref info) == 0 ? info.Items > 0 : null;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RecycleBinInfo
    {
        public int Size;
        public long Bytes;
        public long Items;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHQueryRecycleBinW")] private static extern int SHQueryRecycleBin(string? root, ref RecycleBinInfo info);

    public IReadOnlyList<BarMenuItem> RecycleBinMenu() =>
    [
        new BarMenuItem("Open") { Run = () => Open("shell:RecycleBinFolder") },
        new BarMenuItem("Empty Recycle Bin") { Run = () => _window?.ConfirmEmptyRecycleBin() },
    ];

    public IReadOnlyList<BarMenuItem> StartMenu() =>
    [
        new BarMenuItem("Start") { Run = OpenStart },
        new BarMenuItem("Settings") { Run = () => Open("ms-settings:") },
        new BarMenuItem("Chippi settings") { Run = () => _shell.Context.OpenSettings($"module:{MacDesktopModule.Id}") },
    ];

    public void Open(string target)
    {
        try { _shell.Pc?.Open(target); }
        catch (ActionFailure ex)
        {
            Log.Warn("macOS shell: opening failed", ex);
            _window?.ShowStatus("Open failed");
        }
    }

    private void ShowInExplorer(string path)
    {
        try { _shell.Pc?.LaunchExecutable(new ExecutableLaunch(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe"), $"/select,\"{path}\"")); }
        catch (ActionFailure ex) { Log.Warn("macOS shell: Show in Explorer failed", ex); }
    }

    private void CloseAll(DockApp app)
    {
        foreach (var window in app.Windows)
            _shell.Window(window.Handle, WindowAction.Close);
    }

    /// <summary>
    /// Closes every window the app has, on every desktop: the windows the dock shows under its icon, matched by its ID or
    /// its program as they are there, not by one program's path (a pin's launcher isn't the program its windows run).
    /// </summary>
    private void Quit(DockApp app)
    {
        foreach (var window in (Everywhere(app) ?? app).Windows)
            _shell.Window(window.Handle, WindowAction.Close);
    }

    /// <summary>Empties the Recycle Bin once its confirm said Empty (DockWindow.ConfirmEmptyRecycleBin).</summary>
    public async void EmptyRecycleBin()
    {
        // An empty bin answers 0x8000FFFF (E_UNEXPECTED): there was nothing to do, not a failure.
        int result = await Task.Run(() => SHEmptyRecycleBin(0, null, 0x1 | 0x2 | 0x4)); // no confirm, no progress, no sound
        if (result < 0 && result != unchecked((int)0x8000FFFF))
        {
            Log.Warn($"macOS shell: emptying the Recycle Bin failed (0x{result:X8})");
            _window?.ShowStatus("Empty failed");
        }
        _window?.CheckBin();
    }

    // ----- Pins -----

    public void Pin(string launch, int? at)
    {
        var pins = Settings.Pins ?? [];
        Save(Settings with { Pins = DockApps.Move(pins, launch, at ?? pins.Count) });
    }

    /// <summary>
    /// Puts a dragged app at <paramref name="index"/> in the row of apps, wherever that is. One that wasn't pinned is kept
    /// from then on.
    /// </summary>
    public void Place(DockApp app, int index)
    {
        var (order, pins) = DockApps.Place(Apps, Apps.FirstOrDefault(a => a.Key == app.Key) ?? app, index);
        _order.Clear();
        _order.AddRange(order);
        Save(Settings with { Pins = pins });
    }

    /// <summary>Takes the pin off; <paramref name="offerUndo"/> shows "Removed" with Undo, which puts it back where it was.</summary>
    public void Unpin(string launch, bool offerUndo = false)
    {
        var pins = Settings.Pins ?? [];
        int was = pins.ToList().FindIndex(p => string.Equals(p, launch, StringComparison.OrdinalIgnoreCase));
        if (was < 0)
            return;
        Save(Settings with { Pins = pins.Where((_, i) => i != was).ToArray() });
        if (offerUndo)
            _window?.ShowStatus("Removed", () => Pin(launch, was));
    }

    // ----- Drops -----

    /// <summary>Files dropped on an app open with it.</summary>
    public void OpenWith(DockApp app, IReadOnlyList<string> files)
    {
        string program = app.Path;
        if (!program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
            return;
        Launch(program, string.Join(' ', files.Select(f => $"\"{f}\"")));
    }

    /// <summary>Files dropped on a stack move into its folder; a name already taken gets " (2)", as Explorer does.</summary>
    public void MoveInto(string folder, IReadOnlyList<string> paths)
    {
        bool failed = false;
        foreach (var path in paths)
        {
            try
            {
                if (string.Equals(Path.GetDirectoryName(path.TrimEnd('\\')), folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                    continue;
                string target = Path.Combine(folder, DockApps.FreeName(Path.GetFileName(path.TrimEnd('\\')),
                    name => File.Exists(Path.Combine(folder, name)) || Directory.Exists(Path.Combine(folder, name))));
                if (Directory.Exists(path))
                    Directory.Move(path, target);
                else
                    File.Move(path, target);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
            {
                Log.Warn("macOS shell: moving into a stack failed", ex);
                failed = true;
            }
        }
        if (failed)
            _window?.ShowStatus("Move failed");
    }

    /// <summary>
    /// Files dropped on the Recycle Bin go to it, as Explorer's Delete does. One that can't be recycled (too big for the
    /// bin, or on a drive without one) is never deleted for good without Windows asking first. Off the UI thread: a large
    /// folder takes a while.
    /// </summary>
    public async void Recycle(IReadOnlyList<string> paths)
    {
        if (paths.Count == 0)
            return;
        string from = string.Join('\0', paths) + "\0\0";
        var (result, aborted) = await OnSta(() =>
        {
            var operation = new FileOperation
            {
                Function = 0x3, // FO_DELETE
                From = from,
                Flags = 0x40 | 0x400 | 0x10 | 0x4000, // FOF_ALLOWUNDO | FOF_NOERRORUI | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING
            };
            int code = SHFileOperation(ref operation);
            return (code, operation.Aborted);
        });
        if (_disposed)
            return;
        // Declining Windows' question (1223, or the operation's own 0x75) is an answer, not a failure.
        if (result != 0 && !aborted && result is not (1223 or 0x75))
        {
            Log.Warn($"macOS shell: recycling failed ({result})");
            _window?.ShowStatus("Delete failed");
        }
        _window?.CheckBin();
    }

    /// <summary>Runs shell work on its own STA thread, which Windows' file operations need for their questions.</summary>
    private static Task<T> OnSta<T>(Func<T> work)
    {
        var done = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception ex) { done.SetException(ex); }
        })
        { IsBackground = true, Name = "Chippi dock file operation" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public nint Window;
        public uint Function;
        public string From;
        public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public nint NameMappings;
        public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")] private static extern int SHFileOperation(ref FileOperation operation);
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHEmptyRecycleBinW")] private static extern int SHEmptyRecycleBin(nint window, string? root, uint flags);

    [DllImport("shell32.dll")] private static extern int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);

    private static string? KnownFolder(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, 0, out nint path) != 0)
            return null;
        try { return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    public void Dispose()
    {
        AppNames.CatalogRead -= OnCatalogRead;
        if (_disposed)
            return;
        _disposed = true;
        _settle.Stop();
        _badges?.Dispose();
        _badges = null;
        _keys?.Dispose();
        _keys = null;
        foreach (var hook in _hooks)
            Native.UnhookWinEvent(hook);
        _hooks.Clear();
        _window?.Close();
        _window = null;
        _pictures?.Dispose();
        _pictures = null;
    }

    /// <summary>The main display, where the dock sits.</summary>
    public static nint MainDisplay => DisplayCatalog.Main;
}
