// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows.Threading;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using Chippi.Core.Diagnostics;
using Chippi.Core.Shortcuts;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.Launchpad;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.Features.MacDesktop.MissionControl;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Controls;
using Microsoft.Extensions.Logging;
using Chippi.Features.MacDesktop.Assistant;

namespace Chippi.Features.MacDesktop;

/// <summary>
/// Mac-style desktop (docs/mac-style/brief.md): a menu bar across the top of every display, a dock on the main one and the
/// widget as an island in the menu bar, with the Windows taskbar hidden meanwhile. Every page is the island's own; this adds the three
/// surfaces around them. Off (Desktop style: Windows), quitting, uninstalling or a crash gives the taskbar back.
/// </summary>
public sealed class MacDesktopModule : IFeatureModule
{
    public const string Id = "mac-desktop";

    /// <summary><c>Chippi.exe --restore</c>.</summary>
    public const string RestoreVerb = "restore";

    private readonly IslandActivityHub? _activities;
    private readonly Func<bool> _canTakeTaskbar;
    private readonly Func<ITaskbarShell> _taskbars;
    private ModuleContext? _context;
    private MacShell? _shell;
    private ShellEvents? _events;
    private TaskbarTakeover? _takeover;
    private DispatcherTimer? _repair;
    private MenuBarController? _menuBar;
    private DockController? _dock;
    private Dispatcher? _dispatcher;

    /// <param name="activities">The island's activities, for the menu bar's badges.</param>
    /// <param name="canTakeTaskbar">
    /// Whether this run may hide the real taskbar: false in dev profiles and tests, which leave it as it is and still show
    /// the bars.
    /// </param>
    public MacDesktopModule(IslandActivityHub? activities = null, Func<bool>? canTakeTaskbar = null, Func<ITaskbarShell>? taskbars = null)
    {
        _activities = activities;
        _canTakeTaskbar = canTakeTaskbar ?? (() => false);
        _taskbars = taskbars ?? (() => new WindowsTaskbars());
    }

    public FeatureDescriptor Descriptor { get; } = new(Id, "macOS shell", "A menu bar, a dock and an island", FeatureGroup.Desktop)
    {
        Icon = nameof(LucideIcons.PanelBottom),
        Presets = PresetMembership.PowerUser,
    };

    public MacDesktopSettings Settings { get; private set; } = new();

    public bool IsRunning => _context is not null;

    /// <summary>Why the taskbar couldn't be hidden, for the Settings page; null when it's fine.</summary>
    public string? Error { get; private set; }

    /// <summary>The island in the menu bar takes the widget's place: the mode is on with its menu bar and its Island switch.</summary>
    public bool IslandActive => IsRunning && Settings.ShowsIsland;

    /// <summary>Raised on the UI thread when the settings or the surfaces change.</summary>
    public event Action? Changed;

    /// <summary>Finder's Open folders in Finder, shown with the shell's switches; set by the app before the module starts.</summary>
    public ShellSwitch? FinderFolders { get; set; }

    /// <summary>Search's Spotlight rows in Settings › macOS shell; null when the app has no Search.</summary>
    public ShellSpotlight? Spotlight { get; set; }

    /// <summary>Opens the home in the spot: set by the shell, which owns the panel.</summary>
    public Action OpenHome
    {
        set
        {
            (_pending ??= new()).OpenHome = value;
            if (_shell is not null) _shell.OpenHome = value;
        }
    }

    /// <summary>A press on the island: its activity's page in the spot, or the home; set by the shell.</summary>
    public Action IslandPressed
    {
        set
        {
            (_pending ??= new()).IslandPressed = value;
            if (_shell is not null) _shell.IslandPressed = value;
        }
    }

    /// <summary>The island's right-click menu (the tray icon's); set by the shell.</summary>
    public Func<IReadOnlyList<(string Label, Action Action)?>> IslandMenu
    {
        set
        {
            (_pending ??= new()).IslandMenu = value;
            if (_shell is not null) _shell.IslandMenu = value;
        }
    }

