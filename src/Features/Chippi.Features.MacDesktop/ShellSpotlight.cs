// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Shortcuts;

namespace Chippi.Features.MacDesktop;

/// <summary>
/// Settings › macOS shell › Spotlight: Search's shortcut (read-only, with Edit) and its Preview pane and Modes switches.
/// The macOS shell's project doesn't reference Search, so the app hands them over, as it does Finder's switch.
/// </summary>
public sealed class ShellSpotlight(Func<bool> shown, Func<KeyShortcut?> keys, Func<string?> error, Action edit, ShellSwitch preview, ShellSwitch modes)
{
    /// <summary>Whether the section shows: Search runs.</summary>
    public bool Shown => shown();

    public KeyShortcut? Keys => keys();

    /// <summary>Why the shortcut isn't active ("Shortcut in use"), or null.</summary>
    public string? Error => error();

    /// <summary>Settings › Shortcuts, with Search's row open.</summary>
    public void Edit() => edit();

    public ShellSwitch Preview { get; } = preview;

    public ShellSwitch Modes { get; } = modes;

    /// <summary>Search started or stopped, or its settings changed.</summary>
    public event Action? Changed;

    public void Raise()
    {
        Preview.Raise();
        Modes.Raise();
        Changed?.Invoke();
    }
}
