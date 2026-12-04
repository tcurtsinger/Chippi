// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// An open stack's card, built without a window (tests render it offscreen): the folder's name and order, its files as a
/// grid, a fan or a list, and Open in Finder. A press opens a file; a drag carries it out (<see cref="DragOut"/>), and the
/// card never deletes anything.
/// </summary>
internal sealed class StackCard : Border
{
    public const double GridWidth = 360, Picture = 48, FanPicture = 40, ListPicture = 20;

    private readonly Func<DockStacks.Entry, int, ImageSource?> _picture;
    private Point? _pressAt;
    private DockStacks.Entry? _pressed;

    /// <summary>A file was pressed and let go without a drag.</summary>
    public event Action<DockStacks.Entry>? Opened;

    /// <summary>A file was dragged far enough to carry out: the host starts the drag.</summary>
    public event Action<DockStacks.Entry, FrameworkElement>? DragOut;

    public event Action? OpenFolder;

    public StackCard(DockStack stack, IReadOnlyList<DockStacks.Entry> entries, PreviewPalette palette, string openLabel,
        Func<DockStacks.Entry, int, ImageSource?> picture, double scale = 1)
    {
        _picture = picture;
        VerticalAlignment = VerticalAlignment.Top;
        CornerRadius = new CornerRadius(16);
        Padding = new Thickness(12);
        BorderThickness = new Thickness(1);
        Background = palette.Card;
        BorderBrush = palette.Edge;
        Effect = new DropShadowEffect { BlurRadius = 40, ShadowDepth = 16, Direction = 270, Opacity = 0.4 };
        TextElement(this, palette.Ink);

        var header = new DockPanel { Margin = new Thickness(4, 0, 4, 8) };
        var order = new TextBlock { Text = DockStacks.SortName(stack.Sort), FontSize = 12, Opacity = 0.62, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(order, System.Windows.Controls.Dock.Right);
        header.Children.Add(order);
        header.Children.Add(new TextBlock { Text = DockStacks.Name(stack.Folder), FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });

        FrameworkElement body = entries.Count == 0
            ? new TextBlock { Text = "Empty", FontSize = 12, Opacity = 0.62, Margin = new Thickness(4, 8, 4, 12), HorizontalAlignment = HorizontalAlignment.Center }
            : stack.View switch
            {
                StackView.Fan => Fan(entries, palette, scale),
                StackView.List => List(entries, palette, scale),
                _ => Grid(entries, palette, scale),
            };

        var open = new Border
        {
            Padding = new Thickness(10, 3, 10, 4), CornerRadius = new CornerRadius(6), Background = palette.Hover, Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Left,
            Child = new TextBlock { Text = openLabel, FontSize = 12 },
        };
        System.Windows.Automation.AutomationProperties.SetName(open, openLabel);
        open.MouseLeftButtonUp += (_, e) => { e.Handled = true; OpenFolder?.Invoke(); };
        var footer = new Border { BorderThickness = new Thickness(0, 1, 0, 0), BorderBrush = palette.Edge, Margin = new Thickness(0, 8, 0, 0), Padding = new Thickness(0, 8, 0, 0), Child = open };

        Width = stack.View == StackView.Grid ? GridWidth : 280;
        Child = new StackPanel { Children = { header, body, footer } };
    }

    private static void TextElement(DependencyObject element, Brush ink) => System.Windows.Documents.TextElement.SetForeground(element, ink);

    private FrameworkElement Grid(IReadOnlyList<DockStacks.Entry> entries, PreviewPalette palette, double scale)
    {
        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 4 };
        foreach (var entry in entries)
        {
            var image = new Image { Width = Picture, Height = Picture, Source = _picture(entry, (int)Math.Round(Picture * scale)), Stretch = Stretch.Uniform };
            var name = new TextBlock { Text = entry.Name, FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis, TextAlignment = TextAlignment.Center, MaxWidth = 76, Margin = new Thickness(0, 4, 0, 0), ToolTip = entry.Name };
            grid.Children.Add(Item(entry, new StackPanel { Children = { image, name }, HorizontalAlignment = HorizontalAlignment.Center }, palette, new Thickness(2, 6, 2, 6), image));
        }
        return grid;
    }

