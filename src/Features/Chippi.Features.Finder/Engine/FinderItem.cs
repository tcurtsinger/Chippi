// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.IO.Enumeration;

namespace Chippi.Features.Finder.Engine;

/// <summary>One file or folder as a folder lists it: what the views show and sort by, read in one pass.</summary>
public sealed record FinderItem(string Path, string Name, bool IsFolder, long Size, DateTime Modified, FileAttributes Attributes)
{
    /// <summary>The extension with its dot, lower case; empty for a folder or a name without one.</summary>
    public string Extension => IsFolder ? "" : System.IO.Path.GetExtension(Name).ToLowerInvariant();

    /// <summary>A Recents entry or another shortcut: shown by its name without ".lnk".</summary>
    public string DisplayName => !IsFolder && Name.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? Name[..^4] : Name;

    public bool IsHidden => (Attributes & (FileAttributes.Hidden | FileAttributes.System)) != 0;

    public static FinderItem Of(string path)
    {
        var info = new FileInfo(path);
        if ((info.Attributes & FileAttributes.Directory) != 0)
        {
            var folder = new DirectoryInfo(path);
            return new(folder.FullName, folder.Name.Length > 0 ? folder.Name : folder.FullName, true, 0, folder.LastWriteTime, folder.Attributes);
        }
        return new(info.FullName, info.Name, false, info.Length, info.LastWriteTime, info.Attributes);
    }
}

/// <summary>A folder's items, as read: the list, or why it couldn't be read.</summary>
public sealed record FolderListing(string Path, IReadOnlyList<FinderItem> Items, string? Error = null);

/// <summary>Reads a folder's items in one pass: no extra call per item, so 5,000 items read in a few milliseconds.</summary>
public static class FolderReader
{
    public static FolderListing Read(string folder, bool showHidden, CancellationToken cancel = default)
    {
        try
        {
            var options = new EnumerationOptions
            {
                IgnoreInaccessible = true,
                RecurseSubdirectories = false,
                ReturnSpecialDirectories = false,
                AttributesToSkip = showHidden ? 0 : FileAttributes.Hidden | FileAttributes.System,
            };
            var items = new List<FinderItem>();
            var entries = new FileSystemEnumerable<FinderItem>(folder, (ref FileSystemEntry e) => new FinderItem(
                e.ToFullPath(), e.FileName.ToString(), e.IsDirectory, e.IsDirectory ? 0 : e.Length,
                e.LastWriteTimeUtc.LocalDateTime, e.Attributes), options);
            foreach (var item in entries)
            {
                cancel.ThrowIfCancellationRequested();
                items.Add(item);
            }
            return new(folder, items);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException or ArgumentException)
        {
            return new(folder, [], ex is UnauthorizedAccessException ? "Access denied" : "Read failed");
        }
    }

    public static Task<FolderListing> ReadAsync(string folder, bool showHidden, CancellationToken cancel = default) =>
        Task.Run(() => Read(folder, showHidden, cancel), cancel);
}
