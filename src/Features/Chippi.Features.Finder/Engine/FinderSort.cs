// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Runtime.InteropServices;

namespace Chippi.Features.Finder.Engine;

/// <summary>What the List view's columns sort by.</summary>
public enum SortColumn { Name, Modified, Size, Kind }

/// <summary>
/// The order the views show: folders first, then by the column, names compared as Explorer does ("File 2" before
/// "File 10"), ties broken by name so an order never shuffles.
/// </summary>
public static partial class FinderSort
{
    public static List<FinderItem> Sort(IEnumerable<FinderItem> items, SortColumn by, bool ascending, Func<FinderItem, string> kind)
    {
        var sorted = items.ToList();
        sorted.Sort((a, b) => Compare(a, b, by, ascending, kind));
        return sorted;
    }

    public static int Compare(FinderItem a, FinderItem b, SortColumn by, bool ascending, Func<FinderItem, string> kind)
    {
        if (a.IsFolder != b.IsFolder)
            return a.IsFolder ? -1 : 1;
        int order = by switch
        {
            SortColumn.Modified => a.Modified.CompareTo(b.Modified),
            SortColumn.Size => a.Size.CompareTo(b.Size),
            SortColumn.Kind => string.Compare(kind(a), kind(b), StringComparison.CurrentCultureIgnoreCase),
            _ => 0,
        };
        if (order == 0)
            order = Names(a.DisplayName, b.DisplayName);
        return ascending ? order : -order;
    }

    /// <summary>Explorer's own name order: digits compare as numbers.</summary>
    public static int Names(string a, string b) => StrCmpLogicalW(a, b);

    [LibraryImport("shlwapi.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int StrCmpLogicalW(string a, string b);
}

/// <summary>Back and Forward through the folders a window showed.</summary>
public sealed class FinderHistory
{
    private readonly Stack<string> _back = new(), _forward = new();

    public string? Current { get; private set; }

    public bool CanGoBack => _back.Count > 0;

    public bool CanGoForward => _forward.Count > 0;

    /// <summary>Goes to a new folder: what was forward is dropped. The same folder again changes nothing.</summary>
    public void Go(string location)
    {
        if (string.Equals(location, Current, StringComparison.OrdinalIgnoreCase))
            return;
        if (Current is not null)
            _back.Push(Current);
        _forward.Clear();
        Current = location;
    }

    public string? Back()
    {
        if (!CanGoBack)
            return null;
        _forward.Push(Current!);
        return Current = _back.Pop();
    }

    public string? Forward()
    {
        if (!CanGoForward)
            return null;
        _back.Push(Current!);
        return Current = _forward.Pop();
    }
}
