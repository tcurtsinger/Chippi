// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows.Media;

namespace Chippi.Features.CommandBar.Search;

/// <summary>An app of the Start menu: its name, and the parsing name that opens it from <c>shell:AppsFolder</c>.</summary>
public sealed record StartApp(string Name, string ParsingName)
{
    /// <summary>A Store (packaged) app: its parsing name is a package's app id ("Microsoft.WindowsTerminal_8wekyb3d8bbwe!App").</summary>
    public bool IsStore => ParsingName.Contains('!', StringComparison.Ordinal);
}

/// <summary>A window Alt+Tab lists: its title and the app it belongs to ("Chrome").</summary>
public sealed record OpenWindow(nint Handle, string Title, string App)
{
    /// <summary>The executable captured with the window; a fallback when the window has no own icon.</summary>
    public string? IconPath { get; init; }
}

/// <summary>A file or folder Windows Search found: its full path, its name, and the folder it's in ("Downloads").</summary>
public sealed record FoundFile(string Path, string Name, string Folder, bool IsFolder);

/// <summary>What Spotlight's preview says of a file: "PDF · 214 KB · Today 09:12".</summary>
public sealed record FileFacts(string Kind, long Size, DateTime Modified, bool IsFolder)
{
    /// <summary>Reads them from the file system on the calling thread; null when the path is gone or refused.</summary>
    public static FileFacts? Read(string path)
    {
        try
        {
            if (Directory.Exists(path))
                return new FileFacts("Folder", 0, Directory.GetLastWriteTime(path), true);
            var info = new FileInfo(path);
            if (!info.Exists)
                return null;
            string extension = info.Extension.TrimStart('.');
            return new FileFacts(extension.Length == 0 ? "File" : extension.ToUpperInvariant(), info.Length, info.LastWriteTime, false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    /// <summary>"PDF · 214 KB · Today 09:12"; a folder's "Folder · Today 09:12".</summary>
    public string Line(DateTime now) => IsFolder ? $"{Kind} · {When(Modified, now)}" : $"{Kind} · {Bytes(Size)} · {When(Modified, now)}";

    internal static string Bytes(long size) => size switch
    {
        < 1000 => $"{size} bytes",
        < 1000 * 1000 => $"{size / 1000.0:0} KB",
        < 1000L * 1000 * 1000 => $"{size / 1000.0 / 1000:0.#} MB",
        _ => $"{size / 1000.0 / 1000 / 1000:0.#} GB",
    };

    internal static string When(DateTime at, DateTime now) =>
        at.Date == now.Date ? $"Today {at:HH:mm}"
        : at.Date == now.Date.AddDays(-1) ? $"Yesterday {at:HH:mm}"
        : at.ToString(at.Year == now.Year ? "MMM d" : "MMM d, yyyy", System.Globalization.CultureInfo.CurrentCulture);
}

/// <summary>Windows Search could not answer. A later request can retry without restarting the feature.</summary>
public sealed class FileSearchUnavailableException(Exception innerException) : Exception("Files unavailable", innerException);

/// <summary>
/// The PC's side of the Command bar: what it finds there and how it opens it. Nothing here runs in tests or dev runs
/// (docs/phase-5.5-handoff.md §3): tests pass a fake.
/// </summary>
public interface IPc : IDisposable
{
    /// <summary>The Start menu's apps as last read, by name; empty until the first read is done.</summary>
    IReadOnlyList<StartApp> Apps { get; }

    /// <summary>Reads the Start menu again off the UI thread, and raises <see cref="AppsChanged"/> on any thread when done.</summary>
    void RefreshApps();

    event Action? AppsChanged;

    /// <summary>Every window Alt+Tab lists, front first, leaving out Chippi's own.</summary>
    IReadOnlyList<OpenWindow> Windows();

    /// <summary>
    /// Windows Search's files and folders whose names have words starting with <paramref name="text"/>'s, best first, at
    /// most <paramref name="count"/>; empty when no files match. Throws <see cref="FileSearchUnavailableException"/>
    /// when Windows Search cannot answer, so an unavailable index is distinguishable from no matches.
    /// </summary>
    Task<IReadOnlyList<FoundFile>> FindFilesAsync(string text, int count, CancellationToken ct);

    /// <summary>Opens a file, folder, app, Settings page or web address as Explorer would. Throws when Windows refuses.</summary>
    void Open(string target);

    /// <summary>Brings <paramref name="window"/> to the front, restored if it was minimized. Throws when it's gone.</summary>
    void Switch(nint window);

    /// <summary>An app's icon at <paramref name="pixels"/> square, frozen, or null; read off the UI thread and kept.</summary>
    Task<ImageSource?> AppIconAsync(StartApp app, int pixels);

    /// <summary>A window's own app icon, frozen, or null; read off the UI thread and kept.</summary>
    Task<ImageSource?> WindowIconAsync(OpenWindow window, int pixels) => Task.FromResult<ImageSource?>(null);

    /// <summary>Spotlight's preview of a file: its kind, size and change time, read off the UI thread; null when it's gone.</summary>
    Task<FileFacts?> FileFactsAsync(string path) => Task.Run(() => FileFacts.Read(path));

    /// <summary>A file's thumbnail (Windows' own, else its icon) at <paramref name="pixels"/>, or null; off the UI thread.</summary>
    Task<ImageSource?> ThumbnailAsync(string path, int pixels, CancellationToken ct) => Task.FromResult<ImageSource?>(null);

    /// <summary>The program file behind a Start menu app, for Show in Finder; null for a Store app or one it can't tell.</summary>
    string? AppFile(StartApp app) => null;

    /// <summary>Starts <paramref name="app"/> as administrator (Windows asks first). Throws when Windows refuses or it's a Store app.</summary>
    void RunAsAdmin(StartApp app) => throw new NotSupportedException("Run as admin unavailable");

    /// <summary>Opens Explorer on the folder that holds <paramref name="path"/>, with it selected.</summary>
    void Reveal(string path) => throw new NotSupportedException("Show failed");
}

