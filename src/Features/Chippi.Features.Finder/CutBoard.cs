// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Clipboard;

namespace Chippi.Features.Finder;

/// <summary>
/// Cut, shared by every Finder window: the files a Cut wrote to the clipboard, held only while that write is still the
/// clipboard's latest copy. The hub never reports Chippi's own writes to a listener, so any copy it reports after the Cut
/// (in Explorer, anywhere) ends it, and a paste of those same files then copies. A paste that moved them ends it too; a
/// cancelled or failed move keeps it.
/// </summary>
public sealed class CutBoard(IClipboardHub clipboard)
{
    private readonly Lock _gate = new();
    private HashSet<string>? _paths;
    private IDisposable? _listening;
    private int _cuts;

    /// <summary>The cut changed: windows dim or undim the items.</summary>
    public event Action? Changed;

    public IClipboardHub Clipboard => clipboard;

    /// <summary>Writes the files and holds them as cut once the write succeeded.</summary>
    public async Task<ClipStatus> CutAsync(IReadOnlyList<string> paths)
    {
        int cut;
        lock (_gate)
        {
            EndLocked();
            cut = ++_cuts;
            // Listen before the write, so no copy made after it can slip by unheard.
            _listening = clipboard.Listen(_ => End(cut));
        }
        var status = await clipboard.WriteAsync(ClipContent.FromFiles(paths));
        lock (_gate)
        {
            if (cut != _cuts)
                return status; // something newer happened while the write ran
            if (status == ClipStatus.Ok && _listening is not null) // not ended by a copy made during the write
                _paths = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            else
                EndLocked();
        }
        Changed?.Invoke();
        return status;
    }

    /// <summary>A Copy in Finder writes over the cut.</summary>
    public async Task<ClipStatus> CopyAsync(IReadOnlyList<string> paths)
    {
        End();
        return await clipboard.WriteAsync(ClipContent.FromFiles(paths));
    }

    public bool Holds(string path)
    {
        lock (_gate)
            return _paths?.Contains(path) == true;
    }

    /// <summary>Whether pasting <paramref name="files"/> moves them: they're exactly what the latest Cut wrote.</summary>
    public bool Moves(IReadOnlyList<string> files)
    {
        lock (_gate)
            return _paths is { } paths && files.Count == paths.Count && files.All(paths.Contains);
    }

    /// <summary>The cut files were moved: the cut is over.</summary>
    public void Pasted() => End();

    private void End(int? cut = null)
    {
        bool ended;
        lock (_gate)
        {
            if (cut is { } which && which != _cuts)
                return;
            ended = _paths is not null || _listening is not null;
            EndLocked();
        }
        if (ended)
            Changed?.Invoke();
    }

    private void EndLocked()
    {
        _paths = null;
        _listening?.Dispose();
        _listening = null;
    }
}
