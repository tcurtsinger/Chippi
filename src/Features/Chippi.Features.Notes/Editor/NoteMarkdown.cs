// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.Notes.Editor;

/// <summary>What a line looks like, from its prefix.</summary>
public enum LineKind
{
    Body,
    /// <summary><c># </c></summary>
    Title,
    /// <summary><c>## </c></summary>
    Heading,
    /// <summary><c>### </c> and deeper.</summary>
    Subheading,
    /// <summary><c>- [ ] </c></summary>
    Check,
    /// <summary><c>- [x] </c></summary>
    Checked,
    /// <summary><c>- </c> or <c>* </c></summary>
    Bullet,
    /// <summary><c>1. </c>: shown as typed.</summary>
    Numbered,
    /// <summary>A <c>```</c> line: hidden.</summary>
    Fence,
    /// <summary>A line between fences: monospace.</summary>
    Code,
}

/// <summary>A line's kind, how many characters of it are the hidden marker (indent included), and its indent in spaces.</summary>
public readonly record struct LineStyle(LineKind Kind, int Marker, int Indent)
{
    public bool IsList => Kind is LineKind.Check or LineKind.Checked or LineKind.Bullet or LineKind.Numbered;
}

public enum SpanKind { Bold, Italic, Code, Link }

/// <summary>
/// A styled run inside a line, in the line's own columns: its markers before and after (hidden) and the text between. A bare address
/// has no markers; a <c>[text](address)</c> link hides <c>[</c> and <c>](address)</c>.
/// </summary>
public readonly record struct InlineSpan(SpanKind Kind, int Start, int Open, int Length, int Close, string? Address = null)
{
    public int TextStart => Start + Open;
    public int End => Start + Open + Length + Close;
}

/// <summary>
/// Notes' Markdown, read a line at a time: the subset Scratchpad's notes use (headings, checklists, lists, fences, bold, italic, code,
/// links). Pure, so the editor and its tests read it the same way.
/// </summary>
public static class NoteMarkdown
{
    public const string Fence = "```";

    public static bool IsFence(ReadOnlySpan<char> line) => line.TrimStart(' ').StartsWith(Fence, StringComparison.Ordinal);

    /// <summary>A line's style; <paramref name="inCode"/> when an open fence is above it.</summary>
    public static LineStyle Line(ReadOnlySpan<char> line, bool inCode = false)
    {
        if (IsFence(line))
            return new(LineKind.Fence, line.Length, 0);
        if (inCode)
            return new(LineKind.Code, 0, 0);
        int indent = 0;
        while (indent < line.Length && line[indent] == ' ')
            indent++;
        var rest = line[indent..];
        if (indent == 0 && rest.Length > 0 && rest[0] == '#')
        {
            int hashes = 0;
            while (hashes < rest.Length && rest[hashes] == '#')
                hashes++;
            if (hashes <= 6 && hashes < rest.Length && rest[hashes] == ' ')
                return new(hashes switch { 1 => LineKind.Title, 2 => LineKind.Heading, _ => LineKind.Subheading }, hashes + 1, 0);
            return new(LineKind.Body, 0, 0);
        }
        if (rest.Length >= 2 && rest[0] is '-' or '*' && rest[1] == ' ')
        {
            if (rest.Length >= 6 && rest[2] == '[' && rest[4] == ']' && rest[5] == ' ' && rest[3] is ' ' or 'x' or 'X')
                return new(rest[3] == ' ' ? LineKind.Check : LineKind.Checked, indent + 6, indent);
            return new(LineKind.Bullet, indent + 2, indent);
        }
        int digits = 0;
        while (digits < rest.Length && digits < 4 && char.IsAsciiDigit(rest[digits]))
            digits++;
        if (digits > 0 && digits + 1 < rest.Length && rest[digits] == '.' && rest[digits + 1] == ' ')
            return new(LineKind.Numbered, 0, indent);
        return new(LineKind.Body, 0, indent);
    }

    /// <summary>
    /// Which lines are fences or inside them, from the top: the open fence state before each line. A fence left open runs to the end.
    /// </summary>
    public static bool[] CodeLines(IReadOnlyList<string> lines)
    {
        var inCode = new bool[lines.Count];
        bool open = false;
        for (int i = 0; i < lines.Count; i++)
        {
            inCode[i] = open;
            if (IsFence(lines[i]))
                open = !open;
        }
        return inCode;
    }

    /// <summary>The styled runs in <paramref name="line"/> from column <paramref name="from"/> (after the line's marker), left to right.</summary>
    public static List<InlineSpan> Inline(string line, int from = 0)
    {
        var spans = new List<InlineSpan>();
        int i = from;
        while (i < line.Length)
        {
            if (TryCode(line, i, out var span) || TryLink(line, i, out span) || TryAddress(line, i, out span) ||
                TryEmphasis(line, i, out span))
            {
                spans.Add(span);
                i = span.End;
            }
            else
                i++;
        }
        return spans;
    }

    private static bool TryCode(string line, int i, out InlineSpan span)
    {
        span = default;
        if (line[i] != '`')
            return false;
        int close = line.IndexOf('`', i + 1);
        if (close <= i + 1)
            return false;
        span = new(SpanKind.Code, i, 1, close - i - 1, 1);
        return true;
    }

