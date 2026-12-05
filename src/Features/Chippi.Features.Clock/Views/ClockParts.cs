// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace Chippi.Features.Clock.Views;

/// <summary>Clock's colors, dark and light, from the mock (X:\Gathr\Designs\Chippi\macos-clock). The window follows the app theme.</summary>
internal sealed class ClockPalette
{
    private ClockPalette(bool light)
    {
        Light = light;
        Window = light ? Solid(0xF7, 0xF7, 0xF9) : Solid(0x1C, 0x1C, 0x20);
        Text = light ? Solid(0x1A, 0x1A, 0x1A) : Solid(0xF2, 0xF2, 0xF4);
        Text2 = light ? Solid(0x6D, 0x6D, 0x75) : Solid(0x9D, 0x9D, 0xA6);
        Line = light ? Solid(0, 0, 0, 0.08) : Solid(255, 255, 255, 0.08);
        Card = light ? Solid(0, 0, 0, 0.04) : Solid(255, 255, 255, 0.05);
        Hover = light ? Solid(0, 0, 0, 0.05) : Solid(255, 255, 255, 0.06);
        Sheet = light ? Solid(0xFF, 0xFF, 0xFF) : Solid(44, 44, 52, 0.98);
        SheetLine = light ? Solid(0, 0, 0, 0.08) : Solid(255, 255, 255, 0.08);
        Dim = Solid(0, 0, 0, light ? 0.18 : 0.35);
    }

    public static ClockPalette For(bool light) => new(light);

    public bool Light { get; }
    public Brush Window { get; }
    public Brush Text { get; }
    public Brush Text2 { get; }
    public Brush Line { get; }
    public Brush Card { get; }
    public Brush Hover { get; }
    public Brush Sheet { get; }
    public Brush SheetLine { get; }
    public Brush Dim { get; }

    public static readonly Brush Orange = Solid(0xFF, 0x9F, 0x0A);
    public static readonly Brush Green = Solid(0x30, 0xD1, 0x58);
    public static readonly Brush Red = Solid(0xFF, 0x45, 0x3A);
    public static readonly Brush Gray = Solid(127, 127, 140);
    public static readonly Brush Segment = Solid(127, 127, 140, 0.16);
    public static readonly Brush SegmentOn = Solid(127, 127, 140, 0.4);
    public static readonly Brush SwitchOff = Solid(127, 127, 140, 0.35);
    public static readonly Brush CloseHover = Solid(0xC4, 0x2B, 0x1C);

    public static SolidColorBrush Solid(byte r, byte g, byte b, double a = 1)
    {
        var brush = new SolidColorBrush(Color.FromArgb((byte)Math.Round(a * 255), r, g, b));
        brush.Freeze();
        return brush;
    }
}

internal static class ClockParts
{
    public static readonly FontFamily Font = new("Segoe UI Variable Text, Segoe UI");
    public static readonly FontFamily Display = new("Segoe UI Variable Display, Segoe UI");

