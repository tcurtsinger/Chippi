// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Media;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.Clock.Engine;

/// <summary>What a ring plays. Tests fake it; dev profiles get <see cref="SilentClockSound"/>. Never routed through the Sound feature's devices.</summary>
public interface IClockSound
{
    /// <summary>Loops <paramref name="sound"/> (one of <see cref="ClockSounds.All"/>) until <see cref="Stop"/>.</summary>
    void Play(string sound);

    void Stop();
}

/// <summary>Plays nothing: dev profiles and tests.</summary>
public sealed class SilentClockSound : IClockSound
{
    public static SilentClockSound Instance { get; } = new();

    public void Play(string sound) { }

    public void Stop() { }
}

/// <summary>Windows' own alarm sounds (C:\Windows\Media\AlarmNN.wav), looped on the default output.</summary>
public sealed class WindowsClockSound : IClockSound
{
    private SoundPlayer? _player;

    public void Play(string sound)
    {
        Stop();
        if (!ClockSounds.All.Contains(sound))
            sound = ClockSounds.Default;
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", sound + ".wav");
        if (!File.Exists(path))
        {
            Log.Warn($"Clock: {path} is missing");
            return;
        }
        try
        {
            _player = new SoundPlayer(path);
            _player.PlayLooping();
        }
        catch (Exception ex) when (ex is InvalidOperationException or IOException or TimeoutException)
        {
            Log.Warn("Clock: playing the alarm failed", ex);
            _player = null;
        }
    }

    public void Stop()
    {
        _player?.Stop();
        _player?.Dispose();
        _player = null;
    }
}
