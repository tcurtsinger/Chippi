// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;

namespace Chippi.Features.Finder.Engine;

/// <summary>A sidebar section.</summary>
public enum SidebarSection { Favorites, Cloud, Locations }

/// <summary>What a sidebar row is: its glyph and what a press does.</summary>
public enum SidebarKind { Recents, Home, Desktop, Documents, Downloads, Pictures, Music, Videos, Added, OneDrive, Drive, RemovableDrive, Network }

/// <summary>One sidebar row: a place to open, and for a drive its free space.</summary>
public sealed record SidebarEntry(SidebarSection Section, SidebarKind Kind, string Name, string Path, long? Free = null)
{
    public bool CanEject => Kind == SidebarKind.RemovableDrive;

    /// <summary>Added by the user: right click removes it.</summary>
    public bool CanRemove => Kind == SidebarKind.Added;

    /// <summary>A place Finder doesn't list itself; it opens in Explorer.</summary>
    public bool OpensInExplorer => Kind == SidebarKind.Network;
}

/// <summary>A drive as the sidebar needs it.</summary>
public sealed record DriveSummary(string Root, string Label, bool Removable, long Free);

/// <summary>Where the sidebar's places are on this PC. Tests pass their own.</summary>
public interface IPlaces
{
    string? Folder(SidebarKind kind);

    IReadOnlyList<DriveSummary> Drives();
}

/// <summary>The sidebar: Favorites, OneDrive when it's there, then Locations.</summary>
public static class Sidebar
{
    public const string NetworkPath = "shell:NetworkPlacesFolder";

    private static readonly (SidebarKind Kind, string Name)[] Favorites =
    [
        (SidebarKind.Recents, "Recents"), (SidebarKind.Home, "Home"), (SidebarKind.Desktop, "Desktop"),
        (SidebarKind.Documents, "Documents"), (SidebarKind.Downloads, "Downloads"), (SidebarKind.Pictures, "Pictures"),
        (SidebarKind.Music, "Music"), (SidebarKind.Videos, "Videos"),
    ];

    public static IReadOnlyList<SidebarEntry> Build(IPlaces places, IEnumerable<string> added)
    {
        var rows = new List<SidebarEntry>();
        foreach (var (kind, name) in Favorites)
            if (places.Folder(kind) is { } path)
                rows.Add(new(SidebarSection.Favorites, kind, name, path));
        foreach (string path in added)
            if (!rows.Any(r => Same(r.Path, path)))
                rows.Add(new(SidebarSection.Favorites, SidebarKind.Added, DisplayName(path), path));
        if (places.Folder(SidebarKind.OneDrive) is { } cloud)
            rows.Add(new(SidebarSection.Cloud, SidebarKind.OneDrive, "OneDrive", cloud));
        foreach (var drive in places.Drives())
            rows.Add(new(SidebarSection.Locations, drive.Removable ? SidebarKind.RemovableDrive : SidebarKind.Drive,
                drive.Label, drive.Root, drive.Free));
        rows.Add(new(SidebarSection.Locations, SidebarKind.Network, "Network", NetworkPath));
        return rows;
    }

    /// <summary>The row a folder belongs under: its own, else the drive it's on.</summary>
    public static SidebarEntry? Lit(IReadOnlyList<SidebarEntry> rows, string? folder)
    {
        if (folder is null)
            return null;
        if (rows.FirstOrDefault(r => Same(r.Path, folder)) is { } own)
            return own;
        string? root = folder.StartsWith(@"\\", StringComparison.Ordinal) ? null : Path.GetPathRoot(folder);
        return string.IsNullOrEmpty(root) ? null
            : rows.FirstOrDefault(r => r.Kind is SidebarKind.Drive or SidebarKind.RemovableDrive && Same(r.Path, root));
    }

    public static bool Same(string a, string b) =>
        string.Equals(a.TrimEnd('\\'), b.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    public static string DisplayName(string path)
    {
        string trimmed = path.TrimEnd('\\');
        string name = Path.GetFileName(trimmed);
        return name.Length > 0 ? name : path;
    }

    /// <summary>A folder dropped on the sidebar: added once, never over a place already there.</summary>
    public static IReadOnlyList<string> Add(IReadOnlyList<string> added, string folder, IReadOnlyList<SidebarEntry> rows) =>
        rows.Any(r => Same(r.Path, folder)) ? added : [.. added, folder];

    public static IReadOnlyList<string> Remove(IReadOnlyList<string> added, string folder) => [.. added.Where(a => !Same(a, folder))];
}

/// <summary>This PC's places: Windows' known folders and its ready drives.</summary>
public sealed partial class WindowsPlaces : IPlaces
{
    private static readonly Guid Downloads = new("374DE290-123F-4565-9164-39C4925E467B");

    public string? Folder(SidebarKind kind)
    {
        string? path = kind switch
        {
            SidebarKind.Recents => Environment.GetFolderPath(Environment.SpecialFolder.Recent),
            SidebarKind.Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            SidebarKind.Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            SidebarKind.Documents => Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            SidebarKind.Downloads => Known(Downloads),
            SidebarKind.Pictures => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
            SidebarKind.Music => Environment.GetFolderPath(Environment.SpecialFolder.MyMusic),
            SidebarKind.Videos => Environment.GetFolderPath(Environment.SpecialFolder.MyVideos),
            SidebarKind.OneDrive => Environment.GetEnvironmentVariable("OneDrive"),
            _ => null,
        };
        return string.IsNullOrEmpty(path) || !Directory.Exists(path) ? null : path;
    }

    public IReadOnlyList<DriveSummary> Drives()
    {
        var drives = new List<DriveSummary>();
        foreach (var drive in DriveInfo.GetDrives())
        {
            try
            {
                if (!drive.IsReady || drive.DriveType is DriveType.CDRom or DriveType.NoRootDirectory or DriveType.Unknown)
                    continue;
                string letter = drive.Name.TrimEnd('\\');
                string label = string.IsNullOrWhiteSpace(drive.VolumeLabel)
                    ? drive.DriveType == DriveType.Removable ? "USB Drive" : drive.DriveType == DriveType.Network ? "Network Drive" : "Local Disk"
                    : drive.VolumeLabel;
                drives.Add(new(drive.Name, $"{label} ({letter})", drive.DriveType == DriveType.Removable, drive.AvailableFreeSpace));
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
        return drives;
    }

    /// <summary>A drive's free space, for the status line; null where it can't be read.</summary>
    public static long? FreeSpace(string folder)
    {
        try
        {
            string? root = Path.GetPathRoot(folder);
            return string.IsNullOrEmpty(root) ? null : new DriveInfo(root).AvailableFreeSpace;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { return null; }
    }

    private static string? Known(Guid id)
    {
        if (SHGetKnownFolderPath(id, 0, 0, out nint path) != 0)
            return null;
        try { return Marshal.PtrToStringUni(path); }
        finally { Marshal.FreeCoTaskMem(path); }
    }

    [LibraryImport("shell32.dll")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
}
