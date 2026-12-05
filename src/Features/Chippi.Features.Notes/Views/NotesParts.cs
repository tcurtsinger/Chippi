// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Shapes;
using Chippi.UI.Controls;

namespace Chippi.Features.Notes.Views;

// FlatButton is Finder's (Chippi.Features.Finder.Views.Parts, internal there), as Activity Monitor copies it.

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

    /// <summary>A press, as a click makes it (tests: a raised Click event doesn't run OnClick).</summary>
    internal void Press() => OnClick();

    protected override void OnClick()
    {
        base.OnClick();
        _click();
    }
}

/// <summary>Small builders for Notes' controls, in its own palette, and the mock's glyphs.</summary>
internal static class Parts
{
    public static TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null) => new()
    {
        Text = text,
        FontFamily = NotesPalette.Ui,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    public static LucideIcon Icon(Geometry data, double size, Brush brush) => new() { Data = data, Size = size, Brush = brush, IsHitTestVisible = false };

    public static FlatButton Button(object content, string name, double width, double height, double corner, Brush hover, Action click) =>
        new(content, name, width, height, corner, hover, click);

    public static Geometry Frozen(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }

    // The mock's glyphs (24-unit paths).
    public static readonly Geometry Folder = LucideIcons.Folder;
    public static readonly Geometry List = Frozen("M8,6 H21 M8,12 H21 M8,18 H21 M3,6 h0.01 M3,12 h0.01 M3,18 h0.01");
    public static readonly Geometry Check = Frozen("M12,3 a9,9 0 1 0 0,18 a9,9 0 1 0 0,-18 Z M8,12 l3,3 l5,-6");
    public static readonly Geometry Delete = Frozen("M3,6 H21 M8,6 V4 H16 V6 M19,6 L18,20 H6 L5,6");
    public static readonly Geometry NewNote = Frozen("M12,20 h9 M16.5,3.5 a2.1,2.1 0 0 1 3,3 L7,19 l-4,1 l1,-4 Z");
    public static readonly Geometry Pin = Frozen("M12,17 v5 M9,10.8 V4 h6 v6.8 l2,3.2 H7 Z");
    public static readonly Geometry NewFolder = Frozen("M20,20 a2,2 0 0 0 2,-2 V8 a2,2 0 0 0 -2,-2 H12.1 a2,2 0 0 1 -1.69,-0.9 L9.6,3.9 A2,2 0 0 0 7.93,3 H4 a2,2 0 0 0 -2,2 V18 a2,2 0 0 0 2,2 Z M12,10 v6 M9,13 h6");
    public static readonly Geometry Restore = Frozen("M8,8 H18 a2,2 0 0 1 2,2 V18 a2,2 0 0 1 -2,2 H8 a2,2 0 0 1 -2,-2 V10 a2,2 0 0 1 2,-2 Z M10,4 H20 a2,2 0 0 1 2,2 V14");

    /// <summary>A text field with no chrome: the box around it draws the field.</summary>
    public static ControlTemplate BareField()
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer));
        host.Name = "PART_ContentHost";
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
    }

    public static readonly Style FocusRing = MakeFocusRing();

    private static Style MakeFocusRing()
    {
        var ring = new FrameworkElementFactory(typeof(Rectangle));
        ring.SetValue(Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(0xE8, 0xBA, 0x3C)));
        ring.SetValue(Shape.StrokeThicknessProperty, 2.0);
        ring.SetValue(Rectangle.RadiusXProperty, 8.0);
        ring.SetValue(Rectangle.RadiusYProperty, 8.0);
        ring.SetValue(FrameworkElement.MarginProperty, new Thickness(-2));
        var style = new Style(typeof(Control));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = ring }));
        style.Seal();
        return style;
    }
}
