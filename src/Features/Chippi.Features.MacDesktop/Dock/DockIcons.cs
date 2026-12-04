// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// The icons picked with Change icon: each is copied into the module's own folder, so the dock never depends on the file
/// it was picked from, and named for its pin and the moment it was picked, so a new pick is never mistaken for a kept one.
/// </summary>
internal static class DockIcons
{
    public const string FolderName = "dock-icons";

    public const string Filter = "Icons (*.ico, *.png, *.exe)|*.ico;*.png;*.exe";

    private static readonly string[] Kinds = [".ico", ".png", ".exe"];

    public static bool Accepts(string path) => Kinds.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    /// <summary>Copies <paramref name="source"/> into <paramref name="folder"/> for the pin <paramref name="launch"/>; the copy's path.</summary>
    public static string Keep(string source, string folder, string launch, DateTime now)
    {
        if (!Accepts(source))
            throw new ArgumentException("Not an icon", nameof(source));
        Directory.CreateDirectory(folder);
        string target = Path.Combine(folder, $"{Name(launch)}-{now.Ticks:x}{Path.GetExtension(source).ToLowerInvariant()}");
        File.Copy(source, target, overwrite: true);
        return target;
    }

    /// <summary>
    /// Moves a pin from the copy <paramref name="old"/> to <paramref name="kept"/> (null: its own icon) by
    /// <paramref name="save"/>, then keeps whichever copy the committed settings name (<paramref name="committed"/>) and
    /// deletes the other: a save that failed after the settings were committed (a refresh that threw) still keeps the new
    /// copy. True when the settings name <paramref name="kept"/>.
    /// </summary>
    public static bool Swap(string? old, string? kept, string folder, Action save, Func<string?> committed)
    {
        save();
        string? named = committed();
        bool moved = string.Equals(named, kept, StringComparison.OrdinalIgnoreCase);
        foreach (var copy in new[] { old, kept })
            if (copy is not null && !string.Equals(copy, named, StringComparison.OrdinalIgnoreCase))
                Drop(copy, folder);
        return moved;
    }

    /// <summary>Deletes a kept copy, only ever one in <paramref name="folder"/>.</summary>
    public static void Drop(string? kept, string folder)
    {
        if (kept is null || !Inside(kept, folder))
            return;
        try { File.Delete(kept); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }

    public static bool Inside(string path, string folder)
    {
        string full = Path.GetFullPath(path), root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        return full.StartsWith(root, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>A short name for a pin that's the same on every run.</summary>
    internal static string Name(string launch) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(DockApps.Key(launch))))[..12].ToLowerInvariant();

    public static bool IsPicture(string path) => path.EndsWith(".png", StringComparison.OrdinalIgnoreCase);

    /// <summary>A picture (.png) as an icon: premultiplied and fitted to <paramref name="pixels"/>, as AppIcon gives one.</summary>
    public static Task<BitmapSource?> LoadPictureAsync(string path, int pixels) => Task.Run(() => LoadPicture(path, pixels));

    internal static BitmapSource? LoadPicture(string path, int pixels)
    {
        try
        {
            using var stream = File.OpenRead(path);
            var frame = BitmapFrame.Create(stream, BitmapCreateOptions.IgnoreColorProfile, BitmapCacheOption.OnLoad);
            var converted = new FormatConvertedBitmap(frame, PixelFormats.Pbgra32, null, 0);
            converted.Freeze();
            var fitted = IconPixels.Fit(converted, Math.Clamp(pixels, 16, 256));
            fitted?.Freeze();
            return fitted;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException or ArgumentException or FileFormatException)
        {
            return null;
        }
    }
}
