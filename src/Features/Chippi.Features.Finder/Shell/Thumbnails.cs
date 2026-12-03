// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Collections.Concurrent;
using System.Windows.Media;
using Chippi.Core.Diagnostics;
using Chippi.Features.Finder.Engine;

namespace Chippi.Features.Finder.Shell;

/// <summary>Windows' own pictures of files: thumbnails and icons, read off the UI thread. Tests pass a fake.</summary>
public interface IThumbnails
{
    /// <summary>The picture already read, if any: a view shows it at once instead of a placeholder.</summary>
    ImageSource? Cached(FinderItem item, int pixels);

    /// <summary>Reads the picture; null when Windows has none. Cancelled when the item scrolls away before its turn.</summary>
    Task<ImageSource?> GetAsync(FinderItem item, int pixels, CancellationToken cancel);
}

/// <summary>
/// Reads Shell pictures (<c>IShellItemImageFactory</c>) on two STA threads of its own. The newest request goes first, so
/// what scrolled into view loads before what scrolled past; a cancelled one is skipped. The last 2,000 are kept.
/// </summary>
public sealed class ShellThumbnails : IThumbnails, IDisposable
{
    private const int Workers = 2, Kept = 2000;

    private readonly Lock _gate = new();
    private readonly LinkedList<Request> _queue = new(); // newest first
    private readonly SemaphoreSlim _ready = new(0);
    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new();
    private readonly ConcurrentQueue<string> _order = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Thread> _threads = [];

    public ShellThumbnails()
    {
        for (int i = 0; i < Workers; i++)
        {
            var thread = new Thread(Work) { IsBackground = true, Name = $"Finder thumbnails {i + 1}" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            _threads.Add(thread);
        }
    }

    private static string Key(FinderItem item, int pixels) => $"{item.Path}|{item.Modified.Ticks}|{item.Size}|{pixels}";

    public ImageSource? Cached(FinderItem item, int pixels) => _cache.TryGetValue(Key(item, pixels), out var image) ? image : null;

    public Task<ImageSource?> GetAsync(FinderItem item, int pixels, CancellationToken cancel)
    {
        string key = Key(item, pixels);
        if (_cache.TryGetValue(key, out var cached))
            return Task.FromResult(cached);
        var request = new Request(item.Path, pixels, key, cancel, new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_gate)
            _queue.AddFirst(request);
        _ready.Release();
        return request.Done.Task;
    }

    private void Work()
    {
        while (!_stop.IsCancellationRequested)
        {
            try { _ready.Wait(_stop.Token); }
            catch (OperationCanceledException) { return; }
            Request? next;
            lock (_gate)
            {
                next = _queue.First?.Value;
                if (next is not null)
                    _queue.RemoveFirst();
            }
            if (next is null)
                continue;
            if (next.Cancel.IsCancellationRequested)
            {
                next.Done.TrySetCanceled(next.Cancel);
                continue;
            }
            ImageSource? image = null;
            try { image = ShellNative.Image(next.Path, next.Pixels, iconOnly: false); }
            catch (Exception ex) { Log.Warn("Finder: reading a picture failed", ex); }
            if (_cache.TryAdd(next.Key, image))
            {
                _order.Enqueue(next.Key);
                while (_order.Count > Kept && _order.TryDequeue(out string? old))
                    _cache.TryRemove(old, out _);
            }
            next.Done.TrySetResult(image);
        }
    }

    public void Dispose()
    {
        _stop.Cancel();
        lock (_gate)
        {
            foreach (var request in _queue)
                request.Done.TrySetCanceled();
            _queue.Clear();
        }
    }

    private sealed record Request(string Path, int Pixels, string Key, CancellationToken Cancel, TaskCompletionSource<ImageSource?> Done);
}

/// <summary>What kind of file an item is, as Explorer names it ("PNG File"). Tests pass a fake.</summary>
public interface IKinds
{
    string Of(FinderItem item);
}

/// <summary>Kinds from the Shell, by extension, read once each: 5,000 items of a dozen kinds cost a dozen calls.</summary>
public sealed class ShellKinds : IKinds
{
    private readonly ConcurrentDictionary<string, string> _names = new(StringComparer.OrdinalIgnoreCase);

    public string Of(FinderItem item)
    {
        if (item.IsFolder)
            return "Folder";
        return _names.GetOrAdd(item.Extension, extension =>
        {
            var info = new ShellNative.ShFileInfo();
            string name = "file" + extension;
            if (ShellNative.SHGetFileInfo(name, ShellNative.FILE_ATTRIBUTE_NORMAL, ref info, (uint)System.Runtime.InteropServices.Marshal.SizeOf<ShellNative.ShFileInfo>(),
                    ShellNative.SHGFI_TYPENAME | ShellNative.SHGFI_USEFILEATTRIBUTES) != 0 && !string.IsNullOrEmpty(info.TypeName))
                return info.TypeName;
            return extension.Length > 1 ? $"{extension[1..].ToUpperInvariant()} File" : "File";
        });
    }
}
