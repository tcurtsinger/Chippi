// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Features.Notes.Editor;
using Chippi.Features.Notes.Views;
using Chippi.Island.Tests;

namespace Chippi.Features.Notes.Tests;

/// <summary>The Markdown reader, and the editor laid out offscreen: nothing shows, nothing takes the keyboard.</summary>
public sealed class EditorTests
{
    internal const string MockNote = """
        # Chippi: macOS shell
        Shipped this week: the **Dock**, **Spotlight** and **Launchpad**. Next up is Mission Control.
        ## To check
        - [x] Stacks drag-out
        - [x] Show desktop with my own clicks
        - [ ] Turn on Transparency effects
        - [ ] Try hot corners
        ## Notes
        - Spotlight opens with `Ctrl+Alt+Space`
        - Launchpad has no shortcut until I set one
        """;

    [Theory]
    [InlineData("# Title", LineKind.Title, 2)]
    [InlineData("## Heading", LineKind.Heading, 3)]
    [InlineData("#### Deep", LineKind.Subheading, 5)]
    [InlineData("#hashtag", LineKind.Body, 0)]
    [InlineData("- [ ] Milk", LineKind.Check, 6)]
    [InlineData("  - [X] Eggs", LineKind.Checked, 8)]
    [InlineData("* Bullet", LineKind.Bullet, 2)]
    [InlineData("12. Step", LineKind.Numbered, 0)]
    [InlineData("-not a list", LineKind.Body, 0)]
    [InlineData("```cs", LineKind.Fence, 5)]
    public void A_lines_prefix_sets_its_kind_and_hidden_marker(string line, LineKind kind, int marker)
    {
        var style = NoteMarkdown.Line(line);
        Assert.Equal((kind, marker), (style.Kind, style.Marker));
    }

    [Fact]
    public void Inline_runs_find_bold_italic_code_and_links_but_not_half_markers()
    {
        var spans = NoteMarkdown.Inline("A **bold** and *it* with `co*de*` [site](https://example.com) or https://a.example/x.");
        Assert.Equal(new[] { SpanKind.Bold, SpanKind.Italic, SpanKind.Code, SpanKind.Link, SpanKind.Link }, spans.Select(s => s.Kind));
        Assert.Equal("https://example.com", spans[3].Address);
        Assert.Equal("https://a.example/x", spans[4].Address);
        Assert.Empty(NoteMarkdown.Inline("2 * 3 * 4 and snake_case_name and ** loose **"));
        Assert.Empty(NoteMarkdown.Inline("[run](file:///C:/Windows/notepad.exe) [x](javascript:alert(1))"));
    }

    [Fact]
    public void Titles_and_previews_drop_markers()
    {
        Assert.Equal("Chippi: macOS shell", NoteMarkdown.Title(MockNote));
        Assert.StartsWith("Shipped this week: the Dock, Spotlight and Launchpad.", NoteMarkdown.Preview(MockNote));
        Assert.Equal("New Note", NoteMarkdown.Title("\n  \n"));
        Assert.Equal("Milk", NoteMarkdown.Title("- [ ] **Milk**"));
    }

    [Fact]
    public void Fences_make_the_lines_between_them_code_and_an_open_one_runs_on()
    {
        Assert.Equal(new[] { false, false, true, true, false, false, true }, NoteMarkdown.CodeLines(["a", "```", "x = 1", "```", "b", "```", "c"]));
    }

    private static NoteEditor Laid(string text, double width = 700, double height = 520, bool light = false)
    {
        var editor = new NoteEditor(NotesPalette.For(light)) { Width = width, Height = height };
        editor.Show(text);
        Lay(editor, width, height);
        return editor;
    }