    public static TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null, FontFamily? font = null) => new()
    {
        Text = text,
        FontFamily = font ?? Font,
        FontSize = size,
        Foreground = brush,
        FontWeight = weight ?? FontWeights.Normal,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>Digits that don't jump as they change (the stopwatch, the timers).</summary>
    public static TextBlock Digits(string text, double size, Brush brush)
    {
        var block = Text(text, size, brush, FontWeights.ExtraLight, Display);
        System.Windows.Documents.Typography.SetNumeralAlignment(block, FontNumeralAlignment.Tabular);
        return block;
    }

    /// <summary>"6:30" and "AM" apart, in this PC's culture (a 24-hour culture gives "18:30" and nothing).</summary>
    public static (string Time, string Mark) Split(DateTime time)
    {
        var culture = CultureInfo.CurrentCulture;
        string full = time.ToString("t", culture);
        string mark = time.Hour < 12 ? culture.DateTimeFormat.AMDesignator : culture.DateTimeFormat.PMDesignator;
        if (mark.Length > 0 && full.Contains(mark, StringComparison.Ordinal))
            return (full.Replace(mark, "", StringComparison.Ordinal).Trim(), mark);
        return (full, "");
    }

    /// <summary>"06:12" or "1:06:12" for a timer; "03:47.92" for the stopwatch.</summary>
    public static string Span(TimeSpan span, bool hundredths = false)
    {
        if (hundredths)
            return span.TotalHours >= 1
                ? $"{(int)span.TotalHours}:{span.Minutes:00}:{span.Seconds:00}.{span.Milliseconds / 10:00}"
                : $"{span.Minutes:00}:{span.Seconds:00}.{span.Milliseconds / 10:00}";
        var rounded = TimeSpan.FromSeconds(Math.Ceiling(span.TotalSeconds - 0.0005));
        return rounded.TotalHours >= 1 ? $"{(int)rounded.TotalHours}:{rounded.Minutes:00}:{rounded.Seconds:00}" : $"{rounded.Minutes:00}:{rounded.Seconds:00}";
    }

    /// <summary>"10 min", "1 h 30 min", "45 s" for a recent timer.</summary>
    public static string Short(TimeSpan span)
    {
        var parts = new List<string>();
        if (span.Hours > 0 || span.Days > 0) parts.Add($"{(int)span.TotalHours} h");
        if (span.Minutes > 0) parts.Add($"{span.Minutes} min");
        if (span.Seconds > 0) parts.Add($"{span.Seconds} s");
        return parts.Count == 0 ? "0 s" : string.Join(" ", parts);
    }
}

/// <summary>A flat button: content on a background that lights on hover. Not focusable unless asked: the window takes its keys.</summary>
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
    }

    public Brush? HoverBrush { get; set; }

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

    public void Press() => _click();

    protected override void OnClick()
    {
        base.OnClick();
        _click();
    }
}

/// <summary>The mock's round button: a tinted disc with a ring of its color around a gap ("Start", "Lap", "Pause").</summary>
internal sealed class RoundButton : Button
{
    private readonly Action _click;
    private readonly TextBlock _label;
    private readonly Border _disc, _ring;

    public RoundButton(string label, Brush color, double size, Brush window, Action click, double fontSize = 16)
    {
        _click = click;
        Focusable = false;
        Width = Height = size + 10;
        _label = ClockParts.Text(label, fontSize, color);
        _label.HorizontalAlignment = HorizontalAlignment.Center;
        _disc = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Child = _label };
        _ring = new Border { CornerRadius = new CornerRadius((size + 10) / 2), BorderThickness = new Thickness(2), Padding = new Thickness(3), Child = _disc, Background = window };
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        Template = new ControlTemplate(typeof(Button)) { VisualTree = presenter };
        Content = _ring;
        Set(label, color);
    }

    public string Label => _label.Text;

    public void Set(string label, Brush color)
    {
        _label.Text = label;
        AutomationProperties.SetName(this, label);
        _label.Foreground = color;
        _ring.BorderBrush = color;
        var c = ((SolidColorBrush)color).Color;
        _disc.Background = new SolidColorBrush(Color.FromArgb(0x40, c.R, c.G, c.B));
    }

    public void Press() => _click();

    protected override void OnClick()
    {
        base.OnClick();
        _click();
    }
}

/// <summary>An on/off switch drawn as the mock's (green when on).</summary>
internal sealed class Switch : Button
{
    private readonly Border _track, _knob;
    private bool _on;

    public Switch(bool on, Action<bool> changed)
    {
        Focusable = false;
        Width = 42;
        Height = 24;
        _knob = new Border { Width = 20, Height = 20, CornerRadius = new CornerRadius(10), Background = Brushes.White, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(2) };
        _track = new Border { CornerRadius = new CornerRadius(12), Child = _knob };
        Template = new ControlTemplate(typeof(Button)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
        Content = _track;
        Click += (_, _) =>
        {
            On = !_on;
            changed(_on);
        };
        On = on;
    }

    public bool On
    {
        get => _on;
        set
        {
            _on = value;
            AutomationProperties.SetName(this, value ? "On" : "Off");
            _track.Background = value ? ClockPalette.Green : ClockPalette.SwitchOff;
            _knob.Margin = value ? new Thickness(20, 2, 2, 2) : new Thickness(2);
        }
    }

    /// <summary>Flips it as a press does (tests).</summary>
    public void Press() => OnClick();
}

/// <summary>An analog face: the hours, two hands and an orange hub; dark at night, as the mock's.</summary>
internal sealed class Face : FrameworkElement
{
    private DateTime _time;
    private bool _night;

