// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder.Views;

/// <summary>A row a <see cref="RowList"/> makes once and binds to item after item as it scrolls.</summary>
internal interface IRow
{
    void Bind(int index);

    /// <summary>The selection or the rename changed: redraw what shows it.</summary>
    void Refresh();
}

/// <summary>
/// A virtualized, recycling list of fixed-size rows, scrolled by the pixel: only the rows in view exist, so 5,000 items
/// cost what 30 do. The items are their indexes; each row reads its item from the model.
/// </summary>
internal sealed class RowList : ItemsControl
{
    private readonly Func<IRow> _make;

    public RowList(Func<IRow> make, Orientation orientation, Thickness padding)
    {
        _make = make;
        Focusable = false;
        VirtualizingPanel.SetIsVirtualizing(this, true);
        VirtualizingPanel.SetVirtualizationMode(this, VirtualizationMode.Recycling);
        VirtualizingPanel.SetScrollUnit(this, ScrollUnit.Pixel);
        VirtualizingPanel.SetCacheLength(this, new VirtualizationCacheLength(1));
        VirtualizingPanel.SetCacheLengthUnit(this, VirtualizationCacheLengthUnit.Page);
        var panel = new FrameworkElementFactory(typeof(VirtualizingStackPanel));
        panel.SetValue(VirtualizingStackPanel.OrientationProperty, orientation);
        ItemsPanel = new ItemsPanelTemplate(panel);
        var scroller = new FrameworkElementFactory(typeof(ScrollViewer));
        scroller.SetValue(ScrollViewer.CanContentScrollProperty, true);
        scroller.SetValue(FocusableProperty, false);
        scroller.SetValue(ScrollViewer.PaddingProperty, padding);
        scroller.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty,
            orientation == Orientation.Horizontal ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        scroller.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty,
            orientation == Orientation.Vertical ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled);
        scroller.AppendChild(new FrameworkElementFactory(typeof(ItemsPresenter)));
        Template = new ControlTemplate(typeof(ItemsControl)) { VisualTree = scroller };
    }

    public void Show(int count) => ItemsSource = Enumerable.Range(0, count).ToArray();

    public ScrollViewer? Scroller => VisualTreeHelper.GetChildrenCount(this) > 0 ? VisualTreeHelper.GetChild(this, 0) as ScrollViewer : null;

    /// <summary>The rows that exist now.</summary>
    public IEnumerable<IRow> Live
    {
        get
        {
            if (Scroller is not { } scroller || ItemsPresenterOf(scroller) is not { } presenter || VisualTreeHelper.GetChildrenCount(presenter) == 0)
                yield break;
            if (VisualTreeHelper.GetChild(presenter, 0) is Panel panel)
                foreach (var child in panel.Children)
                    if (child is IRow row)
                        yield return row;
        }
    }

    private static ItemsPresenter? ItemsPresenterOf(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is ItemsPresenter presenter)
                return presenter;
            if (ItemsPresenterOf(child) is { } found)
                return found;
        }
        return null;
    }

    /// <summary>Scrolls the least that shows rows <paramref name="from"/> to <paramref name="to"/> (pixels on the scroll axis).</summary>
    public void Reveal(double from, double to)
    {
        if (Scroller is not { } scroller)
            return;
        bool vertical = scroller.VerticalScrollBarVisibility != ScrollBarVisibility.Disabled;
        double offset = vertical ? scroller.VerticalOffset : scroller.HorizontalOffset;
        double view = vertical ? scroller.ViewportHeight : scroller.ViewportWidth;
        double target = from < offset ? from : to > offset + view ? to - view : offset;
        if (Math.Abs(target - offset) < 0.5)
            return;
        if (vertical)
            scroller.ScrollToVerticalOffset(Math.Max(0, target));
        else
            scroller.ScrollToHorizontalOffset(Math.Max(0, target));
    }

    protected override DependencyObject GetContainerForItemOverride() => (DependencyObject)_make();

    protected override bool IsItemItsOwnContainerOverride(object item) => item is IRow;

    protected override void PrepareContainerForItemOverride(DependencyObject element, object item)
    {
        if (element is IRow row && item is int index)
            row.Bind(index);
    }
}

