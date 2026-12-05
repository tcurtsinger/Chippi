// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Modules;

namespace Chippi.Features.Scratchpad;

/// <summary>
/// The one session per notes store that Scratchpad (the island page and Settings) and the Notes app share: the first feature to start
/// opens it, the last to stop saves and closes it. Two sessions on one store would each save over the other's notes.
/// </summary>
public sealed class ScratchpadSessions
{
    /// <summary>The app's: both features' default constructors use it.</summary>
    public static ScratchpadSessions Shared { get; } = new();

    private readonly Lock _gate = new();
    private readonly Dictionary<string, (ScratchpadSession Session, int Users)> _open = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The notes store's file: Scratchpad's data folder, whichever feature asks.</summary>
    public static string StorePath(ModuleContext context) =>
        Path.Combine(Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(context.DataDirectory)) ?? context.DataDirectory, "scratchpad", "notes.db");

    /// <summary>The session on <paramref name="key"/>'s store, opening it with <paramref name="open"/> when no one holds it yet.</summary>
    public Lease Acquire(string key, Func<IScratchpadStore> open, TimeProvider? time = null)
    {
        lock (_gate)
        {
            if (_open.TryGetValue(key, out var held))
            {
                _open[key] = (held.Session, held.Users + 1);
                return new Lease(this, key, held.Session);
            }
            var session = new ScratchpadSession(open, time);
            _open[key] = (session, 1);
            return new Lease(this, key, session);
        }
    }

    private ValueTask Release(string key, ScratchpadSession session)
    {
        lock (_gate)
        {
            if (!_open.TryGetValue(key, out var held) || !ReferenceEquals(held.Session, session))
                return ValueTask.CompletedTask;
            if (held.Users > 1)
            {
                _open[key] = (session, held.Users - 1);
                return ValueTask.CompletedTask;
            }
            _open.Remove(key);
        }
        return session.DisposeAsync();
    }

    /// <summary>One feature's hold on a session; disposing it twice lets go once.</summary>
    public sealed class Lease(ScratchpadSessions owner, string key, ScratchpadSession session) : IAsyncDisposable
    {
        private int _released;

        public ScratchpadSession Session { get; } = session;

        public ValueTask DisposeAsync() => Interlocked.Exchange(ref _released, 1) == 0 ? owner.Release(key, Session) : ValueTask.CompletedTask;
    }
}
