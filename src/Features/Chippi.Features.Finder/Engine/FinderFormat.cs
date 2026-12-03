// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;

namespace Chippi.Features.Finder.Engine;

/// <summary>Sizes, dates and the status line, in Windows' own units ("412 GB").</summary>
public static partial class FinderFormat
{
    /// <summary>A size as Explorer writes it.</summary>
    public static string Size(long bytes)
    {
        var buffer = new char[32];
        unsafe
        {
            fixed (char* text = buffer)
            {
                if (StrFormatByteSizeEx((ulong)Math.Max(0, bytes), 2 /* SFBS_FLAGS_TRUNCATE_UNDISPLAYED_DECIMAL_DIGITS */, text, (uint)buffer.Length) == 0)
                    return new string(text);
            }
        }
        return bytes.ToString("N0", CultureInfo.CurrentCulture) + " bytes";
    }

    /// <summary>"Today at 9:41", "Yesterday at 9:41", else the date and time.</summary>
    public static string Date(DateTime when, DateTime now)
    {
        string time = when.ToString("t", CultureInfo.CurrentCulture);
        if (when.Date == now.Date)
            return $"Today at {time}";
        if (when.Date == now.Date.AddDays(-1))
            return $"Yesterday at {time}";
        return $"{when.ToString("d MMM yyyy", CultureInfo.CurrentCulture)} at {time}";
    }

    /// <summary>The status line: "14 items, 412 GB available", or "2 of 14 selected, 412 GB available".</summary>
    public static string Status(int items, int selected, long? free)
    {
        var line = new StringBuilder();
        string count = items.ToString("N0", CultureInfo.CurrentCulture);
        line.Append(selected > 0 ? $"{selected.ToString("N0", CultureInfo.CurrentCulture)} of {count} selected" : items == 1 ? "1 item" : $"{count} items");
        if (free is { } bytes)
            line.Append(", ").Append(Size(bytes)).Append(" available");
        return line.ToString();
    }

    [LibraryImport("shlwapi.dll")]
    private static unsafe partial int StrFormatByteSizeEx(ulong size, int flags, char* buffer, uint length);
}