/// <summary>Small builders for Finder's controls, drawn in its own palette.</summary>
internal static class Parts
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");

    public static TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null) => new()
    {
        Text = text,
        FontFamily = Font,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static LucideIcon Icon(Geometry data, double size, Brush brush) => new() { Data = data, Size = size, Brush = brush, IsHitTestVisible = false };

    public static Border Line(Brush brush, bool vertical = false) => vertical
        ? new Border { Width = 1, Background = brush, HorizontalAlignment = HorizontalAlignment.Right }
        : new Border { Height = 1, Background = brush, VerticalAlignment = VerticalAlignment.Bottom };

    /// <summary>A flat button: its content on a background that shows on hover, in <paramref name="hover"/>.</summary>
    public static FlatButton Button(object content, string name, double width, double height, double corner, Brush hover, Action click) =>
        new(content, name, width, height, corner, hover, click);

    public static Geometry Frozen(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    /// <summary>The mock's gallery glyph: a stage over three thumbs.</summary>
    public static readonly Geometry Gallery = Frozen("M5,4 H19 a2,2 0 0 1 2,2 V13 a2,2 0 0 1 -2,2 H5 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z M4,20 H8 M10,20 H14 M16,20 H20");

    public static readonly Geometry Usb = Frozen("M9,2 H15 V7 H9 Z M9,7 H15 a2,2 0 0 1 2,2 V20 a2,2 0 0 1 -2,2 H9 a2,2 0 0 1 -2,-2 V9 a2,2 0 0 1 2,-2 Z");

    public static readonly Geometry Desktop = Frozen("M4,4 H20 a2,2 0 0 1 2,2 V15 a2,2 0 0 1 -2,2 H4 a2,2 0 0 1 -2,-2 V6 a2,2 0 0 1 2,-2 Z M8,21 H16 M12,17 V21");

    public static readonly Geometry Restore = Frozen("M8,8 H18 a2,2 0 0 1 2,2 V18 a2,2 0 0 1 -2,2 H8 a2,2 0 0 1 -2,-2 V10 a2,2 0 0 1 2,-2 Z M10,4 H20 a2,2 0 0 1 2,2 V14");

    public static bool Ctrl => (Keyboard.Modifiers & ModifierKeys.Control) != 0;

    public static bool Shift => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;
}

/// <summary>
/// A flat button: a real <see cref="ButtonBase"/> (keyboard, automation, IsEnabled) drawn as a rounded rectangle that
/// lights on hover.
/// </summary>
internal sealed class FlatButton : System.Windows.Controls.Button
{
    private readonly Brush _hover;
    private readonly Action _click;

    public FlatButton(object content, string name, double width, double height, double corner, Brush hover, Action click)
    {
        _hover = hover;
        _click = click;
        Width = width;
        Height = height;
        Focusable = false;
        Background = Brushes.Transparent;
        Content = content;
        AutomationProperties.SetName(this, name);
        ToolTip = name;
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(corner));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        Template = new ControlTemplate(typeof(System.Windows.Controls.Button)) { VisualTree = border };
        MouseEnter += (_, _) => Lit = true;
        MouseLeave += (_, _) => Lit = false;
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.4;
    }

    /// <summary>The background it lights with; the caption's Close swaps it.</summary>
    public Brush? HoverBrush { get; set; }

    /// <summary>The background of a segment that's on (the view that shows).</summary>
    public Brush? OnBrush { get; set; }

    private bool _lit, _on;

    /// <summary>Lit by the hover, or by Windows' own hit test for Snap layouts' maximize.</summary>
    public bool Lit
    {
        get => _lit;
        set
        {
            _lit = value;
            Paint();
        }
    }

    public bool On
    {
        get => _on;
        set
        {
            _on = value;
            Paint();
        }
    }

    private void Paint() =>
        Background = _on && OnBrush is not null ? OnBrush : _lit && IsEnabled ? HoverBrush ?? _hover : Brushes.Transparent;

    protected override void OnClick()
    {
        base.OnClick();
        _click();
    }
}