    /// <summary>A fan up from the tile: the newest nearest the dock, each name left of its picture.</summary>
    private FrameworkElement Fan(IReadOnlyList<DockStacks.Entry> entries, PreviewPalette palette, double scale)
    {
        var column = new StackPanel();
        foreach (var entry in entries.Reverse())
        {
            var image = new Image { Width = FanPicture, Height = FanPicture, Source = _picture(entry, (int)Math.Round(FanPicture * scale)), Stretch = Stretch.Uniform };
            var name = new TextBlock { Text = entry.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Right, Margin = new Thickness(0, 0, 10, 0) };
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(image, System.Windows.Controls.Dock.Right);
            row.Children.Add(image);
            row.Children.Add(name);
            column.Children.Add(Item(entry, row, palette, new Thickness(6, 3, 6, 3), image));
        }
        return column;
    }

    private FrameworkElement List(IReadOnlyList<DockStacks.Entry> entries, PreviewPalette palette, double scale)
    {
        var column = new StackPanel();
        var now = DateTime.UtcNow;
        foreach (var entry in entries)
        {
            var image = new Image { Width = ListPicture, Height = ListPicture, Source = _picture(entry, (int)Math.Round(ListPicture * scale)), Stretch = Stretch.Uniform, Margin = new Thickness(0, 0, 8, 0) };
            var age = new TextBlock { Text = DockApps.Age(now - entry.Added), FontSize = 12, Opacity = 0.62, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            var name = new TextBlock { Text = entry.Name, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(image, System.Windows.Controls.Dock.Left);
            DockPanel.SetDock(age, System.Windows.Controls.Dock.Right);
            row.Children.Add(image);
            row.Children.Add(age);
            row.Children.Add(name);
            column.Children.Add(Item(entry, row, palette, new Thickness(6, 4, 6, 4), image));
        }
        return column;
    }

    /// <summary>One file's place: highlighted under the pointer, opened by a press, carried out by a drag.</summary>
    private Border Item(DockStacks.Entry entry, UIElement content, PreviewPalette palette, Thickness padding, Image image)
    {
        var item = new Border { Padding = padding, CornerRadius = new CornerRadius(8), Background = Brushes.Transparent, Child = content, Tag = entry, Cursor = Cursors.Hand };
        System.Windows.Automation.AutomationProperties.SetName(item, entry.Name);
        item.MouseEnter += (_, _) => item.Background = palette.Hover;
        item.MouseLeave += (_, _) => item.Background = Brushes.Transparent;
        item.MouseLeftButtonDown += (_, e) => { e.Handled = true; _pressAt = e.GetPosition(this); _pressed = entry; };
        item.MouseMove += (_, e) =>
        {
            if (_pressed != entry || _pressAt is not { } at || e.LeftButton != MouseButtonState.Pressed)
                return;
            if (!Dragged(at, e.GetPosition(this)))
                return;
            _pressAt = null;
            _pressed = null;
            DragOut?.Invoke(entry, item);
        };
        item.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            bool pressed = _pressed == entry;
            _pressAt = null;
            _pressed = null;
            if (pressed)
                Opened?.Invoke(entry);
        };
        Pictures.Add((entry, image));
        return item;
    }

    /// <summary>Each file's picture, filled in by the host once Windows has read it.</summary>
    public List<(DockStacks.Entry Entry, Image Image)> Pictures { get; } = [];

    /// <summary>Far enough from the press to be a drag, as Windows measures one.</summary>
    internal static bool Dragged(Point from, Point to) =>
        Math.Abs(to.X - from.X) >= SystemParameters.MinimumHorizontalDragDistance || Math.Abs(to.Y - from.Y) >= SystemParameters.MinimumVerticalDragDistance;
}
