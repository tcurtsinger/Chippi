// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.TextFormatting;
using Chippi.Features.Notes.Views;
using ICSharpCode.AvalonEdit.Document;
using ICSharpCode.AvalonEdit.Rendering;

namespace Chippi.Features.Notes.Editor;

/// <summary>Hides each marker: a line's prefix becomes a checkbox, a bullet or nothing; inline markers become nothing.</summary>
internal sealed class MarkerGenerator(NoteEditor editor) : VisualLineElementGenerator
{
    private readonly List<(int Offset, int Length, MarkKind Kind, int Indent)> _plan = [];

    public override void StartGeneration(ITextRunConstructionContext context)
    {
        base.StartGeneration(context);
        _plan.Clear();
        var line = context.VisualLine.FirstDocumentLine;
        var style = editor.StyleOf(line);
        if (style.Kind is LineKind.Code or LineKind.Fence)
            return;
        if (style.Marker > 0)
        {
            var kind = style.Kind switch
            {
                LineKind.Check => MarkKind.Check,
                LineKind.Checked => MarkKind.Checked,
                LineKind.Bullet => MarkKind.Bullet,
                // A heading's hidden marker holds the room above it, as the mock's heading margins.
                LineKind.Heading or LineKind.Subheading when line.LineNumber > 1 => MarkKind.Space,
                _ => MarkKind.Hidden,
            };
            _plan.Add((line.Offset, style.Marker, kind, style.Indent));
        }
        foreach (var span in NoteMarkdown.Inline(context.Document.GetText(line), style.Marker))
        {
            if (span.Open > 0)
                _plan.Add((line.Offset + span.Start, span.Open, MarkKind.Hidden, 0));
            if (span.Close > 0)
                _plan.Add((line.Offset + span.TextStart + span.Length, span.Close, MarkKind.Hidden, 0));
        }
    }

    public override int GetFirstInterestedOffset(int startOffset)
    {
        foreach (var item in _plan)
        {
            if (item.Offset >= startOffset)
                return item.Offset;
        }
        return -1;
    }

    public override VisualLineElement? ConstructElement(int offset)
    {
        foreach (var item in _plan)
        {
            if (item.Offset == offset)
                return new MarkElement(item.Length, item.Kind, item.Indent, editor.Palette);
        }
        return null;
    }
}

internal enum MarkKind { Hidden, Check, Checked, Bullet, Space }

/// <summary>A marker's stand-in: nothing at all, or a drawn checkbox or bullet.</summary>
internal sealed class MarkElement(int documentLength, MarkKind kind, int indent, NotesPalette palette) : VisualLineElement(1, documentLength)
{
    public MarkKind Kind => kind;

    public override TextRun CreateTextRun(int startVisualColumn, ITextRunConstructionContext context) =>
        kind == MarkKind.Hidden ? new TextHidden(1) : new MarkRun(TextRunProperties, kind, indent, palette);

    public override bool IsWhitespace(int visualColumn) => true;
}

internal sealed class MarkRun(TextRunProperties properties, MarkKind kind, int indent, NotesPalette palette) : TextEmbeddedObject
{
    private double Scale => properties.FontRenderingEmSize / 15;

    private double Width => kind == MarkKind.Space ? 0
        : indent * NoteEditor.IndentPerSpace + (kind == MarkKind.Bullet ? 22 : NoteEditor.CheckSize + NoteEditor.CheckGap) * Scale;

    // Room above a heading: 10 DIPs over the line, at body size.
    private double Above => kind == MarkKind.Space ? 10 : 0;

    public override LineBreakCondition BreakBefore => LineBreakCondition.BreakPossible;

    public override LineBreakCondition BreakAfter => LineBreakCondition.BreakRestrained;

    public override bool HasFixedSize => true;

    public override CharacterBufferReference CharacterBufferReference => default;

    public override int Length => 1;

    public override TextRunProperties Properties => properties;

