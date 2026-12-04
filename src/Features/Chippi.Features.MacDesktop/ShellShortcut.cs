// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.Core.Shortcuts;

namespace Chippi.Features.MacDesktop;

/// <summary>
/// One of the macOS shell's own shortcuts (Launchpad, Mission Control): listed in Settings › Shortcuts whether set or not,
/// none by default, and held only while the shell is on. With the shell off the chord is let go (still saved); with it on
/// again the saved chord is held again. A change while the shell is off is still registered once, so the editor can tell
/// a clash, then let go.
/// </summary>
internal sealed class ShellShortcut(MacDesktopModule module, string name, Func<MacDesktopSettings, KeyShortcut?> saved,
    Func<MacDesktopSettings, KeyShortcut?, MacDesktopSettings> with, Action run) : IDisposable
{
    private IHotkey? _key;

    /// <summary>The chord held now; null while the shell is off or none is set.</summary>
    public KeyShortcut? Held { get; private set; }

    /// <summary>Why the shortcut isn't active ("Shortcut in use"), or null.</summary>
    public string? Error { get; private set; }

    public string Name => name;

    public void Start(ModuleContext context, string icon)
    {
        _key = context.Shortcuts.Add(MacDesktopModule.Id, name, new(() => saved(module.Settings), Change, Remove) { Icon = icon });
        Held = null; // the module's Apply registers the saved chord while the shell is on
    }

    /// <summary>Holds the saved chord while the shell is on; lets it go otherwise.</summary>
    public void Sync()
    {
        var settings = module.Settings;
        if (!settings.IsMac || saved(settings) is not { } keys)
        {
            if (Held is not null)
                _key?.Unregister();
            Held = null;
            return;
        }
        if (!Equals(Held, keys))
            Held = Register(keys) ? keys : null;
    }

    private string? Change(KeyShortcut keys)
    {
        if (!keys.IsBindable)
            return "Shortcut unavailable";
        var previous = Held;
        if (!Register(keys)) // also the editor's check that no one else holds it
            return Error;
        try { _ = module.ApplyAsync(with(module.Settings, keys)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn($"{name}: saving the shortcut failed", ex);
            if (previous is null || !Register(previous))
                _key?.Unregister();
            Held = previous is not null && Error is null ? previous : null;
            Error = "Save failed";
            return Error;
        }
        Held = keys;
        Sync(); // let it go again while the shell is off: saved, not held
        module.RaiseChanged();
        return null;
    }

    private void Remove()
    {
        try { _ = module.ApplyAsync(with(module.Settings, null)); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Log.Warn($"{name}: removing the shortcut failed", ex);
            Error = "Save failed";
            module.RaiseChanged();
            return;
        }
        _key?.Unregister();
        Held = null;
        Error = null;
        module.RaiseChanged();
    }

    private bool Register(KeyShortcut keys)
    {
        try
        {
            Error = _key?.Register(keys, run) == true ? null : _key?.Error ?? ShortcutService.InUse;
        }
        catch (Exception ex)
        {
            Log.Warn($"{name}: registering the shortcut failed", ex);
            Error = "Shortcut unavailable";
        }
        return Error is null;
    }

    public void Dispose()
    {
        _key?.Dispose();
        _key = null;
        Held = null;
    }
}
