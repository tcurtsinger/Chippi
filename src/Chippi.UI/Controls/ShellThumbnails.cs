// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Core.Diagnostics;

namespace Chippi.UI.Controls;

/// <summary>
/// Windows' own pictures of files (<c>IShellItemImageFactory</c>): thumbnails, else icons, read on two STA threads of its
/// own. The newest request goes first, so what came into view loads before what went past; a cancelled one is skipped.
/// The last 2,000 are kept, keyed by path, change time, size and pixels. Finder and the dock's stacks share it.
/// </summary>
public sealed class ShellThumbnails : IDisposable
{
    private const int Workers = 2, Kept = 2000;

    private readonly Lock _gate = new();
    private readonly LinkedList<Request> _queue = new(); // newest first
    private readonly SemaphoreSlim _ready = new(0);
    private readonly ConcurrentDictionary<string, ImageSource?> _cache = new();
    private readonly ConcurrentQueue<string> _order = new();
    private readonly CancellationTokenSource _stop = new();

    public ShellThumbnails(string name = "Shell thumbnails")
    {
        for (int i = 0; i < Workers; i++)
        {
            var thread = new Thread(Work) { IsBackground = true, Name = $"{name} {i + 1}" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
    }

    private static string Key(string path, DateTime modified, long size, int pixels) => $"{path}|{modified.Ticks}|{size}|{pixels}";

    /// <summary>The picture already read, if any: a view shows it at once instead of a placeholder.</summary>
    public ImageSource? Cached(string path, DateTime modified, long size, int pixels) =>
        _cache.TryGetValue(Key(path, modified, size, pixels), out var image) ? image : null;

    /// <summary>Reads the picture; null when Windows has none. Cancelled when it's no longer wanted before its turn.</summary>
    public Task<ImageSource?> GetAsync(string path, DateTime modified, long size, int pixels, CancellationToken cancel)
    {
        string key = Key(path, modified, size, pixels);
        if (_cache.TryGetValue(key, out var cached))
            return Task.FromResult(cached);
        var request = new Request(path, pixels, key, cancel, new TaskCompletionSource<ImageSource?>(TaskCreationOptions.RunContinuationsAsynchronously));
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
            try { image = ShellPictures.Read(next.Path, next.Pixels, iconOnly: false); }
            catch (Exception ex) { Log.Warn("Reading a file's picture failed", ex); }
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

/// <summary>One Shell picture of a file, read on the calling (STA) thread.</summary>
public static class ShellPictures
{
    private const uint SIIGBF_RESIZETOFIT = 0x0, SIIGBF_BIGGERSIZEOK = 0x1, SIIGBF_ICONONLY = 0x4;

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        [PreserveSig] int BindToHandler(nint bindContext, in Guid handler, in Guid riid, out nint result);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(Size32 size, uint flags, out nint bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly record struct Size32(int Width, int Height);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, in Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);

    /// <summary>The Shell's picture of <paramref name="path"/> at <paramref name="pixels"/>: its thumbnail, else its icon.</summary>
    public static BitmapSource? Read(string path, int pixels, bool iconOnly)
    {
        if (SHCreateItemFromParsingName(path, 0, typeof(IShellItem).GUID, out object item) != 0)
            return null;
        try
        {
            var factory = (IShellItemImageFactory)item;
            uint flags = SIIGBF_BIGGERSIZEOK | (iconOnly ? SIIGBF_ICONONLY : SIIGBF_RESIZETOFIT);
            if (factory.GetImage(new Size32(pixels, pixels), flags, out nint bitmap) != 0 || bitmap == 0)
                return null;
            try { return Pixels(bitmap, pixels); }
            finally { DeleteObject(bitmap); }
        }
        catch (InvalidCastException) { return null; }
        catch (COMException) { return null; }
        finally { Marshal.FinalReleaseComObject(item); }
    }

    private static BitmapSource? Pixels(nint bitmap, int pixels)
    {
        if (GetObject(bitmap, Marshal.SizeOf<Bitmap>(), out var shape) == 0 || shape.Width <= 0 || shape.Height == 0)
            return null;
        int width = shape.Width, height = (int)Math.Abs((long)shape.Height);
        if (width > 4096 || height > 4096)
            return null;
        var info = new BitmapInfo { Header = new BitmapInfoHeader { Size = (uint)Marshal.SizeOf<BitmapInfoHeader>(), Width = width, Height = -height, Planes = 1, BitCount = 32 } };
        byte[] bytes = new byte[width * height * 4];
        nint screen = GetDC(0);
        try { if (GetDIBits(screen, bitmap, 0, (uint)height, bytes, ref info, 0) != height) return null; }
        finally { ReleaseDC(0, screen); }
        bool alpha = false;
        for (int i = 3; i < bytes.Length && !alpha; i += 4) alpha = bytes[i] != 0;
        if (!alpha)
            for (int i = 3; i < bytes.Length; i += 4) bytes[i] = 255;
        else if (IconPixels.IsStraight(bytes))
            IconPixels.Premultiply(bytes); // Windows hands pictures over with straight alpha; WPF draws premultiplied
        BitmapSource image = BitmapSource.Create(width, height, 96, 96, PixelFormats.Pbgra32, null, bytes, width * 4);
        // A picture bigger than asked (BIGGERSIZEOK) is scaled down once, here, not on every frame.
        double scale = Math.Min(1, (double)pixels / Math.Max(width, height));
        if (scale < 0.99)
            image = new TransformedBitmap(image, new ScaleTransform(scale, scale));
        image.Freeze();
        return image;
    }

    [StructLayout(LayoutKind.Sequential)] private struct Bitmap { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public nint Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfoHeader { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPelsPerMeter, YPelsPerMeter; public uint ClrUsed, ClrImportant; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo { public BitmapInfoHeader Header; public uint Color; }

    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint bitmap, int size, out Bitmap result);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] bits, ref BitmapInfo info, uint usage);
    [DllImport("gdi32.dll")] [return: MarshalAs(UnmanagedType.Bool)] private static extern bool DeleteObject(nint value);
    [DllImport("user32.dll")] private static extern nint GetDC(nint window);
    [DllImport("user32.dll")] private static extern int ReleaseDC(nint window, nint dc);
}
