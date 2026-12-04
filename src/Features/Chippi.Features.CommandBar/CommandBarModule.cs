// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Shortcuts;
using System.IO;
using Chippi.Core.Clipboard;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.Features.CommandBar.Search;
using Chippi.Features.CommandBar.Views;
using Chippi.Features.CommandBar.Views.Spotlight;
using Chippi.Features.CommandBar.Windows;
using Chippi.Features.Sound.Mute;
using Chippi.UI.Controls;

namespace Chippi.Features.CommandBar;

/// <summary>
/// The Command bar (docs/phase-5.5/command-bar.md): Ctrl+Alt+Space or the home's Search, a few letters, Enter. It opens
/// apps, windows, files and Windows Settings pages, runs anything Chippi does (with a value), pastes an old copy, answers a
/// sum or a conversion, copies an emoji or searches the web.
/// </summary>
public sealed class CommandBarModule : IFeatureModule
{
    public const string Id = "command-bar";

    /// <summary>The island tile's key: the home's Search, the tenth button.</summary>
    public const string TileKey = "command-bar";

    /// <summary>Its own command, for the Radial menu's Chippi slices; the Command bar leaves it out of its rows.</summary>
    public const string OpenCommand = "command-bar/open";

    private readonly Func<IPc> _createPc;
    private readonly Func<IHotkey>? _createHotkey;
    private IHotkey? _hotkey;
    private IPc? _pc;
    private ModuleContext? _context;
    private CommandBarPage? _page;
    private bool _capturing;

    public CommandBarModule() : this(() => new WindowsPc(), null) { }

    /// <param name="hotkey">Its shortcut's registration (tests); null for the shell's shortcut list.</param>
    public CommandBarModule(Func<IPc> pc, Func<IHotkey>? hotkey)
    {
        _createPc = pc;
        _createHotkey = hotkey;
    }

    public FeatureDescriptor Descriptor { get; } = new(Id, "Command bar", "Type to launch apps, run commands and reach any Chippi feature", FeatureGroup.Windows)
    {
        Icon = nameof(LucideIcons.Search),
        Presets = PresetMembership.PowerUser,
    };

    public CommandBarSettings Settings { get; private set; } = new();

    /// <summary>Why the shortcut didn't register ("Shortcut in use"), or null.</summary>
    public string? ShortcutError { get; private set; }

    /// <summary>The last settings write failed; the saved values are still in effect.</summary>
    public string? SettingsError { get; private set; }

    /// <summary>The settings changed. Raised on the UI thread.</summary>
    public event Action? Changed;

    /// <summary>The page's search; null while stopped.</summary>
    internal CommandSearch? Search { get; private set; }

    internal IPc? Pc => _pc;