    public Face(double size)
    {
        Width = Height = size;
    }

    public void Show(DateTime time, bool night)
    {
        if (_time.Hour == time.Hour && _time.Minute == time.Minute && _night == night)
            return;
        _time = time;
        _night = night;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double s = Width / 100;
        var bg = _night ? ClockPalette.Solid(0x1A, 0x1A, 0x1E) : ClockPalette.Solid(0xF4, 0xF4, 0xF6);
        var fg = _night ? ClockPalette.Solid(0xF4, 0xF4, 0xF6) : ClockPalette.Solid(0x1A, 0x1A, 0x1E);
        dc.DrawEllipse(bg, null, new Point(50 * s, 50 * s), 48 * s, 48 * s);
        var typeface = new Typeface(ClockParts.Font, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        for (int i = 0; i < 12; i++)
        {
            double a = i * 30 * Math.PI / 180;
            var text = new FormattedText((i == 0 ? 12 : i).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight, typeface, 10 * s, fg, 1.0);
            dc.DrawText(text, new Point(50 * s + 38 * s * Math.Sin(a) - text.Width / 2, 50 * s - 38 * s * Math.Cos(a) - text.Height / 2));
        }
        double hour = ((_time.Hour % 12) + _time.Minute / 60.0) * 30, minute = _time.Minute * 6;
        Hand(dc, fg, hour, 24 * s, 3.5 * s, s);
        Hand(dc, fg, minute, 36 * s, 2 * s, s);
        dc.DrawEllipse(ClockPalette.Orange, null, new Point(50 * s, 50 * s), 3 * s, 3 * s);
    }

    private static void Hand(DrawingContext dc, Brush brush, double degrees, double length, double width, double s)
    {
        double a = degrees * Math.PI / 180;
        var pen = new Pen(brush, width) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        dc.DrawLine(pen, new Point(50 * s, 50 * s), new Point(50 * s + length * Math.Sin(a), 50 * s - length * Math.Cos(a)));
    }
}

/// <summary>A timer's ring: the track, and the time left in orange from the top.</summary>
internal sealed class Ring : FrameworkElement
{
    private readonly double _thickness;
    private double _fraction = 1;

    public Ring(double size, double thickness)
    {
        Width = Height = size;
        _thickness = thickness;
    }

    public double Fraction
    {
        get => _fraction;
        set
        {
            value = Math.Clamp(value, 0, 1);
            if (Math.Abs(value - _fraction) < 0.0005)
                return;
            _fraction = value;
            InvalidateVisual();
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double r = (Width - _thickness) / 2;
        var center = new Point(Width / 2, Height / 2);
        dc.DrawEllipse(null, new Pen(ClockPalette.Solid(127, 127, 140, 0.25), _thickness), center, r, r);
        if (_fraction <= 0)
            return;
        var pen = new Pen(ClockPalette.Orange, _thickness) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        if (_fraction >= 0.9999)
        {
            dc.DrawEllipse(null, pen, center, r, r);
            return;
        }
        double angle = _fraction * 2 * Math.PI;
        var start = new Point(center.X, center.Y - r);
        var end = new Point(center.X + r * Math.Sin(angle), center.Y - r * Math.Cos(angle));
        var figure = new PathFigure { StartPoint = start, IsClosed = false };
        figure.Segments.Add(new ArcSegment(end, new Size(r, r), 0, angle > Math.PI, SweepDirection.Clockwise, true));
        dc.DrawGeometry(null, pen, new PathGeometry([figure]));
    }
}

internal static class KeyboardExtensions
{
    public static bool Ctrl => (Keyboard.Modifiers & ModifierKeys.Control) != 0;
}
