// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop;

/// <summary>
/// A switch another feature shows under Settings › macOS shell (Finder's Open folders in Finder): the macOS shell's
/// project doesn't reference the feature, so the app hands it over.
/// </summary>
public sealed class ShellSwitch(string name, Func<bool> shown, Func<bool> on, Func<bool, string?> set)
{
    public string Name { get; } = name;

    /// <summary>Whether the row shows: its feature runs.</summary>
    public bool Shown => shown();

    public bool On => on();

    /// <summary>Turns it on or off: null when it did, else why not ("Save failed").</summary>
    public string? Set(bool value) => set(value);

    /// <summary>It turned on or off, or its feature started or stopped.</summary>
    public event Action? Changed;

    public void Raise() => Changed?.Invoke();
}
