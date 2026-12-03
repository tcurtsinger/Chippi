// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Clipboard;

namespace Chippi.Features.Finder;

/// <summary>
/// Cut, as Windows does it, shared by every Finder window. Cut writes the files with "Preferred DropEffect" set to move
/// (as Explorer's Cut); a paste moves only when the clipboard it reads still says move, so a later copy of the same files
/// (Explorer, Shelf, Clipboard history) copies, and a cut in Explorer moves when pasted here. The board itself only holds
/// which items show dimmed: the latest cut, until a copy elsewhere or the move of that same cut ends it.
/// </summary>
public sealed class CutBoard(IClipboardHub clipboard)
{
    private readonly Lock _gate = new();
    private HashSet<string>? _paths;
    private IDisposable? _listening;
    private int _cuts;

    /// <summary>The dimmed items changed.</summary>
    public event Action? Changed;

    public IClipboardHub Clipboard => clipboard;

    public async Task<ClipStatus> CutAsync(IReadOnlyList<string> paths)
    {
        int cut;
        lock (_gate)
        {
            EndLocked();
            cut = ++_cuts;
            // A copy another app makes undims them (the hub never reports Chippi's own writes; those are caught at paste).
            _listening = clipboard.Listen(_ => End(cut));
        }
        var status = await clipboard.WriteAsync(ClipContent.FromFiles(paths) with { Cut = true });
        lock (_gate)
        {
            if (cut != _cuts)
                return status;
            if (status == ClipStatus.Ok && _listening is not null)
                _paths = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
            else
                EndLocked();
        }
        Changed?.Invoke();
        return status;
    }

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

    /// <summary>
    /// <paramref name="moved"/> were moved by a paste. The dimming ends only if the clipboard still holds that same cut: a
    /// move that finishes after another window cut something else leaves the newer cut alone.
    /// </summary>
    public async Task MovedAsync(IReadOnlyList<string> moved)
    {
        var read = await clipboard.ReadAsync();
        if (read.Content is { Cut: true, Files: { } files } && Same(files, moved))
            End();
    }

    private static bool Same(IReadOnlyList<string> a, IReadOnlyList<string> b) =>
        a.Count == b.Count && a.ToHashSet(StringComparer.OrdinalIgnoreCase).SetEquals(b);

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
