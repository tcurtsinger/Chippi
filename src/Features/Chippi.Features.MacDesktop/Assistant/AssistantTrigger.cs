// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Input;
using Chippi.Core.Shortcuts;

namespace Chippi.Features.MacDesktop.Assistant;

/// <summary>
/// The Assistant shortcut's release, watched through the shell's input hub as Peek does (<c>PeekInput</c>): Windows' shortcut service owns
/// the chord, and this only sees the trigger key or a required modifier come up. It never keeps a key.
/// </summary>
internal sealed class AssistantRelease(Action<long> released) : IInputFilter
{
    private readonly Lock _gate = new();
    private KeyShortcut? _shortcut;
    private bool _held;
    private uint _modifiers;
    private long _press;

    public InputOrder Order => InputOrder.Triggers;
    public InputDevices Devices => InputDevices.Keyboard;
    public bool Pauses => false;

    public (long Press, bool Held) Current { get { lock (_gate) return (_press, _held); } }

    public void Configure(KeyShortcut? shortcut)
    {
        lock (_gate) { _shortcut = shortcut; _held = false; _modifiers = 0; _press++; }
    }

    public bool Key(in KeyInput key)
    {
        long? release = null;
        lock (_gate)
        {
            if (_shortcut is not { } shortcut)
                return false;
            uint bit = ModifierBit(key.Vk);
            _modifiers = key.Down ? _modifiers | bit : _modifiers & ~bit;
            if (key.Vk == shortcut.Key && key.Down && !key.WasDown)
            {
                _held = true;
                _press++;
            }
            else if (!key.Down && _held && (key.Vk == shortcut.Key || RequiredModifierReleased(shortcut.Modifiers, bit)))
            {
                _held = false;
                release = _press;
            }
        }
        if (release is { } press)
            released(press);
        return false;
    }

    private bool RequiredModifierReleased(ShortcutModifiers required, uint bit)
    {
        var (modifier, mask) = bit switch
        {
            1 or 2 => (ShortcutModifiers.Shift, 3u),
            4 or 8 => (ShortcutModifiers.Control, 12u),
            16 or 32 => (ShortcutModifiers.Alt, 48u),
            64 or 128 => (ShortcutModifiers.Windows, 192u),
            _ => ((ShortcutModifiers)0, 0u),
        };
        return mask != 0 && (required & modifier) != 0 && (_modifiers & mask) == 0;
    }

    private static uint ModifierBit(uint key) => key switch
    {
        0x10 or 0xA0 => 1, 0xA1 => 2, 0x11 or 0xA2 => 4, 0xA3 => 8, 0x12 or 0xA4 => 16, 0xA5 => 32, 0x5B => 64, 0x5C => 128, _ => 0,
    };

    public bool Mouse(in MouseInput mouse) => false;

    public void InputReset(InputDevices devices)
    {
        if (!devices.HasFlag(InputDevices.Keyboard))
            return;
        long? release = null;
        lock (_gate)
        {
            if (_held)
                release = _press;
            _held = false;
            _modifiers = 0;
        }
        if (release is { } press)
            released(press);
    }
}

/// <summary>
/// Tap or hold, from the shortcut's press and the hub's release: released within <see cref="AssistantRules.TapLimit"/> opens typing; still held
/// then starts listening, and the release sends. A release of an older press never ends a newer hold. Runs on the UI thread; the timer and the
/// key state are injected, so it's tested without keys or time.
/// </summary>
internal sealed class AssistantTrigger(Func<(long Press, bool Held)> current, Func<TimeSpan, Action, IDisposable> after, Action tap, Action hold, Action release)
{
    private long _press;
    private bool _listening;
    private IDisposable? _deciding;

    /// <summary>The shortcut's press (WM_HOTKEY).</summary>
    public void Pressed()
    {
        var now = current();
        Reset();
        if (!now.Held) // let go before the press reached the UI thread: a tap
        {
            tap();
            return;
        }
        _press = now.Press;
        _deciding = after(AssistantRules.TapLimit, () =>
        {
            _deciding = null;
            if (current() is { Held: true } still && still.Press == _press)
            {
                _listening = true;
                hold();
            }
        });
    }

    /// <summary>The hub saw the press <paramref name="press"/> end (posted to the UI thread).</summary>
    public void Released(long press)
    {
        if (press != _press || press == 0)
            return;
        if (_deciding is not null)
        {
            Reset();
            tap();
        }
        else if (_listening)
        {
            Reset();
            release();
        }
    }

    /// <summary>The notch closed (Esc, a press outside): a later release does nothing.</summary>
    public void Reset()
    {
        _deciding?.Dispose();
        _deciding = null;
        _listening = false;
        _press = 0;
    }
}
