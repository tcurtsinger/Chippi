// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.Features.Notes.Views;
using ICSharpCode.AvalonEdit;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Chippi.Features.Notes.Editor;

/// <summary>The Aa menu's line styles.</summary>
public enum TextStyle { Title, Heading, Body, Monospace }

/// <summary>
/// The note, edited as you'd see it: AvalonEdit over the note's Markdown, each line styled from its prefix and every marker hidden.
/// The text stays Markdown (copying copies it). Typing a marker styles the line; Backspace at a styled line's start turns it back to
/// plain text; a click on a checkbox ticks it; a link opens only on Ctrl+click.
/// </summary>
internal sealed class NoteEditor : TextEditor
{
    internal const double CheckSize = 18, CheckGap = 10, IndentPerSpace = 6;
    private static readonly Uri Theme = new("/ICSharpCode.AvalonEdit;component/themes/generic.xaml", UriKind.Relative);

    private bool[] _inCode = [];
    private int _titleLine;
    private bool _codeStale = true;
    private string? _highlight;

    public NoteEditor(NotesPalette palette)
    {
        Palette = palette;
        // AvalonEdit's templates come from its own theme; merged here so the editor draws without the app's resources too (offscreen).
        Resources.MergedDictionaries.Add(new ResourceDictionary { Source = Theme });
        FontFamily = NotesPalette.Ui;
        FontSize = 15;
        Foreground = palette.Text;
        Background = Brushes.Transparent;
        WordWrap = true;
        ShowLineNumbers = false;
        HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
        VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
        Options.EnableHyperlinks = false; // links are ours: Ctrl+click only, web and mail only
        Options.EnableEmailHyperlinks = false;
        Options.EnableRectangularSelection = false;
        Options.AllowScrollBelowDocument = false;
        Options.HighlightCurrentLine = false;
        Options.InheritWordWrapIndentation = false;
        TextArea.SelectionBrush = palette.Sel;
        TextArea.SelectionForeground = null;
        TextArea.SelectionBorder = null;
        TextArea.SelectionCornerRadius = 3;
        TextArea.Caret.CaretBrush = palette.Accent;
        TextArea.TextView.ElementGenerators.Add(new MarkerGenerator(this));
        TextArea.TextView.LineTransformers.Add(new MarkdownColorizer(this));
        TextArea.TextView.BackgroundRenderers.Add(new MarkdownBackground(this));
        TextArea.Caret.PositionChanged += (_, _) => KeepCaretPastMarker();
        TextArea.PreviewKeyDown += OnKey;
        TextArea.TextView.PreviewMouseLeftButtonDown += OnPress;
        TextArea.TextView.MouseMove += (_, e) => TextArea.TextView.Cursor = LinkAt(e.GetPosition(TextArea.TextView)) is not null &&
            Keyboard.Modifiers == ModifierKeys.Control ? Cursors.Hand : null;
        DocumentChanged += (_, _) => Watch();
        Watch();
    }

    public NotesPalette Palette { get; }

    /// <summary>Opens a web or mail address (Ctrl+click on a link).</summary>
    public Action<string>? OpenLink { get; set; }

    /// <summary>Search words to mark in the note; null for none.</summary>
    public string? Highlight
    {
        get => _highlight;
        set
        {
            if (_highlight == value)
                return;
            _highlight = string.IsNullOrWhiteSpace(value) ? null : value;
            TextArea.TextView.InvalidateLayer(ICSharpCode.AvalonEdit.Rendering.KnownLayer.Selection);
        }
    }

    private void Watch()
    {
        _codeStale = true;
        if (Document is { } document)
            document.Changed += (_, _) => OnDocumentChanged();
    }

    private void OnDocumentChanged()
    {
        var before = _inCode;
        int title = _titleLine;
        _codeStale = true;
        // A fence typed or removed restyles every line under it; a new first line moves the title.
        if (!CodeLinesNow().AsSpan().SequenceEqual(before) || _titleLine != title)
            TextArea.TextView.Redraw();
    }