    /// <summary>Between its start and stop.</summary>
    public bool IsRunning => _context is not null;

    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _context = context;
        _hotkey ??= CreateHotkey(); // listed in Settings › Shortcuts while it runs, set or not
        _capturing = false;
        ShortcutError = null;
        SettingsError = null;
        Settings = context.Settings.Get<CommandBarSettings>().Normalize();
        _pc = _createPc();
        Search = new CommandSearch(_pc, () => [.. context.Commands().Where(c => c.Key != OpenCommand && !c.MenuOnly)], context.SearchCommands, () => Settings,
            new Uses(Path.Combine(context.DataDirectory, "uses.json")), CopyAsync);
        context.Ui.AddCommands(() => [new ChippiCommand(OpenCommand, Descriptor.Name, nameof(LucideIcons.Search), () =>
        {
            Summon();
            return Task.CompletedTask;
        }) { Words = "search launcher run type" }]);
        // No status: Search is a door to its page, which takes the keyboard as it opens.
        context.Ui.AddIslandTile(new IslandTileSpec(TileKey, "Search", nameof(LucideIcons.Search), Order: 110, SectionOrder: 0, () => Page())
        {
            CreateHeader = () => Page().Header,
            InitialFocus = () => Page().Field,
            HandleEscape = () => _page?.Escape() == true,
            TakesKeyboard = true,
            HeaderHeight = 32,
        });
        context.Ui.SetSettingsPage(_ => new CommandBarSettingsPage(this));
        if (Settings.Shortcut is { } shortcut)
            TryRegister(shortcut);
        _pc.RefreshApps(); // read once now, so the first open already has them
        Changed?.Invoke(); // Settings › macOS shell shows Spotlight's rows
        return Task.CompletedTask;
    }

    private CommandBarPage Page() => _page ??= new CommandBarPage(this);

    public Task StopAsync(CancellationToken ct)
    {
        _capturing = false;
        _page?.Deactivate();
        _spotlight?.Dismiss(giveBack: false);
        _spotlight?.Close();
        _spotlight = null;
        _hotkey?.Dispose();
        _hotkey = null;
        _pc?.Dispose();
        _pc = null;
        Search = null;
        _page = null;
        _context = null;
        Changed?.Invoke();
        return Task.CompletedTask;
    }

    /// <summary>After a row ran: the panel closes, unless the row moved it to another of the island's pages.</summary>
    internal void Close() => _context?.CloseIsland();

    /// <summary>Copies an answer or an emoji as a new copy, through the clipboard hub. Throws when it can't ("Copy failed").</summary>
    private async Task CopyAsync(string text)
    {
        if (_context?.Clipboard is not { } clipboard)
            throw new InvalidOperationException("Clipboard unavailable");
        if (await clipboard.WriteAsync(ClipContent.FromText(text)) is not ClipStatus.Ok and var status)
            throw new InvalidOperationException($"Copy failed: {status}");
    }

    // Settings › Command bar.

    public bool SetWebSearch(WebEngine engine) => Save(Settings with { WebSearch = engine });

    public bool SetOn(ResultSwitch kind, bool on) =>
        Save(Settings with { Off = [.. Enum.GetValues<ResultSwitch>().Where(k => k == kind ? !on : Settings.Off.Contains(k))] });

    /// <summary>The eye-off button or Shift+Delete: hide until inline Undo or Settings › Command bar › Hidden brings it back.</summary>
    public bool Hide(Result result)
    {
        if (!result.CanHide || Settings.Hidden.Exists(h => h.Key == result.Key))
            return false;
        return Save(Settings with { Hidden = [.. Settings.Hidden, new HiddenResult(result.Key, result.Name, result.HiddenAs)] });
    }

    /// <summary>Inline Undo or Hidden's Show, with the existing category preference preserved.</summary>
    public bool Unhide(string key) => Save(Settings with { Hidden = [.. Settings.Hidden.Where(h => h.Key != key)] });

    private bool Save(CommandBarSettings settings)
    {
        bool saved = Persist(settings);
        SettingsError = saved ? null : "Save failed";
        Changed?.Invoke();
        return saved;
    }

    private bool Persist(CommandBarSettings settings)
    {
        if (_context is null) return false;
        try { _context.Settings.Save(settings); }
        catch (Exception ex)
        {
            Log.Warn("Command bar: saving settings failed", ex);
            return false;
        }
        Settings = settings;
        return true;
    }

    // The shortcut: Ctrl+Alt+Space by default (Travis's pick), changeable in Settings › Shortcuts.

    private void Summon()
    {
        if (_capturing)
            return;
        if (ShellOn())
        {
            // The shortcut, the bar's Search icon or the Radial menu: a second press closes it. A press on the bar's icon
            // has already closed it as a press outside, a moment before the icon answers.
            if (_spotlight is { IsOpen: true } open)
                open.Dismiss(giveBack: true);
            else if (Reopens(_spotlight?.ClosedByPressAt, Environment.TickCount64))
                OpenSpotlight(null);
            return;
        }
        _context?.SummonIslandPage(TileKey);
    }

    /// <summary>A press that closed Spotlight this recently and then reached Search's icon was meant to close it.</summary>
    internal const long ToggleWindowMs = 400;

    /// <summary>Whether a summon opens Spotlight: always, unless a press outside closed it within <see cref="ToggleWindowMs"/>.</summary>
    internal static bool Reopens(long? closedByPressAt, long now) => closedByPressAt is not { } at || now - at > ToggleWindowMs;

    /// <summary>
    /// Whether the macOS shell is on: Search then opens as Spotlight, its own window, in place of the island's page. Set
    /// by the app from the macOS shell feature; off in tests unless they set it.
    /// </summary>
    public Func<bool> ShellOn { get; set; } = () => false;

    private SpotlightWindow? _spotlight;

    /// <summary>Spotlight's window, while it exists (tests never show it).</summary>
    internal SpotlightWindow? Spotlight => _spotlight;

    /// <summary>
    /// The window that was in front when Spotlight opened, while it shows: a copy pasted or a snippet inserted from it goes
    /// there. Null otherwise; the app hands it on as the island's paste target.
    /// </summary>
    public PasteTarget? SpotlightTarget => _spotlight is { IsOpen: true } open ? open.Target : null;

    private bool OpenSpotlight(string? text)
    {
        if (_context is null)
            return false;
        try
        {
            _spotlight ??= new SpotlightWindow(this);
            _spotlight.Open(text);
            return _spotlight.IsOpen;
        }
        catch (Exception ex)
        {
            Log.Warn("Spotlight: opening failed", ex);
            return false;
        }
    }

    /// <summary>
    /// Show in Finder: the folder that holds <paramref name="path"/>, in Finder while it runs (its own verb, in this
    /// process), else in Explorer with the item selected.
    /// </summary>
    internal Task Reveal(string path)
    {
        string folder = System.IO.Path.GetDirectoryName(path.TrimEnd(System.IO.Path.DirectorySeparatorChar, '/')) ?? path;
        if (_context is { } context && context.IsFeatureRunning(FinderFeature) && context.Activation.Route(["--" + FinderVerb, folder]))
            return Task.CompletedTask;
        (_pc ?? throw new InvalidOperationException("Not started")).Reveal(path);
        return Task.CompletedTask;
    }

    /// <summary>Finder's feature id and activation verb (Chippi.Features.Finder, which this project doesn't reference).</summary>
    internal const string FinderFeature = "finder", FinderVerb = "finder";

    public bool SetSpotlightPreview(bool on) => Save(Settings with { SpotlightPreview = on });

    public bool SetSpotlightModes(bool on) => Save(Settings with { SpotlightModes = on });

    /// <summary>Text the next open starts with instead of an empty field; taken once.</summary>
    private string? _pendingQuery;

    internal string? TakePendingQuery() { string? text = _pendingQuery; _pendingQuery = null; return text; }

    /// <summary>Summons Search with <paramref name="text"/> typed (another feature's shortcut, such as Find port).</summary>
    public bool SummonWith(string text)
    {
        if (_context is null || _capturing)
            return false;
        if (_page is { IsOpen: true } open)
        {
            // Already showing (Find port picked from Search itself): the field changes in place.
            open.Type(text);
            return _context.SummonIslandPage(TileKey);
        }
        if (ShellOn())
            return OpenSpotlight(text);
        _pendingQuery = text;
        if (_context.SummonIslandPage(TileKey))
            return true;
        _pendingQuery = null;
        return false;
    }

    public bool ChangeShortcut(KeyShortcut shortcut)
    {
        if (_context is null)
            return false;
        if (!shortcut.IsBindable)
        {
            ShortcutError = "Shortcut unavailable";
            Changed?.Invoke();
            return false;
        }
        if (!TryRegister(shortcut))
        {
            Changed?.Invoke();
            return false;
        }
        var previous = Settings.Shortcut;
        if (Persist(Settings with { Shortcut = shortcut }))
        {
            Changed?.Invoke();
            return true;
        }
        // The new chord was registered before saving to detect conflicts. Restore the saved chord on failure.
        bool restored = previous is not null && TryRegister(previous);
        if (!restored)
        {
            _hotkey?.Unregister(); // An unsaved chord must never remain active, even if rollback also failed.
        }
        ShortcutError = previous is not null && !restored ? "Save failed · Shortcut inactive" : "Save failed";
        Changed?.Invoke();
        return false;
    }

    /// <summary>Settings › Shortcuts with this shortcut's editor open in its row: it's recorded only there.</summary>
    public void EditShortcut() => _context?.EditShortcut(Descriptor.Name);

    public bool RemoveShortcut()
    {
        if (_context is null)
            return false;
        if (!Persist(Settings with { Shortcut = null }))
        {
            ShortcutError = "Save failed";
            Changed?.Invoke();
            return false;
        }
        _hotkey?.Unregister(); // still listed in Settings › Shortcuts, unset
        ShortcutError = null;
        Changed?.Invoke();
        return true;
    }

    /// <summary>While Settings records a shortcut, pressing ours doesn't open the Command bar.</summary>
    public void CaptureShortcut(bool capture) => _capturing = capture;

    /// <summary>The shortcut in the shell's list, set or not, from start to stop.</summary>
    private IHotkey CreateHotkey() => _createHotkey?.Invoke() ?? (_context ?? throw new InvalidOperationException("Not started")).Shortcuts.Add(Id, Descriptor.Name, new(() => Settings.Shortcut, k => ChangeShortcut(k) ? null : ShortcutError, () => RemoveShortcut()) { Icon = Descriptor.Icon });

    private bool TryRegister(KeyShortcut shortcut)
    {
        try
        {
            _hotkey ??= CreateHotkey();
            ShortcutError = _hotkey.Register(shortcut, Summon) ? null : _hotkey.Error ?? ShortcutService.InUse;
        }
        catch (Exception ex)
        {
            Log.Warn("Command bar: registering the shortcut failed", ex);
            ShortcutError = "Shortcut unavailable";
        }
        return ShortcutError is null;
    }
}
