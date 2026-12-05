// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.IO;
using System.Reflection;

namespace Chippi.Features.Clock.Engine;

/// <summary>A city for World clock: its name, country and IANA time zone (GeoNames, CC BY 4.0).</summary>
public sealed record City(string Name, string Country, string Zone)
{
    /// <summary>The ASCII spelling, when it differs ("Sao Paulo" for "São Paulo"): typing it finds the city too.</summary>
    public string? Ascii { get; init; }

    public int Population { get; init; }
}

/// <summary>
/// The built-in city list: GeoNames' <c>cities15000</c>, cities over 100,000 people, each with its IANA zone (Data/cities.tsv, embedded),
/// read once. <see cref="Search"/> finds cities by the start of any word of their name, biggest first.
/// </summary>
public sealed class Cities
{
    public const string Credit = "City data: GeoNames (geonames.org), CC BY 4.0";

    private static readonly Lazy<Cities> s_builtIn = new(() => Read(Assembly.GetExecutingAssembly().GetManifestResourceStream("Chippi.Features.Clock.Data.cities.tsv")
        ?? throw new InvalidOperationException("The city list isn't embedded")));

    private readonly (City City, string[] Words)[] _all;

    private Cities(List<City> cities) =>
        _all = [.. cities.Select(c => (c, Words(c.Name).Concat(c.Ascii is { } a ? Words(a) : []).Distinct().ToArray()))];

    public static Cities BuiltIn => s_builtIn.Value;

    public IReadOnlyList<City> All => [.. _all.Select(e => e.City)];

    public int Count => _all.Length;

    public static Cities Read(Stream stream)
    {
        var cities = new List<City>();
        using var reader = new StreamReader(stream);
        while (reader.ReadLine() is { } line)
        {
            if (line.StartsWith('#') || line.Length == 0)
                continue;
            var f = line.Split('\t');
            if (f.Length < 5)
                continue;
            cities.Add(new City(f[0], f[2], f[3])
            {
                Ascii = f[1].Length > 0 ? f[1] : null,
                Population = int.TryParse(f[4], NumberStyles.None, CultureInfo.InvariantCulture, out int people) ? people : 0,
            });
        }
        return new Cities(cities);
    }

    /// <summary>Cities with a word starting with each word typed ("new y": New York), biggest first; also by country ("tokyo japan").</summary>
    public IReadOnlyList<City> Search(string query, int limit = 30)
    {
        var typed = Words(query);
        if (typed.Length == 0)
            return [];
        var found = new List<City>(limit);
        foreach (var (city, words) in _all)
        {
            var country = Words(city.Country);
            if (typed.All(t => words.Any(w => w.StartsWith(t, StringComparison.Ordinal)) || country.Any(w => w.StartsWith(t, StringComparison.Ordinal))))
            {
                found.Add(city);
                if (found.Count == limit)
                    break;
            }
        }
        return found;
    }

    private static string[] Words(string text) =>
        text.ToLowerInvariant().Split([' ', '-', ',', '.', '\'', '(', ')', '/'], StringSplitOptions.RemoveEmptyEntries);
}

/// <summary>A city's time against this PC's: its day ("Today", "Tomorrow", "Yesterday"), the offset ("+7 h", "−3:30 h") and its local time.</summary>
public static class WorldTime
{
    // Zones newer than Windows' ICU data, as the zone that keeps the same time (tzdb: Ciudad Juárez follows US Mountain time since 2022;
    // Ürümqi is UTC+6 without daylight saving).
    private static readonly Dictionary<string, string> Aliases = new(StringComparer.Ordinal)
    {
        ["America/Ciudad_Juarez"] = "America/Denver",
        ["Asia/Urumqi"] = "Asia/Dhaka",
    };

    /// <summary>The zone, or null when Windows doesn't know it.</summary>
    public static TimeZoneInfo? Zone(string id)
    {
        foreach (string candidate in Aliases.TryGetValue(id, out string? alias) ? [id, alias] : new[] { id })
        {
            try { return TimeZoneInfo.FindSystemTimeZoneById(candidate); }
            catch (Exception ex) when (ex is TimeZoneNotFoundException or InvalidTimeZoneException) { }
        }
        return null;
    }

    public static DateTimeOffset In(TimeZoneInfo zone, DateTimeOffset now) => TimeZoneInfo.ConvertTime(now, zone);

    /// <summary>"Today, +7 h", for <paramref name="zone"/> against <paramref name="here"/> at <paramref name="now"/>.</summary>
    public static string Label(TimeZoneInfo zone, TimeZoneInfo here, DateTimeOffset now)
    {
        var there = TimeZoneInfo.ConvertTime(now, zone);
        var local = TimeZoneInfo.ConvertTime(now, here);
        int days = (there.Date - local.Date).Days;
        string day = days switch { 0 => "Today", 1 => "Tomorrow", -1 => "Yesterday", _ => there.ToString("ddd", CultureInfo.CurrentCulture) };
        var offset = there.Offset - local.Offset;
        if (offset == TimeSpan.Zero)
            return $"{day}, same time";
        string sign = offset < TimeSpan.Zero ? "−" : "+";
        var abs = offset.Duration();
        string amount = abs.Minutes == 0 ? $"{(int)abs.TotalHours}" : $"{(int)abs.TotalHours}:{abs.Minutes:00}";
        return $"{day}, {sign}{amount} h";
    }

    /// <summary>The face's night: 6 pm to 6 am there.</summary>
    public static bool Night(DateTimeOffset there) => there.Hour >= 18 || there.Hour < 6;
}