    private bool[] CodeLinesNow()
    {
        if (!_codeStale)
            return _inCode;
        var document = Document;
        var inCode = new bool[document.LineCount];
        bool open = false;
        _titleLine = 0;
        foreach (var line in document.Lines)
        {
            inCode[line.LineNumber - 1] = open;
            if (_titleLine == 0 && !open && HasText(document, line))
                _titleLine = line.LineNumber;
            if (IsFenceLine(document, line))
                open = !open;
        }
        _inCode = inCode;
        _codeStale = false;
        return inCode;
    }

    private static bool HasText(TextDocument document, DocumentLine line)
    {
        for (int at = line.Offset; at < line.EndOffset; at++)
        {
            if (!char.IsWhiteSpace(document.GetCharAt(at)))
                return !IsFenceLine(document, line);
        }
        return false;
    }

    /// <summary>
    /// The note's title line: its first line with text, which shows as a title even without <c># </c>, as in the list (0 for none).
    /// </summary>
    public int TitleLine
    {
        get
        {
            CodeLinesNow();
            return _titleLine;
        }
    }

    private static bool IsFenceLine(TextDocument document, DocumentLine line)
    {
        int at = line.Offset;
        while (at < line.EndOffset && document.GetCharAt(at) == ' ')
            at++;
        return line.EndOffset - at >= 3 && document.GetCharAt(at) == '`' && document.GetCharAt(at + 1) == '`' && document.GetCharAt(at + 2) == '`';
    }

    /// <summary>A line's style, from its text and the fences above it.</summary>
    public LineStyle StyleOf(DocumentLine line)
    {
        var codes = CodeLinesNow();
        bool inCode = line.LineNumber - 1 < codes.Length && codes[line.LineNumber - 1];
        return NoteMarkdown.Line(Document.GetText(line), inCode);
    }

    public LineStyle StyleOf(int lineNumber) => StyleOf(Document.GetLineByNumber(lineNumber));

    /// <summary>Shows another note's text: a new document, so undo starts over.</summary>
    public void Show(string text)
    {
        Document = new TextDocument(text);
        TextArea.Caret.Offset = 0;
        KeepCaretPastMarker();
        ScrollToHome();
    }

    /// <summary>
    /// Takes the text another view typed into the same note, keeping the caret's offset where it still fits (its place and undo may go:
    /// accepted by the brief).
    /// </summary>
    public void Take(string text)
    {
        if (Text == text)
            return;
        int caret = Math.Min(CaretOffset, text.Length);
        Document.Text = text;
        CaretOffset = caret;
    }

    // ---- the caret never sits inside a hidden line marker ----

    private void KeepCaretPastMarker()
    {
        if (Document is null || !TextArea.Selection.IsEmpty)
            return;
        var caret = TextArea.Caret;
        var line = Document.GetLineByOffset(caret.Offset);
        var style = StyleOf(line);
        if (style.Marker > 0 && style.Kind != LineKind.Fence && caret.Offset < line.Offset + style.Marker)
            caret.Offset = line.Offset + style.Marker;
    }