    /// <summary>A press on a bar item for an island page: whether the page was open and is closed now; set by the shell.</summary>
    public Func<string?, bool> ClosePage
    {
        set
        {
            (_pending ??= new()).ClosePage = value;
            if (_shell is not null) _shell.ClosePage = value;
        }
    }

    /// <summary>What the island's side gives Control Center (its switches, levels, media row, outputs); set by Chippi.App.</summary>
    public global::Chippi.Features.MacDesktop.ControlCenter.CcSources ControlCenter { get; } = new();

    /// <summary>What Chippi gives Notification Center's widgets (media, System, agents, battery); set by Chippi.App.</summary>
    public global::Chippi.Features.MacDesktop.NotificationCenter.NcSources NotificationCenter { get; } = new();

    private TimeZoneInfo ClockZone()
    {
        if (Settings.NcClockZone is { Length: > 0 } id)
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(id); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return TimeZoneInfo.Utc;
    }

    private async Task SaveNcWidgetsAsync(IReadOnlyList<string> list)
    {
        try { await ApplyAsync(Settings with { NcWidgets = list }); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn("Notification Center: saving the widgets failed", ex);
        }
    }

    /// <summary>Control Center's tiles as they show now, in order.</summary>
    public IReadOnlyList<string> ControlTilesShown => _shell is null ? [] : Chippi.Features.MacDesktop.ControlCenter.CcTiles.Shown(Settings.ControlTiles, TileAvailable);

    /// <summary>The tiles Edit's Add offers now.</summary>
    public IReadOnlyList<string> ControlTilesToAdd => _shell is null ? [] : Chippi.Features.MacDesktop.ControlCenter.CcTiles.CanAdd(ControlTilesShown, TileAvailable);

    private bool TileAvailable(string id) => _context is { } context && Chippi.Features.MacDesktop.ControlCenter.CcTiles.Available(id, context.IsFeatureRunning);

    /// <summary>The menu bar's items as they show now, left to right.</summary>
    public IReadOnlyList<string> BarItemsShown => _shell is { } shell ? BarItems.Shown(Settings.BarItems, shell.Availability()) : [];

    /// <summary>The items Add item offers now.</summary>
    public IReadOnlyList<string> BarItemsToAdd
    {
        get
        {
            if (_shell is not { } shell)
                return [];
            var available = shell.Availability();
            return BarItems.CanAdd(BarItems.Shown(Settings.BarItems, available), available);
        }
    }

    private sealed class PendingShell
    {
        public Action? OpenHome, IslandPressed;
        public Func<string?, bool>? ClosePage;
        public Func<IReadOnlyList<(string Label, Action Action)?>>? IslandMenu;
    }

    private PendingShell? _pending;
    private BarIslandFace? _face;
    private (bool Open, string? Page, nint Monitor) _page;

    /// <summary>What the island shows now: the shell tells it as the activities change.</summary>
    public void SetIsland(BarIslandFace face)
    {
        _face = face;
        _menuBar?.SetIsland(face);
    }

    /// <summary>
    /// The page showing in the spot on <paramref name="monitor"/>'s display (null for the home), or none: that bar lights
    /// the page's icon, or Controls.
    /// </summary>
    public void SetPage(bool open, string? page, nint monitor)
    {
        _page = (open, page, monitor);
        _menuBar?.SetPage(open, page, monitor);
    }

    /// <summary>
    /// Whether a press at <paramref name="physical"/> is on the island or on a bar icon that opens a page: the panel stays
    /// as it is under it, and the press changes its page or closes it.
    /// </summary>
    public bool KeepsPanel(System.Windows.Point physical) => _menuBar?.KeepsPanel(physical) == true;

    /// <summary>The notch at rest on the main display's bar, in physical pixels; null when none shows.</summary>
    public System.Windows.Rect? NotchOnScreen() => IslandActive ? _menuBar?.NotchOnScreen() : null;

    /// <summary>The island's menu (the tray's), under the notch: the open notch's ⋯.</summary>
    public void OpenIslandMenu() => _menuBar?.OpenIslandMenu();

