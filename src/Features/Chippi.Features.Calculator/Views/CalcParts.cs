// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Chippi.UI.Controls;

namespace Chippi.Features.Calculator.Views;

/// <summary>What a key looks like: a digit, a function (AC, ±, %, the scientific keys) or an operator.</summary>
internal enum KeyKind { Digit, Function, Operator }

/// <summary>Small builders in Calculator's palette.</summary>
internal static class CalcParts
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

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

    public static readonly Geometry Swap = Frozen("M7,4 L3,8 L7,12 M3,8 H17 M17,20 L21,16 L17,12 M21,16 H7");

    public static Geometry Frozen(string path)
    {
        var geometry = Geometry.Parse(path);
        geometry.Freeze();
        return geometry;
    }
}

/// <summary>
/// A flat button: a real <see cref="Button"/> (automation, IsEnabled) drawn as a rounded rectangle that lights on hover. Focusable off: the
/// window takes every key itself.
/// </summary>
internal class FlatButton : Button
{
    private readonly Brush _hover;
    private readonly Action _click;
    private bool _lit;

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
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(corner));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding(nameof(Padding)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetBinding(HorizontalAlignmentProperty, new System.Windows.Data.Binding(nameof(HorizontalContentAlignment)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        border.AppendChild(presenter);
        Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        MouseEnter += (_, _) => Lit = true;
        MouseLeave += (_, _) => Lit = false;
        IsEnabledChanged += (_, _) => Opacity = IsEnabled ? 1 : 0.35;
    }

    /// <summary>The background it lights with; the caption's Close swaps it.</summary>
    public Brush? HoverBrush { get; set; }

    /// <summary>A background shown when not lit (a pill's).</summary>
    public Brush Rest { get; set; } = Brushes.Transparent;

    public bool Lit
    {
        get => _lit;
        set
        {
            _lit = value;
            Background = _lit && IsEnabled ? HoverBrush ?? _hover : Rest;
        }
    }

    /// <summary>Runs the click, as a press would (tests, and a raised Click doesn't run OnClick).</summary>
    public void Press() => _click();

    protected override void OnClick()
    {
        base.OnClick();
        _click();
    }
}

/// <summary>A key of the pad: its kind's color, white with orange type while its operator waits, brighter while pressed.</summary>
internal sealed class PadKey : Button
{
    private readonly CalcPalette _palette;
    private readonly KeyKind _kind;
    private readonly Action _press;
    private readonly TextBlock _label;
    private readonly Border _shine;
    private bool _lit, _down, _marked;

    public PadKey(string label, KeyKind kind, CalcPalette palette, Action press, bool wide = false, bool small = false)
    {
        _palette = palette;
        _kind = kind;
        _press = press;
        Focusable = false;
        IsTabStop = false;
        AutomationProperties.SetName(this, label);
        _label = new TextBlock
        {
            Text = label,
            FontFamily = CalcParts.Font,
            FontSize = kind == KeyKind.Operator ? 28 : small ? 16 : kind == KeyKind.Function ? 17 : 24,
            VerticalAlignment = VerticalAlignment.Center,
            HorizontalAlignment = wide ? HorizontalAlignment.Left : HorizontalAlignment.Center,
            Margin = wide ? new Thickness(28, 0, 0, 0) : new Thickness(0),
        };
        _shine = new Border { Background = palette.Light ? new SolidColorBrush(Color.FromArgb(0x70, 255, 255, 255)) : new SolidColorBrush(Color.FromArgb(0x48, 255, 255, 255)), Visibility = Visibility.Collapsed, IsHitTestVisible = false };
        var grid = new Grid();
        grid.Children.Add(_shine);
        grid.Children.Add(_label);
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.AppendChild(new FrameworkElementFactory(typeof(ContentPresenter)));
        Template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        Content = grid;
        Paint();
    }

    public string Label
    {
        get => _label.Text;
        set
        {
            _label.Text = value;
            AutomationProperties.SetName(this, value);
        }
    }

    /// <summary>The operator waiting for its number, or 2nd while it's on.</summary>
    public bool Lit
    {
        get => _lit;
        set
        {
            if (_lit == value)
                return;
            _lit = value;
            Paint();
        }
    }

    /// <summary>mr with something in memory: its type in orange.</summary>
    public bool Marked
    {
        get => _marked;
        set
        {
            _marked = value;
            Paint();
        }
    }

    /// <summary>Drawn pressed: under the pointer's press, or for a moment after its key on the keyboard.</summary>
    public bool Down
    {
        get => _down;
        set
        {
            _down = value;
            _shine.Visibility = value ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public void Press() => _press();

    private void Paint()
    {
        switch (_kind)
        {
            case KeyKind.Operator:
                Background = _lit ? CalcPalette.White : CalcPalette.Operator;
                _label.Foreground = _lit ? CalcPalette.Operator : CalcPalette.White;
                break;
            case KeyKind.Function:
                Background = _lit ? _palette.Digit : _palette.Function;
                _label.Foreground = _marked ? CalcPalette.Operator : _palette.Text;
                break;
            default:
                Background = _palette.Digit;
                _label.Foreground = _palette.Text;
                break;
        }
    }

    protected override void OnPreviewMouseLeftButtonDown(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        Down = true;
    }

    protected override void OnPreviewMouseLeftButtonUp(System.Windows.Input.MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonUp(e);
        Down = false;
    }

    protected override void OnMouseLeave(System.Windows.Input.MouseEventArgs e)
    {
        base.OnMouseLeave(e);
        Down = false;
    }

    protected override void OnClick()
    {
        base.OnClick();
        _press();
    }
}