    // ---- keys: Backspace unstyles, Enter continues a list ----

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || IsReadOnly)
            return;
        if (e.Key == Key.Back && Unstyle())
            e.Handled = true;
        else if (e.Key == Key.Enter && ContinueList())
            e.Handled = true;
    }

    /// <summary>Backspace at the start of a styled line: the line's marker goes, the text stays.</summary>
    internal bool Unstyle()
    {
        if (!TextArea.Selection.IsEmpty)
            return false;
        var line = Document.GetLineByOffset(CaretOffset);
        var style = StyleOf(line);
        if (style.Marker == 0 || style.Kind is LineKind.Fence or LineKind.Code || CaretOffset != line.Offset + style.Marker)
            return false;
        Document.Remove(line.Offset, style.Marker);
        CaretOffset = line.Offset;
        return true;
    }

    /// <summary>Enter in a list item starts the next one (unticked); Enter in an empty item ends the list.</summary>
    internal bool ContinueList()
    {
        if (!TextArea.Selection.IsEmpty)
            return false;
        var line = Document.GetLineByOffset(CaretOffset);
        var text = Document.GetText(line);
        var style = StyleOf(line);
        if (!style.IsList)
            return false;
        int contentStart = style.Kind == LineKind.Numbered ? text.IndexOf(". ", StringComparison.Ordinal) + 2 : style.Marker;
        if (string.IsNullOrWhiteSpace(text[contentStart..]))
        {
            Document.Remove(line.Offset, line.Length);
            return true;
        }
        var indent = new string(' ', style.Indent);
        var prefix = style.Kind switch
        {
            LineKind.Check or LineKind.Checked => indent + "- [ ] ",
            LineKind.Bullet => indent + text[style.Indent] + " ",
            _ => indent + (int.TryParse(text.AsSpan(style.Indent, contentStart - 2 - style.Indent), out var n) ? n + 1 : 1) + ". ",
        };
        Document.Insert(CaretOffset, TextUtilities.GetNewLineFromDocument(Document, line.LineNumber) + prefix);
        return true;
    }

    // ---- the pointer: checkboxes and Ctrl+click links ----

    private void OnPress(object sender, MouseButtonEventArgs e)
    {
        var point = e.GetPosition(TextArea.TextView);
        if (Keyboard.Modifiers == ModifierKeys.Control && LinkAt(point) is { } address)
        {
            OpenLink?.Invoke(address);
            e.Handled = true;
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.None && CheckAt(point) is { } lineNumber)
        {
            ToggleCheck(lineNumber);
            e.Handled = true;
        }
    }

    /// <summary>The checklist line whose checkbox is under <paramref name="point"/> (the text view's coordinates).</summary>
    internal int? CheckAt(Point point)
    {
        var view = TextArea.TextView;
        view.EnsureVisualLines();
        var visual = view.GetVisualLineFromVisualTop(point.Y + view.VerticalOffset);
        if (visual is null)
            return null;
        var line = visual.FirstDocumentLine;
        var style = StyleOf(line);
        if (style.Kind is not (LineKind.Check or LineKind.Checked))
            return null;
        double scale = FontSize / 15;
        double right = style.Indent * IndentPerSpace + (CheckSize + 4) * scale;
        double top = visual.VisualTop - view.VerticalOffset;
        bool firstRow = point.Y - top < visual.Height / Math.Max(1, visual.TextLines.Count);
        return point.X + view.HorizontalOffset <= right && firstRow ? line.LineNumber : null;
    }

    /// <summary>The address of the link under <paramref name="point"/>, if any.</summary>
    internal string? LinkAt(Point point)
    {
        var view = TextArea.TextView;
        var position = view.GetPositionFloor(point + view.ScrollOffset);
        if (position is not { } at)
            return null;
        var line = Document.GetLineByNumber(at.Line);
        var style = StyleOf(line);
        if (style.Kind is LineKind.Code or LineKind.Fence)
            return null;
        int column = Document.GetOffset(at.Location) - line.Offset;
        foreach (var span in NoteMarkdown.Inline(Document.GetText(line), style.Marker))
        {
            if (span.Kind == SpanKind.Link && column >= span.Start && column < span.End)
                return span.Address;
        }
        return null;
    }

    /// <summary>Ticks or unticks a checklist line.</summary>
    public void ToggleCheck(int lineNumber)
    {
        var line = Document.GetLineByNumber(lineNumber);
        var style = StyleOf(line);
        if (style.Kind is not (LineKind.Check or LineKind.Checked))
            return;
        Document.Replace(line.Offset + style.Indent + 3, 1, style.Kind == LineKind.Check ? "x" : " ");
    }

    // ---- the toolbar ----

    /// <summary>The caret line's style, for the Aa menu.</summary>
    public TextStyle CurrentStyle
    {
        get
        {
            var line = Document.GetLineByOffset(CaretOffset);
            var style = StyleOf(line);
            return style.Kind switch
            {
                LineKind.Title => TextStyle.Title,
                LineKind.Heading or LineKind.Subheading => TextStyle.Heading,
                LineKind.Code or LineKind.Fence => TextStyle.Monospace,
                _ => IsMonospaceLine(Document.GetText(line)[style.Marker..]) ? TextStyle.Monospace : TextStyle.Body,
            };
        }
    }

    private static bool IsMonospaceLine(string content) =>
        content.Length > 2 && content[0] == '`' && content[^1] == '`' && content.IndexOf('`', 1) == content.Length - 1;

    /// <summary>Aa: each selected line becomes a title, heading, body or monospace line (one code run), dropping its old style.</summary>
    public void SetStyle(TextStyle style) => EachSelectedLine((line, text, old) =>
    {
        var content = text[old.Marker..];
        if (old.Kind is LineKind.Code or LineKind.Fence)
            return null;
        if (IsMonospaceLine(content))
            content = content[1..^1];
        return style switch
        {
            TextStyle.Title => "# " + content,
            TextStyle.Heading => "## " + content,
            TextStyle.Monospace => content.Length == 0 ? content : "`" + content + "`",
            _ => content,
        };
    });

    /// <summary>The checklist button: the selected lines become unticked items, or plain lines when they all were items.</summary>
    public void ToggleChecklist() => ToggleBlock(k => k is LineKind.Check or LineKind.Checked, "- [ ] ");

    /// <summary>The list button: the selected lines become bullets, or plain lines when they all were.</summary>
    public void ToggleList() => ToggleBlock(k => k == LineKind.Bullet, "- ");

    private void ToggleBlock(Func<LineKind, bool> isIt, string marker)
    {
        var lines = SelectedLines();
        bool all = lines.All(l => isIt(StyleOf(l).Kind));
        EachSelectedLine((line, text, old) =>
        {
            if (old.Kind is LineKind.Code or LineKind.Fence)
                return null;
            var indent = new string(' ', old.IsList ? old.Indent : 0);
            var content = text[(old.Kind == LineKind.Numbered ? text.IndexOf(". ", StringComparison.Ordinal) + 2 : old.Marker)..];
            return all ? content : indent + marker + content;
        });
    }

    /// <summary>B: the selection in bold, or out of it when it already is; with no selection, a bold run to type into.</summary>
    public void ToggleBold()
    {
        var selection = TextArea.Selection;
        if (selection.IsEmpty)
        {
            int at = CaretOffset;
            if (at >= 2 && at + 2 <= Document.TextLength && Document.GetText(at - 2, 4) == "****")
            {
                Document.Remove(at - 2, 4);
                return;
            }
            Document.Insert(at, "****");
            CaretOffset = at + 2;
            return;
        }
        var segment = selection.SurroundingSegment;
        int start = segment.Offset, end = segment.EndOffset;
        var text = Document.GetText(start, end - start);
        if (text.Length >= 4 && text.StartsWith("**", StringComparison.Ordinal) && text.EndsWith("**", StringComparison.Ordinal))
        {
            Document.Replace(start, end - start, text[2..^2]);
            Select(start, end - start - 4);
        }
        else if (start >= 2 && end + 2 <= Document.TextLength && Document.GetText(start - 2, 2) == "**" && Document.GetText(end, 2) == "**")
        {
            using (Document.RunUpdate())
            {
                Document.Remove(end, 2);
                Document.Remove(start - 2, 2);
            }
            Select(start - 2, end - start);
        }
        else
        {
            Document.Replace(start, end - start, "**" + text + "**");
            Select(start + 2, end - start);
        }
    }

    private List<DocumentLine> SelectedLines()
    {
        var selection = TextArea.Selection;
        int start = selection.IsEmpty ? CaretOffset : selection.SurroundingSegment.Offset;
        int end = selection.IsEmpty ? CaretOffset : selection.SurroundingSegment.EndOffset;
        var first = Document.GetLineByOffset(start);
        var last = Document.GetLineByOffset(end);
        if (last.LineNumber > first.LineNumber && end == last.Offset)
            last = last.PreviousLine;
        var lines = new List<DocumentLine>();
        for (var line = first; line is not null && line.LineNumber <= last.LineNumber; line = line.NextLine)
            lines.Add(line);
        return lines;
    }

    // Rewrites each selected line as one undo step; null leaves a line as it is. The caret ends at the last line's end.
    private void EachSelectedLine(Func<DocumentLine, string, LineStyle, string?> rewrite)
    {
        var lines = SelectedLines();
        var changes = lines.Select(l => (Line: l, Text: rewrite(l, Document.GetText(l), StyleOf(l)))).ToList();
        int lastNumber = lines[^1].LineNumber;
        using (Document.RunUpdate())
        {
            foreach (var (line, text) in Enumerable.Reverse(changes))
            {
                if (text is not null && text != Document.GetText(line))
                    Document.Replace(line.Offset, line.Length, text);
            }
        }
        TextArea.ClearSelection();
        CaretOffset = Document.GetLineByNumber(lastNumber).EndOffset;
    }
}