    private static bool TryLink(string line, int i, out InlineSpan span)
    {
        span = default;
        if (line[i] != '[')
            return false;
        int middle = line.IndexOf("](", i + 1, StringComparison.Ordinal);
        if (middle <= i + 1)
            return false;
        int end = line.IndexOf(')', middle + 2);
        if (end < 0)
            return false;
        var address = line[(middle + 2)..end];
        if (!IsAddress(address))
            return false;
        span = new(SpanKind.Link, i, 1, middle - i - 1, end - middle + 1, address);
        return true;
    }

    private static bool TryAddress(string line, int i, out InlineSpan span)
    {
        span = default;
        if (i > 0 && !char.IsWhiteSpace(line[i - 1]) && line[i - 1] is not '(' and not '<')
            return false;
        if (!Starts(line, i, "https://") && !Starts(line, i, "http://") && !Starts(line, i, "mailto:"))
            return false;
        int end = i;
        while (end < line.Length && !char.IsWhiteSpace(line[end]))
            end++;
        while (end > i && line[end - 1] is '.' or ',' or ')' or ';' or ':' or '!' or '?' or '>')
            end--;
        var address = line[i..end];
        if (!IsAddress(address))
            return false;
        span = new(SpanKind.Link, i, 0, end - i, 0, address);
        return true;
    }

    private static bool TryEmphasis(string line, int i, out InlineSpan span)
    {
        span = default;
        char c = line[i];
        if (c is not '*' and not '_')
            return false;
        bool strong = i + 1 < line.Length && line[i + 1] == c;
        int open = strong ? 2 : 1;
        int start = i + open;
        // An opener is followed by text, not a space; for _, it starts a word.
        if (start >= line.Length || char.IsWhiteSpace(line[start]) || line[start] == c)
            return false;
        if (c == '_' && i > 0 && char.IsLetterOrDigit(line[i - 1]))
            return false;
        var marker = strong ? new string(c, 2) : c.ToString();
        for (int close = line.IndexOf(marker, start, StringComparison.Ordinal); close >= 0; close = line.IndexOf(marker, close + 1, StringComparison.Ordinal))
        {
            if (char.IsWhiteSpace(line[close - 1]))
                continue;
            // A single * mustn't close on half of a **.
            if (!strong && close + 1 < line.Length && line[close + 1] == c)
            {
                close++;
                continue;
            }
            if (c == '_' && close + 1 < line.Length && char.IsLetterOrDigit(line[close + 1]))
                continue;
            span = new(strong ? SpanKind.Bold : SpanKind.Italic, i, open, close - start, open);
            return true;
        }
        return false;
    }

    private static bool Starts(string line, int i, string prefix) => string.CompareOrdinal(line, i, prefix, 0, prefix.Length) == 0;

    /// <summary>Only web and mail addresses open: never a file, a program or another scheme.</summary>
    public static bool IsAddress(string text) =>
        Uri.TryCreate(text, UriKind.Absolute, out var uri) &&
        (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeMailto) &&
        (uri.Scheme == Uri.UriSchemeMailto || uri.Host.Length > 0);

    /// <summary>A note's title: its first line with text, without its marker; "New Note" when it has none.</summary>
    public static string Title(string text)
    {
        foreach (var raw in Lines(text))
        {
            var style = Line(raw);
            if (style.Kind == LineKind.Fence)
                continue;
            var plain = Plain(raw[style.Marker..]).Trim();
            if (plain.Length > 0)
                return plain;
        }
        return "New Note";
    }

    /// <summary>The words after the title, on one line, without markers: the list's second line.</summary>
    public static string Preview(string text, int length = 120)
    {
        bool titled = false;
        var words = new System.Text.StringBuilder();
        foreach (var raw in Lines(text))
        {
            var style = Line(raw);
            if (style.Kind == LineKind.Fence)
                continue;
            var plain = Plain(raw[style.Marker..]).Trim();
            if (plain.Length == 0)
                continue;
            if (!titled)
            {
                titled = true;
                continue;
            }
            if (words.Length > 0)
                words.Append(' ');
            words.Append(plain);
            if (words.Length >= length)
                break;
        }
        return words.Length > length ? words.ToString(0, length) : words.ToString();
    }

    /// <summary>A line's text with its inline markers taken out.</summary>
    public static string Plain(string line)
    {
        var spans = Inline(line);
        if (spans.Count == 0)
            return line;
        var plain = new System.Text.StringBuilder(line.Length);
        int at = 0;
        foreach (var span in spans)
        {
            plain.Append(line, at, span.Start - at);
            plain.Append(line, span.TextStart, span.Length);
            at = span.End;
        }
        plain.Append(line, at, line.Length - at);
        return plain.ToString();
    }

    private static IEnumerable<string> Lines(string text)
    {
        int start = 0;
        while (start <= text.Length)
        {
            int end = text.IndexOf('\n', start);
            if (end < 0)
                end = text.Length;
            yield return text[start..end].TrimEnd('\r');
            start = end + 1;
        }
    }
}
