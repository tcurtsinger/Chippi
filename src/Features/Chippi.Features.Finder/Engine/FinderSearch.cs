// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Text;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.Finder.Engine;

/// <summary>What a search found, or why it failed ("Search failed").</summary>
public sealed record SearchResult(IReadOnlyList<FinderItem> Items, string? Error = null);

/// <summary>Finds files by name: in a folder and below it, or across This PC (<paramref name="folder"/> null).</summary>
public interface IFinderSearch
{
    Task<SearchResult> SearchAsync(string text, string? folder, CancellationToken cancel);
}

/// <summary>
/// Windows Search's index (SystemIndex over its OLE DB provider, through ADO), as Explorer's search box uses it: only
/// what Windows has indexed. Read only. Its query is pure and tested; the provider itself runs only on a real PC.
/// </summary>
public sealed class WindowsSearch : IFinderSearch
{
    /// <summary>The most a search lists.</summary>
    public const int Most = 500;

    private const string Connection = "Provider=Search.CollatorDSO;Extended Properties='Application=Windows';";

    public Task<SearchResult> SearchAsync(string text, string? folder, CancellationToken cancel) => Task.Run(() =>
    {
        if (Sql(text, folder) is not { } sql)
            return new SearchResult([]);
        dynamic? connection = null, rows = null;
        try
        {
            connection = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Connection", throwOnError: true)!)!;
            connection.Open(Connection);
            rows = Activator.CreateInstance(Type.GetTypeFromProgID("ADODB.Recordset", throwOnError: true)!)!;
            rows.Open(sql, connection);
            var items = new List<FinderItem>();
            while (!(bool)rows.EOF && items.Count < Most)
            {
                cancel.ThrowIfCancellationRequested();
                if (Row(rows) is { } item)
                    items.Add(item);
                rows.MoveNext();
            }
            return new SearchResult(items);
        }
        catch (OperationCanceledException) { throw; }
        catch (Exception ex)
        {
            Log.Warn("Finder: search failed", ex);
            return new SearchResult([], "Search failed");
        }
        finally
        {
            try { rows?.Close(); } catch (Exception) { }
            try { connection?.Close(); } catch (Exception) { }
        }
    }, cancel);

    private static FinderItem? Row(dynamic rows)
    {
        object? path = rows.Fields.Item("System.ItemPathDisplay").Value;
        if (path is not string full || full.Length == 0)
            return null;
        object? name = rows.Fields.Item("System.ItemNameDisplay").Value;
        object? size = rows.Fields.Item("System.Size").Value;
        object? modified = rows.Fields.Item("System.DateModified").Value;
        object? attributes = rows.Fields.Item("System.FileAttributes").Value;
        var attrs = attributes is null or DBNull ? FileAttributes.Normal : (FileAttributes)Convert.ToUInt32(attributes);
        return new FinderItem(full, name as string ?? Path.GetFileName(full), attrs.HasFlag(FileAttributes.Directory),
            size is null or DBNull ? 0 : Convert.ToInt64(size), modified is DateTime when ? when.ToLocalTime() : DateTime.MinValue, attrs);
    }

    /// <summary>
    /// The index query for names containing <paramref name="text"/>, in <paramref name="folder"/> and below or across the
    /// files Windows indexes; null for nothing to look for. Quotes are doubled and LIKE's wildcards matched literally.
    /// </summary>
    public static string? Sql(string text, string? folder)
    {
        text = text.Trim();
        if (text.Length == 0)
            return null;
        var sql = new StringBuilder($"SELECT TOP {Most} System.ItemPathDisplay, System.ItemNameDisplay, System.Size, System.DateModified, System.FileAttributes FROM SystemIndex WHERE System.FileName LIKE '%")
            .Append(Like(text)).Append("%'");
        string scope = folder is null ? "file:" : "file:" + folder.TrimEnd('\\') + "\\";
        sql.Append(" AND SCOPE='").Append(scope.Replace("'", "''")).Append('\'');
        sql.Append(" ORDER BY System.ItemNameDisplay");
        return sql.ToString();
    }

    /// <summary><paramref name="text"/> for a LIKE pattern: its wildcards bracketed, its quotes doubled.</summary>
    public static string Like(string text)
    {
        var like = new StringBuilder(text.Length + 8);
        foreach (char c in text)
        {
            switch (c)
            {
                case '%' or '_' or '[':
                    like.Append('[').Append(c).Append(']');
                    break;
                case '\'':
                    like.Append("''");
                    break;
                default:
                    like.Append(c);
                    break;
            }
        }
        return like.ToString();
    }
}