    private (double Height, double Baseline) Metrics()
    {
        var family = properties.Typeface.FontFamily;
        double em = properties.FontRenderingEmSize;
        return (family.LineSpacing * em + Above, family.Baseline * em + Above);
    }

    public override TextEmbeddedObjectMetrics Format(double remainingParagraphWidth)
    {
        var (height, baseline) = Metrics();
        return new TextEmbeddedObjectMetrics(Width, height, baseline);
    }

    public override Rect ComputeBoundingBox(bool rightToLeft, bool sideways)
    {
        var (height, baseline) = Metrics();
        return new Rect(0, -baseline, Width, height);
    }

    public override void Draw(DrawingContext drawingContext, Point origin, bool rightToLeft, bool sideways)
    {
        if (kind == MarkKind.Space)
            return;
        double em = properties.FontRenderingEmSize;
        double x = origin.X + indent * NoteEditor.IndentPerSpace;
        double middle = origin.Y - em * 0.34; // the x-height's middle, above the baseline
        if (kind == MarkKind.Bullet)
        {
            drawingContext.DrawEllipse(palette.Text, null, new Point(x + 7 * Scale, middle), 2.6 * Scale, 2.6 * Scale);
            return;
        }
        double r = NoteEditor.CheckSize * Scale / 2;
        var center = new Point(x + r, middle);
        if (kind == MarkKind.Checked)
        {
            drawingContext.DrawEllipse(palette.Accent, null, center, r, r);
            var tick = new StreamGeometry();
            using (var g = tick.Open())
            {
                g.BeginFigure(new Point(center.X - r * 0.42, center.Y + r * 0.02), false, false);
                g.LineTo(new Point(center.X - r * 0.1, center.Y + r * 0.34), true, true);
                g.LineTo(new Point(center.X + r * 0.45, center.Y - r * 0.32), true, true);
            }
            tick.Freeze();
            drawingContext.DrawGeometry(null, new Pen(Brushes.White, 1.8 * Scale) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round, LineJoin = PenLineJoin.Round }, tick);
        }
        else
            drawingContext.DrawEllipse(null, new Pen(palette.Text2, 1.5 * Scale), center, r - 0.75 * Scale, r - 0.75 * Scale);
    }
}

/// <summary>Each line's look: headings large, ticked items dimmed and struck through, code in monospace, bold, italic and links inline.</summary>
internal sealed class MarkdownColorizer(NoteEditor editor) : DocumentColorizingTransformer
{
    private static readonly Typeface Mono = new(NotesPalette.Mono, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);

    protected override void ColorizeLine(DocumentLine line)
    {
        if (line.Length == 0)
            return;
        var style = editor.StyleOf(line);
        var palette = editor.Palette;
        int start = line.Offset, end = line.EndOffset;
        // The first line with text is the note's title, as the list shows it, with or without "# ".
        if (style.Kind == LineKind.Body && line.LineNumber == editor.TitleLine)
            style = style with { Kind = LineKind.Title };
        switch (style.Kind)
        {
            case LineKind.Title:
                Change(start, end, e => { e.TextRunProperties.SetFontRenderingEmSize(26); Bold(e); });
                break;
            case LineKind.Heading:
                Change(start, end, e => { e.TextRunProperties.SetFontRenderingEmSize(18); Bold(e); });
                break;
            case LineKind.Subheading:
                Change(start, end, Bold);
                break;
            case LineKind.Checked:
                Change(start + style.Marker, end, e =>
                {
                    e.TextRunProperties.SetForegroundBrush(palette.Text2);
                    e.TextRunProperties.SetTextDecorations(TextDecorations.Strikethrough);
                });
                break;
            case LineKind.Fence:
                Change(start, end, e => { e.TextRunProperties.SetTypeface(Mono); e.TextRunProperties.SetFontRenderingEmSize(13); e.TextRunProperties.SetForegroundBrush(palette.Text2); });
                return;
            case LineKind.Code:
                Change(start, end, e => { e.TextRunProperties.SetTypeface(Mono); e.TextRunProperties.SetFontRenderingEmSize(13.5); });
                return;
        }
        foreach (var span in NoteMarkdown.Inline(CurrentContext.Document.GetText(line), style.Marker))
        {
            int from = start + span.TextStart, to = from + span.Length;
            switch (span.Kind)
            {
                case SpanKind.Bold:
                    Change(from, to, Bold);
                    break;
                case SpanKind.Italic:
                    Change(from, to, e => Restyle(e, italic: true));
                    break;
                case SpanKind.Code:
                    Change(from, to, e =>
                    {
                        e.TextRunProperties.SetTypeface(new Typeface(NotesPalette.Mono, e.TextRunProperties.Typeface.Style, e.TextRunProperties.Typeface.Weight, FontStretches.Normal));
                        e.TextRunProperties.SetFontRenderingEmSize(e.TextRunProperties.FontRenderingEmSize * 0.88);
                    });
                    break;
                case SpanKind.Link:
                    Change(from, to, e =>
                    {
                        e.TextRunProperties.SetForegroundBrush(palette.Link);
                        e.TextRunProperties.SetTextDecorations(TextDecorations.Underline);
                    });
                    break;
            }
        }
    }

