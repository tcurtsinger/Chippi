// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Collections.Concurrent;
using System.Windows.Media;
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

/// <summary>Finder's items' pictures, from the shared reader (<see cref="Chippi.UI.Controls.ShellThumbnails"/>).</summary>
public sealed class FinderThumbnails : IThumbnails, IDisposable
{
    private readonly Chippi.UI.Controls.ShellThumbnails _shell = new("Finder thumbnails");

    public ImageSource? Cached(FinderItem item, int pixels) => _shell.Cached(item.Path, item.Modified, item.Size, pixels);

    public Task<ImageSource?> GetAsync(FinderItem item, int pixels, CancellationToken cancel) =>
        _shell.GetAsync(item.Path, item.Modified, item.Size, pixels, cancel);

    public void Dispose() => _shell.Dispose();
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