    /// <summary>The display whose bar was just pressed for a page, once: 0 when the page was asked for another way.</summary>
    public nint TakeSpot() => _shell?.Pressed.Take(Environment.TickCount64) ?? 0;

    private bool _widgetOn = true;

    /// <summary>The widget is on or hidden (the tray's Hide widget): hidden, the island is too, as the puck would be.</summary>
    public void SetWidgetOn(bool on)
    {
        if (on == _widgetOn)
            return;
        _widgetOn = on;
        _menuBar?.SettingsChanged();
    }

    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _context = context;
        _dispatcher = Dispatcher.CurrentDispatcher;
        Settings = context.Settings.Get<MacDesktopSettings>();
        try { Settings.Validate(); }
        catch (ArgumentException) { Settings = new(); }
        _shell = new MacShell(context, _activities);
        if (_pending is { } pending)
        {
            if (pending.OpenHome is { } home) _shell.OpenHome = home;
            if (pending.IslandPressed is { } pressed) _shell.IslandPressed = pressed;
            if (pending.IslandMenu is { } menu) _shell.IslandMenu = menu;
            if (pending.ClosePage is { } close) _shell.ClosePage = close;
        }
        _shell.IslandOn = () => Settings.ShowsIsland && _widgetOn;
        _shell.BarItems = () => Settings.BarItems;
        _shell.ControlCenter = ControlCenter;
        _shell.ControlTiles = () => Settings.ControlTiles;
        // Only the real profile's Chippi switches the real radios and theme; dev profiles and tests get fakes.
        _shell.System = Chippi.Features.MacDesktop.ControlCenter.CcSystem.For(devProfile: !_canTakeTaskbar());
        _shell.EditControlCenter = () => context.OpenSettingsPage("module:" + Id);
        // Only the real profile reads Windows' notifications; a dev run does only when Travis approves it.
        _shell.Notifications = _canTakeTaskbar() || Environment.GetEnvironmentVariable("CHIPPI_NOTIFICATIONS_LIVE") == "1"
            ? new Chippi.Features.MacDesktop.NotificationCenter.WindowsNotifications()
            : new Chippi.Features.MacDesktop.NotificationCenter.QuietNotifications();
        NotificationCenter.Running = context.IsFeatureRunning;
        NotificationCenter.ClockZone = ClockZone;
        _shell.NcSources = NotificationCenter;
        _shell.NcWidgets = () => Settings.NcWidgets;
        _shell.SaveNcWidgets = list => _ = SaveNcWidgetsAsync(list);
        _shell.NcUnreadCount = () => Settings.NcUnreadCount;
        _shell.MissionControl = () => ToggleMission();
        _shell.ForceQuit = () => ToggleForceQuit();
        _shell.ForceQuitKeys = () => _forceQuitKey?.Held?.ToString();
        // A dev profile or a test never touches the real taskbar, not even to give it back.
        _takeover = _canTakeTaskbar() ? new TaskbarTakeover(_taskbars(), new TaskbarJournal(TaskbarJournal.DefaultPath)) : null;
        _events = new ShellEvents();
        _events.ExplorerRestarted += OnExplorerRestarted;
        _events.DisplaysChanged += OnDisplaysChanged;
        _events.WallpaperChanged += () => _ = _menuBar?.ReadInkAsync(onlyChanged: false);
        context.Ui.SetSettingsPage(() => new MacDesktopRows(this));
        // Chippi.exe --restore: the Windows desktop again, taskbar and all (Program gave the taskbar back already).
        context.Activation.Register(RestoreVerb, _args =>
        {
            if (Settings.IsMac)
                _ = ApplyAsync(Settings with { Style = DesktopStyle.Windows });
        });
        StartLaunchpad(context);
        StartMission(context);
        StartForceQuit(context);
        _assistant = new ShellAssistant(this, context, realProfile: _canTakeTaskbar());
        _shell.Ask = () => { if (Settings.IsMac) _assistant?.Ask(); };
        _shell.AskKeys = () => _assistant?.Held?.ToString();
        _assistant.Playing = () => NowPlayingText();
        context.Ui.AddCommands(() =>
        [
            .. (Settings.IsMac ? new[] { new ChippiCommand(MissionCommand, "Mission Control", nameof(LucideIcons.LayoutPanelLeft), () =>
            {
                ToggleMission();
                return Task.CompletedTask;
            }) { Words = "windows expose overview spaces desktops all", Detail = "macOS shell" } } : []),
            .. (Settings.IsMac ? new[] { new ChippiCommand(ForceQuitCommand, "Force Quit", nameof(LucideIcons.CircleAlert), () =>
            {
                ToggleForceQuit();
                return Task.CompletedTask;
            }) { Words = "end kill frozen hung not responding app", Detail = "macOS shell" } } : []),
            .. (Settings.IsMac ? new[] { new ChippiCommand(ShellAssistant.Command, "Ask Chippi", nameof(LucideIcons.Mic), () =>
            {
                _assistant?.Ask();
                return Task.CompletedTask;
            }) { Words = "assistant claude question talk voice ai", Detail = "macOS shell" } } : []),
            .. (Settings.IsMac ? new[] { new ChippiCommand(LaunchpadCommand, "Launchpad", nameof(LucideIcons.LayoutGrid), () =>
            {
                ToggleLaunchpad();
                return Task.CompletedTask;
            }) { Words = "apps all applications grid launcher", Detail = "macOS shell" } } : []),
            new ChippiCommand("mac-desktop/toggle", Settings.IsMac ? "Windows desktop" : "macOS shell", nameof(LucideIcons.PanelBottom),
                () => ApplyAsync(Settings with { Style = Settings.IsMac ? DesktopStyle.Windows : DesktopStyle.MacStyle }))
            { Words = "mac macos shell dock menu bar island taskbar desktop style" },
        ]);
        Apply();
        return Task.CompletedTask;
    }

    /// <summary>Saves new settings and brings the desktop in line with them.</summary>
    public Task ApplyAsync(MacDesktopSettings settings)
    {
        settings.Validate();
        if (_context is null)
            throw new InvalidOperationException("macOS shell uninstalled");
        _context.Settings.Save(settings);
        Settings = settings;
        if (_dispatcher is { } dispatcher && !dispatcher.CheckAccess())
            return dispatcher.InvokeAsync(Apply).Task;
        Apply();
        return Task.CompletedTask;
    }

    /// <summary>Shows and hides the surfaces and the taskbar to match <see cref="Settings"/>.</summary>
    private void Apply()
    {
        if (_context is null || _shell is null)
            return;
        Error = null;
        // The taskbar first: the bars' AppBar strips are reserved once the taskbar has let go of its own.
        if (Settings.HidesTaskbar && _takeover is not null)
        {
            if (!_takeover.TakeOver())
                Error = "Taskbar unavailable";
            StartRepair();
        }
        else
        {
            StopRepair();
            _takeover?.GiveBack();
        }

        if (Settings.IsMac && Settings.MenuBar)
        {
            if (_menuBar is null)
            {
                _menuBar = new MenuBarController(_shell);
                _menuBar.Start();
                if (_face is { } face)
                    _menuBar.SetIsland(face);
                _menuBar.SetPage(_page.Open, _page.Page, _page.Monitor);
            }
            else
                _menuBar.SettingsChanged();
        }
        else
        {
            _menuBar?.Dispose();
            _menuBar = null;
        }

        if (Settings.IsMac && Settings.Dock)
        {
            if (_dock is null)
            {
                _dock = new DockController(_shell, this);
                _dock.Start();
            }
            else
                _dock.SettingsChanged();
        }
        else
        {
            _dock?.Dispose();
            _dock = null;
        }
        if (_menuBar is null && _dock is null)
            MenuFocus.CloseShared(); // the window their menus hold the keyboard with
        SyncShellParts();
        _context.Logger.LogInformation("macOS shell: {Style}, menu bar {MenuBar}, dock {Dock}, island {Island}", Settings.Style,
            _menuBar is not null, _dock is not null, IslandActive);
        Changed?.Invoke();
    }

    /// <summary>Explorer shows a taskbar again now and then (a display or theme change): hide it again within 2 seconds.</summary>
    private void StartRepair()
    {
        if (_repair is not null || _dispatcher is null)
            return;
        _repair = new DispatcherTimer(TimeSpan.FromSeconds(2), DispatcherPriority.Background, (_, _) =>
        {
            if (_takeover?.NeedsRepair() == true)
                _takeover.TakeOver();
        }, _dispatcher);
        _repair.Start();
    }

    private void StopRepair()
    {
        _repair?.Stop();
        _repair = null;
    }

    private void OnExplorerRestarted()
    {
        _context?.Logger.LogInformation("macOS shell: Explorer restarted");
        if (Settings.HidesTaskbar)
            _takeover?.TakeOver();
        _menuBar?.RefreshDisplays();
        _dock?.RefreshDisplays();
    }

    private void OnDisplaysChanged()
    {
        _menuBar?.RefreshDisplays();
        _dock?.RefreshDisplays();
        _corners?.Apply(Settings);
        Changed?.Invoke();
    }

    public void OpenSettings() => _context?.OpenSettings(null);

    // ----- Launchpad -----

    /// <summary>Launchpad's command (the dock tile, Search, the Radial menu).</summary>
    public const string LaunchpadCommand = "mac-desktop/launchpad";

    private LaunchpadModel? _launchpad;
    private LaunchpadWindow? _launchpadWindow;
    private ShellShortcut? _launchpadKey;

    /// <summary>Why Launchpad's shortcut isn't active ("Shortcut in use"), or null.</summary>
    public string? LaunchpadShortcutError => _launchpadKey?.Error;

    /// <summary>Launchpad's apps, as the Start menu last listed them (tests).</summary>
    internal LaunchpadModel? Launchpad => _launchpad;

    private void StartLaunchpad(ModuleContext context)
    {
        var shell = _shell!;
        _launchpad = new LaunchpadModel(new WindowsLaunchpadPc(shell, () => _dock), () => Settings.LaunchpadOrder, SaveLaunchpadOrder);
        AppNames.CatalogRead += OnCatalog;
        _launchpadKey = new ShellShortcut(this, "Launchpad", s => s.LaunchpadShortcut, (s, keys) => s with { LaunchpadShortcut = keys }, ToggleLaunchpad);
        _launchpadKey.Start(context, nameof(LucideIcons.LayoutGrid));
    }

    /// <summary>Whether Launchpad's chord is registered (tests).</summary>
    internal KeyShortcut? LaunchpadHeld => _launchpadKey?.Held;

    /// <summary>
    /// The shell's own overlays and shortcuts belong to it: with it off they close and their chords are let go (still
    /// saved); with it on again the saved chords are held again. The hot corners follow the settings and displays.
    /// </summary>
    private void SyncShellParts()
    {
        if (!Settings.IsMac)
        {
            _launchpadWindow?.Dismiss(giveBack: false);
            _missionWindow?.Dismiss(giveBack: false);
        }
        else if (_launchpadWindow is null)
            // Made hidden once things settle, so the first open by the shortcut finds the window and its glass ready.
            _dispatcher?.BeginInvoke(DispatcherPriority.ApplicationIdle, () => { if (Settings.IsMac) PrepareLaunchpad(); });
        _launchpadKey?.Sync();
        _missionKey?.Sync();
        _forceQuitKey?.Sync();
        _assistant?.Sync();
        if (!Settings.IsMac)
            _assistant?.Model.Close();
        _corners?.Apply(Settings);
    }

    private void OnCatalog() => _dispatcher?.BeginInvoke(() => _launchpad?.SetApps(LaunchpadApps()));

    private string? SaveLaunchpadOrder(IReadOnlyList<string>? keys)
    {
        try
        {
            _ = ApplyAsync(Settings with { LaunchpadOrder = keys });
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn("Launchpad: saving the order failed", ex);
            return "Save failed";
        }
    }

    /// <summary>Opens Launchpad, or closes it when it shows (the shortcut or the tile again).</summary>
    public void ToggleLaunchpad()
    {
        if (_launchpad is not { } model || _shell is null || !Settings.IsMac)
            return;
        WarmLaunchpad();
        _launchpadWindow!.Toggle();
    }

    /// <summary>
    /// The pointer reached the dock's tile: the Start menu's apps and the first page's icons are read now, so the press finds
    /// them ready.
    /// </summary>
    public void WarmLaunchpad()
    {
        if (_launchpad is not { } model)
            return;
        PrepareLaunchpad();
        if ((model.Apps.Count == 0 && AppNames.Catalog.Apps.Count > 0) || !SameBundled(model.Apps))
            model.SetApps(LaunchpadApps());
        else if (AppNames.Catalog.Apps.Count == 0)
            AppNames.ReadCatalog();
        int pixels = (int)Math.Round(LaunchpadView.IconSize * (Native.Area(Chippi.UI.Displays.DisplayCatalog.Main)?.Scale ?? 1));
        foreach (var app in LaunchpadLayout.Page(model.Apps, 0))
            _ = LaunchpadIcon(app, pixels);
    }

    /// <summary>Launchpad's window and its glass, made hidden ahead of the press, so a first open is as quick as the next (Lux's cold opens, #403).</summary>
    internal LaunchpadWindow? PrepareLaunchpad()
    {
        if (_launchpad is not { } model)
            return null;
        _launchpadWindow ??= new LaunchpadWindow(model, (app, pixels) => LaunchpadIcon(app, pixels));
        _launchpadWindow.Prepare();
        return _launchpadWindow;
    }

    /// <summary>
    /// An app's icon through its Start menu entry (<see cref="LaunchpadLayout.IconPath"/>), or a Chippi app's drawn one; <paramref name="load"/>
    /// stands in for Windows' reader in tests.
    /// </summary>
    internal static async Task<System.Windows.Media.ImageSource?> LaunchpadIcon(LaunchpadApp app, int pixels, Func<string, int, Task<System.Windows.Media.Imaging.BitmapSource?>>? load = null) =>
        app.Command is not null
            ? BundledApps.Icon(app, Math.Clamp(pixels, 16, 256))
            : await (load ?? Chippi.UI.Controls.AppIcon.LoadFittedAsync)(LaunchpadLayout.IconPath(app), Math.Clamp(pixels, 16, 256));

    /// <summary>Launchpad's apps: Chippi's own whose feature runs, then the Start menu's.</summary>
    private IReadOnlyList<LaunchpadApp> LaunchpadApps() =>
        LaunchpadLayout.From(AppNames.Catalog.Apps, _shell is { } shell ? BundledApps.Running(shell.Context.IsFeatureRunning) : []);

    // Launchpad shows the Chippi apps whose feature runs now: one that started or stopped since its list was read changes it.
    private bool SameBundled(IReadOnlyList<LaunchpadApp> apps) =>
        _shell is not { } shell || apps.Where(a => a.Command is not null).Select(a => a.Key).SequenceEqual(BundledApps.Running(shell.Context.IsFeatureRunning).Select(a => a.Key));

    /// <summary>Settings › macOS shell › Launchpad › Layout › Reset: A to Z again.</summary>
    public string? ResetLaunchpad() => SaveLaunchpadOrder(null);

    /// <summary>Settings › macOS shell › Notification Center: the unread count and the Clock widget's zone; "Save failed" when the file won't take it.</summary>
    public string? SetNotifications(Func<MacDesktopSettings, MacDesktopSettings> change)
    {
        try { _ = ApplyAsync(change(Settings)); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn("Notification Center: saving the settings failed", ex);
            return "Save failed";
        }
    }

    public string? SetLaunchpadTile(bool on)
    {
        try { _ = ApplyAsync(Settings with { LaunchpadTile = on }); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn("Launchpad: saving the dock tile failed", ex);
            return "Save failed";
        }
    }

    /// <summary>Settings › Shortcuts with Launchpad's row open: it's recorded only there.</summary>
    public void EditLaunchpadShortcut() => _context?.EditShortcut("Launchpad");

    internal void RaiseChanged() => Changed?.Invoke();

    // ----- Force Quit -----

    /// <summary>Force Quit's command (Search, the Radial menu).</summary>
    public const string ForceQuitCommand = "mac-desktop/force-quit";

    private ForceQuit.ForceQuitModel? _forceQuit;
    private ForceQuit.ForceQuitWindow? _forceQuitWindow;
    private ShellShortcut? _forceQuitKey;

    /// <summary>Why Force Quit's shortcut isn't active, or null.</summary>
    public string? ForceQuitShortcutError => _forceQuitKey?.Error;

    /// <summary>Whether Force Quit's chord is registered (tests).</summary>
    internal KeyShortcut? ForceQuitHeld => _forceQuitKey?.Held;

    private void StartForceQuit(ModuleContext context)
    {
        _forceQuit = new ForceQuit.ForceQuitModel(new ForceQuit.WindowsForceQuitPc(), () => context.Admin);
        _forceQuitKey = new ShellShortcut(this, "Force Quit", s => s.ForceQuitShortcut, (s, keys) => s with { ForceQuitShortcut = keys }, () => ToggleForceQuit());
        _forceQuitKey.Start(context, nameof(LucideIcons.CircleAlert));
    }

    /// <summary>Opens Force Quit on the pointer's display, or closes it when it shows.</summary>
    public void ToggleForceQuit()
    {
        if (_forceQuit is not { } model || _shell is null || !Settings.IsMac)
            return;
        _forceQuitWindow ??= new ForceQuit.ForceQuitWindow(model, async (path, pixels) => await Chippi.UI.Controls.AppIcon.LoadFittedAsync(path, pixels));
        _forceQuitWindow.Toggle(_forceQuitKey?.Held?.ToString());
    }

    /// <summary>Settings › Shortcuts with Force Quit's row open.</summary>
    public void EditForceQuitShortcut() => _context?.EditShortcut("Force Quit");

    // ----- Mission Control and hot corners -----

    /// <summary>Mission Control's command (the bar's Desktop menu, a hot corner, Search, the Radial menu).</summary>
    public const string MissionCommand = "mac-desktop/mission-control";

    private MissionModel? _mission;
    private MissionControlWindow? _missionWindow;
    private ShellShortcut? _missionKey;
    private HotCornerHost? _corners;

    /// <summary>Why Mission Control's shortcut isn't active, or null.</summary>
    public string? MissionShortcutError => _missionKey?.Error;

    /// <summary>Whether Mission Control's chord is registered (tests).</summary>
    internal KeyShortcut? MissionHeld => _missionKey?.Held;

    private void StartMission(ModuleContext context)
    {
        _mission = new MissionModel(new WindowsMissionPc());
        _missionKey = new ShellShortcut(this, "Mission Control", s => s.MissionShortcut, (s, keys) => s with { MissionShortcut = keys }, () => ToggleMission());
        _missionKey.Start(context, nameof(LucideIcons.LayoutPanelLeft));
        if (context.Input is { } hub && _dispatcher is { } ui)
            _corners = new HotCornerHost(hub, ui, spot => RunCorner(spot.Action, spot.Monitor));
    }

    /// <summary>Opens Mission Control on <paramref name="monitor"/>'s display (the pointer's when 0), or closes it when it shows.</summary>
    public void ToggleMission(nint monitor = 0)
    {
        if (_mission is not { } model || _shell is null || !Settings.IsMac)
            return;
        _missionWindow ??= new MissionControlWindow(model, async (path, pixels) => await Chippi.UI.Controls.AppIcon.LoadFittedAsync(path, pixels));
        _missionWindow.Toggle(monitor, Settings.MissionDesktops);
    }

    /// <summary>Settings › Shortcuts with Mission Control's row open.</summary>
    public void EditMissionShortcut() => _context?.EditShortcut("Mission Control");

    // ----- Assistant -----

    private ShellAssistant? _assistant;

    /// <summary>What's playing for the Assistant's readout ("Night Drive · Kavinsky"), set by the app; null for nothing.</summary>
    public Func<string?> NowPlayingText { get; set; } = () => null;

    /// <summary>The Assistant (Settings' rows, the app's readout sources, tests); null while the module is stopped.</summary>
    internal ShellAssistant? AssistantHost => _assistant;

    /// <summary>Why the Assistant's shortcut isn't active, or null.</summary>
    public string? AssistantShortcutError => _assistant?.ShortcutError;

    /// <summary>Settings › Shortcuts with the Assistant's row open.</summary>
    public void EditAssistantShortcut() => _context?.EditShortcut("Assistant");

    /// <summary>Windows' voices for Settings' Voice row (the real ones only in the real profile).</summary>
    public IReadOnlyList<string> AssistantVoices() => _assistant?.Voices ?? [];

    /// <summary>The languages Windows' dictation offers, for Voice in (only in the real profile; none in tests and dev profiles).</summary>
    public IReadOnlyList<(string? Tag, string Name)> AssistantLanguages() => _assistant?.Languages ?? [];

    /// <summary>What a hot corner runs, on the UI thread.</summary>
    internal void RunCorner(CornerAction action, nint monitor)
    {
        if (!Settings.IsMac)
            return;
        switch (action)
        {
            case CornerAction.MissionControl:
                ToggleMission(monitor);
                break;
            case CornerAction.ShowDesktop:
                ShellDesktop.Toggle();
                break;
            case CornerAction.Launchpad:
                ToggleLaunchpad();
                break;
            case CornerAction.Spotlight:
                _context?.SummonSearch("");
                break;
            case CornerAction.ControlCenter:
                _menuBar?.ToggleControlCenterOn(monitor);
                break;
            case CornerAction.NotificationCenter:
                _menuBar?.ToggleNotificationCenterOn(monitor);
                break;
            case CornerAction.LockScreen:
                PowerActions.Lock();
                break;
            case CornerAction.SleepDisplay:
                PowerActions.SleepDisplays();
                break;
        }
    }

    /// <summary>Saves the corners, the delay or Ctrl; "Save failed" when the file won't take them.</summary>
    public string? SetCorners(Func<MacDesktopSettings, MacDesktopSettings> change)
    {
        try { _ = ApplyAsync(change(Settings)); return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn("Hot corners: saving failed", ex);
            return "Save failed";
        }
    }

    public Task StopAsync(CancellationToken ct)
    {
        AppNames.CatalogRead -= OnCatalog;
        _launchpadWindow?.Dismiss(giveBack: false);
        _launchpadWindow?.Close();
        _launchpadWindow = null;
        _launchpadKey?.Dispose();
        _launchpadKey = null;
        _launchpad = null;
        _missionWindow?.Dismiss(giveBack: false);
        _missionWindow?.Close();
        _missionWindow = null;
        _missionKey?.Dispose();
        _missionKey = null;
        _forceQuitKey?.Dispose();
        _forceQuitKey = null;
        _assistant?.Dispose();
        _assistant = null;
        _forceQuitWindow?.Close();
        _forceQuitWindow = null;
        _forceQuit = null;
        _mission = null;
        _corners?.Dispose();
        _corners = null;
        StopRepair();
        _menuBar?.Dispose();
        _menuBar = null;
        _dock?.Dispose();
        _dock = null;
        MenuFocus.CloseShared();
        _events?.Dispose();
        _events = null;
        // Signing out or shutting down: the taskbar stays hidden for the next start, which takes it again or gives it back;
        // a start without the mode gives it back (App), and uninstalling does too.
        if (!TaskbarTakeover.SessionEnding)
            _takeover?.GiveBack();
        _takeover = null;
        _context = null;
        _shell = null;
        Changed?.Invoke();
        return Task.CompletedTask;
    }
}
