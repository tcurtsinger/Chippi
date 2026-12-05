// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.Features.Notes.Engine;

namespace Chippi.Features.Notes.Views;

/// <summary>
/// The note list: group headings and rows in one virtualized, recycling list, so 500 notes cost what the 20 in view do. A press
/// selects, a drag carries the note to a folder, a right-click opens its menu; Up and Down move the selection.
/// </summary>
internal sealed class NotesList : ItemsControl
{
    private readonly NotesView _owner;
    private long? _selected;
    private List<object> _items = [];

    public NotesList(NotesView owner)
    {
        _owner = owner;
        Focusable = true;
        FocusVisualStyle = null;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        ItemsPanel = new ItemsPanelTemplate(new FrameworkElementFactory(typeof(VirtualizingStackPanel)));
        var scroller = new FrameworkElementFactory(typeof(ScrollViewer));
        scroller.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroller.SetValue(FocusableProperty, false);
        scroller.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Disabled);
        scroller.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Auto);
        scroller.SetValue(ScrollViewer.PaddingProperty, new Thickness(0, 0, 0, 8));
        scroller.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroller };
        PreviewKeyDown += OnKey;
    }

    /// <summary>The rows in order, for tests: (heading or title, selected).</summary>
    internal IReadOnlyList<object> Items2 => _items;

    public void Show(IReadOnlyList<NoteGroup> groups, long? selected)
    {
        _selected = selected;
        _items = [];
        foreach (var group in groups)
        {
            _items.Add(group.Name);
            _items.AddRange(group.Rows);
        }
        ItemsSource = _items.ToArray();
    }

    protected override DependencyObject GetContainerForItemOverride() => new ContentControl { Focusable = false };

    protected override bool IsItemItsOwnContainerOverride(object item) => false;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is ContentControl container)
            container.Content = item is NoteRow row ? Row(row) : Heading((string)item);
    }

    private FrameworkElement Heading(string name)
    {
        var text = Parts.Text(name, 11, _owner.Palette.Text2, FontWeights.SemiBold);
        text.Margin = new Thickness(16, 10, 16, 4);
        return text;
    }

    private Border Row(NoteRow row)
    {
        var p = _owner.Palette;
        bool on = row.Id == _selected;
        var stack = new StackPanel();
        stack.Children.Add(Parts.Text(row.Title, 13, p.Text, FontWeights.SemiBold));
        var second = new TextBlock { FontFamily = NotesPalette.Ui, FontSize = 12, Foreground = p.Text2, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 2, 0, 0) };
        second.Inlines.Add(new System.Windows.Documents.Run(row.Time) { Foreground = p.Text });
        second.Inlines.Add(new System.Windows.Documents.Run("  "));
        var query = _owner.Model.Searching ? _owner.Model.Query : null;
        AddPreview(second, row.Preview, query, p);
        stack.Children.Add(second);
        var border = new Border
        {
            Margin = new Thickness(8, 0, 8, 0), Padding = new Thickness(10, 9, 10, 9), CornerRadius = new CornerRadius(8),
            Background = on ? p.Sel : Brushes.Transparent, BorderBrush = on ? Brushes.Transparent : p.Line,
            BorderThickness = new Thickness(0, 0, 0, 1), Tag = row.Id,
        };
        if (row.Pinned)
        {
            var grid = new Grid();
            grid.Children.Add(stack);
            var pin = Parts.Icon(Parts.Pin, 12, p.Text2);
            pin.HorizontalAlignment = HorizontalAlignment.Right;
            pin.VerticalAlignment = VerticalAlignment.Top;
            grid.Children.Add(pin);
            border.Child = grid;
        }
        else
            border.Child = stack;
        AutomationProperties.SetName(border, row.Title);
        AutomationProperties.SetItemStatus(border, on ? "Selected" : "");
        Point? down = null;
        border.MouseLeftButtonDown += (_, e) =>
        {
            down = e.GetPosition(this);
            _owner.SelectRow(row.Id);
            Focus();
            e.Handled = true;
        };
        border.MouseMove += (_, e) =>
        {
            if (down is { } start && e.LeftButton == MouseButtonState.Pressed &&
                (Math.Abs(e.GetPosition(this).X - start.X) > SystemParameters.MinimumHorizontalDragDistance ||
                 Math.Abs(e.GetPosition(this).Y - start.Y) > SystemParameters.MinimumVerticalDragDistance))
            {
                down = null;
                _owner.StartDrag(border, row.Id);
            }
        };
        border.MouseLeftButtonUp += (_, _) => down = null;
        border.MouseRightButtonUp += (_, e) =>
        {
            // The note the menu acts on is the selected one, so Delete's target is plain.
            _owner.SelectRow(row.Id);
            _owner.ShowNoteMenu(row.Id, e.GetPosition(_owner));
            e.Handled = true;
        };
        return border;
    }

    // The search's matches marked in the preview.
    private static void AddPreview(TextBlock block, string preview, string? query, NotesPalette p)
    {
        if (query is null)
        {
            block.Inlines.Add(new System.Windows.Documents.Run(preview));
            return;
        }
        int at = 0;
        for (int i = preview.IndexOf(query, StringComparison.CurrentCultureIgnoreCase); i >= 0; i = preview.IndexOf(query, at, StringComparison.CurrentCultureIgnoreCase))
        {
            block.Inlines.Add(new System.Windows.Documents.Run(preview[at..i]));
            block.Inlines.Add(new System.Windows.Documents.Run(preview.Substring(i, query.Length)) { Background = p.Mark, Foreground = p.Text });
            at = i + query.Length;
        }
        block.Inlines.Add(new System.Windows.Documents.Run(preview[at..]));
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None || e.Key is not (Key.Up or Key.Down))
            return;
        var rows = _items.OfType<NoteRow>().ToList();
        if (rows.Count == 0)
            return;
        int index = rows.FindIndex(r => r.Id == _selected);
        index = e.Key == Key.Down ? Math.Min(rows.Count - 1, index + 1) : Math.Max(0, index - 1);
        _owner.SelectRow(rows[index].Id);
        e.Handled = true;
    }
}
