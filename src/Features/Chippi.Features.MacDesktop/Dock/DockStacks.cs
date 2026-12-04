// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// The dock's stacks, pure: which folders, what each shows and in what order, and the edits Settings and the dock make.
/// Reading a folder never changes it; a stack opens, sorts and drags files out, and never deletes anything.
/// </summary>
public static class DockStacks
{
    /// <summary>How many files a stack shows.</summary>
    public const int Shown = 12;

    /// <summary>The stacks to show: the saved ones, or Downloads until the user changes them.</summary>
    public static IReadOnlyList<DockStack> Of(MacDesktopSettings settings, string downloads) => settings.Stacks ?? [new DockStack(downloads)];

    /// <summary>A stack's tile key, the same for the same folder however it's written.</summary>
    public static string Key(string folder) => "stack:" + Normal(folder).ToUpperInvariant();

    public static string Normal(string folder)
    {
        try { return Path.TrimEndingDirectorySeparator(Path.GetFullPath(folder)); }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException) { return folder.TrimEnd(Path.DirectorySeparatorChar); }
    }

    public static bool Same(string a, string b) => string.Equals(Normal(a), Normal(b), StringComparison.OrdinalIgnoreCase);

    /// <summary>The folder's name, as its tile and its stack's header call it.</summary>
    public static string Name(string folder)
    {
        string normal = Normal(folder);
        string name = Path.GetFileName(normal);
        return name.Length > 0 ? name : normal;
    }

    /// <summary>Adds <paramref name="folder"/> at the end, once.</summary>
    public static IReadOnlyList<DockStack> Add(IReadOnlyList<DockStack> stacks, string folder) =>
        stacks.Any(s => Same(s.Folder, folder)) ? stacks : [.. stacks, new DockStack(Normal(folder))];

    public static IReadOnlyList<DockStack> Remove(IReadOnlyList<DockStack> stacks, string folder) =>
        [.. stacks.Where(s => !Same(s.Folder, folder))];

    /// <summary>The stack for <paramref name="folder"/> changed by <paramref name="change"/>; the others as they were.</summary>
    public static IReadOnlyList<DockStack> Change(IReadOnlyList<DockStack> stacks, string folder, Func<DockStack, DockStack> change) =>
        [.. stacks.Select(s => Same(s.Folder, folder) ? change(s) : s)];

    /// <summary>One entry of a stack: a file or a folder in it.</summary>
    public sealed record Entry(string Path, string Name, bool IsFolder, DateTime Added, DateTime Modified, long Size)
    {
        public string Extension => IsFolder ? "" : System.IO.Path.GetExtension(Name);
    }

    /// <summary>
    /// What <paramref name="folder"/> shows: its newest <paramref name="count"/> files and folders in <paramref name="sort"/>'s
    /// order, without hidden or system ones or downloads still arriving. Empty when the folder can't be read.
    /// </summary>
    public static IReadOnlyList<Entry> Read(string folder, StackSort sort, int count = Shown)
    {
        List<Entry> entries;
        try
        {
            entries = [.. new DirectoryInfo(folder).EnumerateFileSystemInfos()
                .Where(Listed)
                .Select(i => new Entry(i.FullName, i.Name, i is DirectoryInfo, Added(i), i.LastWriteTimeUtc, i is FileInfo f ? f.Length : 0))];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return [];
        }
        // The newest first, whatever the order: sorting by name or kind reorders those, it never swaps in older files.
        return [.. Sort(Sort(entries, StackSort.DateAdded).Take(count), sort)];
    }

    public static IEnumerable<Entry> Sort(IEnumerable<Entry> entries, StackSort sort) => sort switch
    {
        StackSort.Name => entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
        StackSort.Kind => entries.OrderBy(e => e.IsFolder ? 0 : 1).ThenBy(e => e.Extension, StringComparer.OrdinalIgnoreCase).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
        _ => entries.OrderByDescending(e => e.Added).ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
    };

    /// <summary>When it came into the folder, as near as Windows says: made there, or last written, whichever is later.</summary>
    private static DateTime Added(FileSystemInfo info) => info.CreationTimeUtc > info.LastWriteTimeUtc ? info.CreationTimeUtc : info.LastWriteTimeUtc;

    private static bool Listed(FileSystemInfo info) =>
        (info.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0
        && !info.Name.EndsWith(".crdownload", StringComparison.OrdinalIgnoreCase)
        && !info.Name.EndsWith(".partial", StringComparison.OrdinalIgnoreCase)
        && !info.Name.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase)
        && !info.Name.Equals("desktop.ini", StringComparison.OrdinalIgnoreCase);

    /// <summary>The stack's header line: its order in a word or two.</summary>
    public static string SortName(StackSort sort) => sort switch { StackSort.Name => "By name", StackSort.Kind => "By kind", _ => "Newest first" };

    /// <summary>
    /// Folders dropped on the dock's right side that a stack can be made of: only folders, none already a stack. Null when
    /// the drop holds anything else, so a file dropped there isn't taken for a folder.
    /// </summary>
    public static IReadOnlyList<string>? Addable(IReadOnlyList<string> dropped, IReadOnlyList<DockStack> stacks, Func<string, bool> isFolder)
    {
        if (dropped.Count == 0 || !dropped.All(isFolder))
            return null;
        return [.. dropped.Where(d => !stacks.Any(s => Same(s.Folder, d))).Distinct(StringComparer.OrdinalIgnoreCase)];
    }
}