    // Two passes: the editor's text view gets its size only after its template has applied.
    private static void Lay(FrameworkElement element, double width, double height)
    {
        var target = element is NoteEditor { Parent: null } ? new Border { Child = element } : (FrameworkElement)element;
        for (int i = 0; i < 2; i++)
        {
            target.Measure(new Size(width, height));
            target.Arrange(new Rect(0, 0, width, height));
            target.UpdateLayout();
        }
        if (element is NoteEditor editor)
            editor.TextArea.TextView.EnsureVisualLines();
    }

    [Fact]
    public void Markers_are_hidden_in_the_view_and_copying_copies_the_Markdown() => WpfTestThread.Run(() =>
    {
        var editor = Laid(MockNote);
        var view = editor.TextArea.TextView;
        var title = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(1));
        Assert.Equal("# Chippi: macOS shell".Length - 1, title.VisualLength); // "# " is one hidden column
        var bold = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(2));
        Assert.Equal(editor.Document.GetLineByNumber(2).Length - 12 + 6, bold.VisualLength); // six ** become six empty columns
        Assert.Contains(view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(4)).Elements, e => e is MarkElement { Kind: MarkKind.Checked });

        editor.SelectAll();
        Assert.Equal(MockNote, editor.TextArea.Selection.GetText());
    });

    [Fact]
    public void Typing_a_marker_styles_the_line_and_Backspace_at_its_start_turns_it_back() => WpfTestThread.Run(() =>
    {
        var editor = Laid("");
        editor.TextArea.PerformTextInput("# ");
        Assert.Equal(LineKind.Title, editor.StyleOf(1).Kind);
        editor.TextArea.PerformTextInput("Groceries");
        editor.CaretOffset = 0;
        Assert.Equal(2, editor.CaretOffset); // the caret never sits inside the hidden marker
        Assert.True(editor.Unstyle());
        Assert.Equal("Groceries", editor.Text);
        Assert.Equal(0, editor.CaretOffset);
        Assert.False(editor.Unstyle());

        editor.Show("- [ ] Milk");
        editor.CaretOffset = 6;
        Assert.True(editor.Unstyle());
        Assert.Equal("Milk", editor.Text);
    });

    [Fact]
    public void Enter_continues_a_checklist_unticked_and_ends_it_on_an_empty_item() => WpfTestThread.Run(() =>
    {
        var editor = Laid("- [x] Milk");
        editor.CaretOffset = editor.Document.TextLength;
        Assert.True(editor.ContinueList());
        editor.TextArea.PerformTextInput("Eggs");
        Assert.Equal("- [x] Milk\r\n- [ ] Eggs", editor.Text);
        Assert.True(editor.ContinueList());
        Assert.True(editor.ContinueList());
        Assert.Equal("- [x] Milk\r\n- [ ] Eggs\r\n", editor.Text);

        editor.Show("1. One");
        editor.CaretOffset = editor.Document.TextLength;
        Assert.True(editor.ContinueList());
        Assert.Equal("1. One\r\n2. ", editor.Text);
        editor.Show("Plain");
        editor.CaretOffset = 5;
        Assert.False(editor.ContinueList());
    });

    [Fact]
    public void A_click_on_a_checkbox_ticks_it_and_a_click_on_its_text_doesnt() => WpfTestThread.Run(() =>
    {
        var editor = Laid("Intro\n- [ ] Milk");
        var view = editor.TextArea.TextView;
        var line = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(2));
        double y = line.VisualTop + line.Height / 2;
        Assert.Equal(2, editor.CheckAt(new Point(8, y)));
        Assert.Null(editor.CheckAt(new Point(120, y)));
        Assert.Null(editor.CheckAt(new Point(8, 4)));
        editor.ToggleCheck(2);
        Assert.Equal("Intro\n- [x] Milk", editor.Text);
        editor.ToggleCheck(2);
        Assert.Equal("Intro\n- [ ] Milk", editor.Text);
    });

    [Fact]
    public void Links_are_found_under_the_pointer_and_only_web_and_mail_addresses_count() => WpfTestThread.Run(() =>
    {
        var editor = Laid("See [the site](https://example.com) now");
        var view = editor.TextArea.TextView;
        var visual = view.GetOrConstructVisualLine(editor.Document.GetLineByNumber(1));
        double y = visual.VisualTop + visual.Height / 2;
        var inside = visual.GetVisualPosition(visual.GetVisualColumn(8), ICSharpCode.AvalonEdit.Rendering.VisualYPosition.LineMiddle);
        Assert.Equal("https://example.com", editor.LinkAt(new Point(inside.X + 1, y)));
        Assert.Null(editor.LinkAt(new Point(2, y)));
    });

    [Fact]
    public void Aa_checklist_list_and_bold_rewrite_the_selected_lines() => WpfTestThread.Run(() =>
    {
        var editor = Laid("One\nTwo\nThree");
        editor.Select(0, 7);
        editor.ToggleChecklist();
        Assert.Equal("- [ ] One\n- [ ] Two\nThree", editor.Text);
        editor.Select(0, 15);
        editor.ToggleChecklist();
        Assert.Equal("One\nTwo\nThree", editor.Text);
        editor.CaretOffset = 0;
        editor.ToggleList();
        Assert.Equal("- One\nTwo\nThree", editor.Text);

        editor.CaretOffset = 0;
        editor.SetStyle(TextStyle.Title);
        Assert.Equal("# One\nTwo\nThree", editor.Text);
        Assert.Equal(TextStyle.Title, editor.CurrentStyle);
        editor.SetStyle(TextStyle.Monospace);
        Assert.Equal("`One`\nTwo\nThree", editor.Text);
        Assert.Equal(TextStyle.Monospace, editor.CurrentStyle);
        editor.SetStyle(TextStyle.Body);
        Assert.Equal("One\nTwo\nThree", editor.Text);

        editor.Select(4, 3);
        editor.ToggleBold();
        Assert.Equal("One\n**Two**\nThree", editor.Text);
        editor.ToggleBold();
        Assert.Equal("One\nTwo\nThree", editor.Text);
        Assert.Equal("Two", editor.SelectedText);
    });

    [Fact]
    public void Another_views_edit_replaces_the_text_and_keeps_the_caret_where_it_fits() => WpfTestThread.Run(() =>
    {
        var editor = Laid("Hello world");
        editor.CaretOffset = 11;
        editor.Take("Hello");
        Assert.Equal(("Hello", 5), (editor.Text, editor.CaretOffset));
    });

    /// <summary>The note as the mock draws it, offscreen (<c>CHIPPI_ISLAND_SHOTS</c>, light with <c>CHIPPI_SHOTS_THEME=light</c>).</summary>
    [Fact]
    public void Shot() => WpfTestThread.Run(() =>
    {
        bool light = WpfTestThread.ShotsTheme == "Light";
        // The mock's note, plus a fenced block: its fence lines show dimmed, the lines inside in monospace.
        var editor = Laid(MockNote + "\n```\nwinget upgrade --all\n```", 700, 420, light);
        editor.Highlight = "Spotlight";
        ((Border)editor.Parent).Child = null;
        var host = new Border { Background = NotesPalette.For(light).Window, Padding = new Thickness(60, 20, 60, 20), Child = editor, Width = 820, Height = 460 };
        editor.Width = double.NaN;
        editor.Height = double.NaN;
        Lay(host, 820, 460);
        editor.TextArea.TextView.EnsureVisualLines();
        Assert.True(editor.TextArea.TextView.VisualLinesValid);
        if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is not { Length: > 0 } folder)
            return;
        Directory.CreateDirectory(folder);
        Save(host, Path.Combine(folder, $"notes-editor-{(light ? "light" : "dark")}.png"));
    });

    internal static void Save(FrameworkElement element, string path, double scale = 1)
    {
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(element.ActualWidth * scale), (int)Math.Ceiling(element.ActualHeight * scale), 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(path);
        encoder.Save(file);
    }
}