    private void Change(int start, int end, Action<VisualLineElement> action)
    {
        if (end > start)
            ChangeLinePart(start, end, action);
    }

    private static void Bold(VisualLineElement e) => Restyle(e, bold: true);

    private static void Restyle(VisualLineElement e, bool bold = false, bool italic = false)
    {
        var face = e.TextRunProperties.Typeface;
        e.TextRunProperties.SetTypeface(new Typeface(face.FontFamily, italic ? FontStyles.Italic : face.Style,
            bold ? FontWeights.SemiBold : face.Weight, face.Stretch));
    }
}

/// <summary>Behind the text: inline code's chip, code lines' block and the search's marks.</summary>
internal sealed class MarkdownBackground(NoteEditor editor) : IBackgroundRenderer
{
    public KnownLayer Layer => KnownLayer.Selection;

    public void Draw(TextView textView, DrawingContext drawingContext)
    {
        if (!textView.VisualLinesValid)
            return;
        var palette = editor.Palette;
        var query = editor.Highlight;
        foreach (var visual in textView.VisualLines)
        {
            var line = visual.FirstDocumentLine;
            var style = editor.StyleOf(line);
            string text = editor.Document.GetText(line);
            if (style.Kind is LineKind.Code or LineKind.Fence)
            {
                double top = visual.VisualTop - textView.VerticalOffset;
                drawingContext.DrawRectangle(palette.Code, null, new Rect(0, top, textView.ActualWidth, visual.Height));
            }
            else
            {
                foreach (var span in NoteMarkdown.Inline(text, style.Marker))
                {
                    if (span.Kind == SpanKind.Code)
                        Fill(textView, drawingContext, palette.Code, line.Offset + span.TextStart, span.Length, 4);
                }
            }
            if (query is null)
                continue;
            for (int at = text.IndexOf(query, StringComparison.CurrentCultureIgnoreCase); at >= 0;
                 at = text.IndexOf(query, at + query.Length, StringComparison.CurrentCultureIgnoreCase))
                Fill(textView, drawingContext, palette.Mark, line.Offset + at, query.Length, 2);
        }
    }

    private static void Fill(TextView view, DrawingContext dc, Brush brush, int offset, int length, double radius)
    {
        if (length <= 0)
            return;
        var builder = new BackgroundGeometryBuilder { CornerRadius = radius, AlignToWholePixels = true, BorderThickness = 0 };
        builder.AddSegment(view, new TextSegment { StartOffset = offset, Length = length });
        if (builder.CreateGeometry() is { } geometry)
            dc.DrawGeometry(brush, null, geometry);
    }
}
