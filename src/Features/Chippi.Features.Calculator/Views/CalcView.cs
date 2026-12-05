// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Chippi.Core.Calculation;
using Chippi.Features.Calculator.Engine;
using Chippi.UI.Controls;

namespace Chippi.Features.Calculator.Views;

/// <summary>
/// The window's content (the mock, X:\Gathr\Designs\Chippi\macos-calculator): the caption buttons, the line and the answer, Convert's row,
/// the pad (Basic's 4 columns, Scientific's 10) and History beside it. Takes every key itself (<see cref="Key"/>, <see cref="Type"/>).
/// </summary>
internal sealed class CalcView : Border
{
    public const double BasicWidth = 296, ScientificWidth = 740, HistoryWidth = 240, KeyHeight = 62, CaptionHeight = 32;

    private static readonly (string Label, CalcKey Key, KeyKind Kind)[] Basic =
    [
        ("AC", CalcKey.Clear, KeyKind.Function), ("±", CalcKey.Negate, KeyKind.Function), ("%", CalcKey.Percent, KeyKind.Function), ("÷", CalcKey.Divide, KeyKind.Operator),
        ("7", CalcKey.D7, KeyKind.Digit), ("8", CalcKey.D8, KeyKind.Digit), ("9", CalcKey.D9, KeyKind.Digit), ("×", CalcKey.Multiply, KeyKind.Operator),
        ("4", CalcKey.D4, KeyKind.Digit), ("5", CalcKey.D5, KeyKind.Digit), ("6", CalcKey.D6, KeyKind.Digit), ("−", CalcKey.Subtract, KeyKind.Operator),
        ("1", CalcKey.D1, KeyKind.Digit), ("2", CalcKey.D2, KeyKind.Digit), ("3", CalcKey.D3, KeyKind.Digit), ("+", CalcKey.Add, KeyKind.Operator),
        ("0", CalcKey.D0, KeyKind.Digit), (".", CalcKey.Point, KeyKind.Digit), ("=", CalcKey.Equals, KeyKind.Operator),
    ];

    private static readonly (string Label, string Second, CalcKey Key)[] Scientific =
    [
        ("(", "(", CalcKey.Open), (")", ")", CalcKey.Close), ("mc", "mc", CalcKey.MemoryClear), ("m+", "m+", CalcKey.MemoryAdd), ("m−", "m−", CalcKey.MemorySubtract), ("mr", "mr", CalcKey.MemoryRecall),
        ("2nd", "2nd", CalcKey.Second), ("x²", "x²", CalcKey.Square), ("x³", "x³", CalcKey.Cube), ("xʸ", "xʸ", CalcKey.Power), ("eˣ", "eˣ", CalcKey.Exp), ("10ˣ", "2ˣ", CalcKey.TenPower),
        ("¹/x", "¹/x", CalcKey.Reciprocal), ("√x", "√x", CalcKey.Sqrt), ("∛x", "∛x", CalcKey.Cbrt), ("ʸ√x", "ʸ√x", CalcKey.Root), ("ln", "ln", CalcKey.Ln), ("log₁₀", "log₂", CalcKey.Log10),
        ("x!", "x!", CalcKey.Factorial), ("sin", "sin⁻¹", CalcKey.Sin), ("cos", "cos⁻¹", CalcKey.Cos), ("tan", "tan⁻¹", CalcKey.Tan), ("e", "e", CalcKey.E), ("EE", "EE", CalcKey.EE),
        ("Rad", "Rad", CalcKey.Angle), ("sinh", "sinh⁻¹", CalcKey.Sinh), ("cosh", "cosh⁻¹", CalcKey.Cosh), ("tanh", "tanh⁻¹", CalcKey.Tanh), ("π", "π", CalcKey.Pi), ("Rand", "Rand", CalcKey.Rand),
    ];

    private readonly CalcKeys _pad;
    private readonly CalcPalette _palette;
    private readonly Dictionary<CalcKey, PadKey> _keys = [];
    private readonly Dictionary<CalcKey, string[]> _labels = [];
    private readonly TextBlock _line, _answer, _angle;
    private readonly DispatcherTimer _flash;
    private PadKey? _flashed;
    private StackPanel _history = null!;
    private ScrollViewer _historyScroll = null!;
    private TextBlock? _converted;
    private FlatButton? _measure, _from, _to;
    private CalcSum? _recalled;

    public CalcView(CalcKeys pad, CalcPalette palette, CalculatorSettings settings)
    {
        _pad = pad;
        _palette = palette;
        Settings = settings;
        Focusable = true;
        FocusVisualStyle = null;
        _line = new TextBlock { FontFamily = CalcParts.Font, FontSize = 16, Foreground = palette.Text2, Height = 22, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis };
        _answer = new TextBlock { FontFamily = CalcParts.Display, FontWeight = FontWeights.Light, Foreground = palette.Text, LineHeight = 76, LineStackingStrategy = LineStackingStrategy.BlockLineHeight, Height = 76, TextAlignment = TextAlignment.Right };
        _angle = CalcParts.Text("Rad", 13, palette.Text2);
        _flash = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(110) };
        _flash.Tick += (_, _) =>
        {
            _flash.Stop();
            if (_flashed is { } key)
                key.Down = false;
            _flashed = null;
        };
        _pad.Angles = settings.Angles;
        _pad.Changed += Show;
        Build();
    }

    public CalcKeys Pad => _pad;

    /// <summary>The view, History shown, Convert's units; the window saves it when it changes.</summary>
    public CalculatorSettings Settings { get; private set; }

    public event Action<CalculatorSettings>? SettingsChanged;

    public Action? Minimize { get; set; }

    public Action? Close { get; set; }

    /// <summary>Ctrl+C and Ctrl+V: the window's clipboard, through the shell's hub.</summary>
    public Action? Copy { get; set; }

    public Action? Paste { get; set; }

    internal FlatButton MinimizeButton { get; private set; } = null!;

    internal FlatButton MaximizeButton { get; private set; } = null!;

    internal FlatButton CloseButton { get; private set; } = null!;

    internal FlatButton? ClearHistoryButton { get; private set; }

    internal FlatButton? SwapButton => _swap;

    private FlatButton? _swap;

    /// <summary>The pad's key, for the tests and the shots.</summary>
    internal PadKey KeyOf(CalcKey key) => _keys[key];

    internal string Answer => _answer.Text;

    internal double AnswerSize => _answer.FontSize;

    internal string LineText => _line.Text;

    internal string? Converted => _converted?.Text;

    internal IReadOnlyList<FlatButton> HistoryRows => _history.Children.OfType<FlatButton>().ToList();

    internal double MainWidth => Settings.View == CalcMode.Scientific ? ScientificWidth : BasicWidth;

    public void Detach() => _pad.Changed -= Show;

    /// <summary>Switches the view (Ctrl+1–3) or History (Ctrl+T); the window sizes to it.</summary>
    public void Change(CalculatorSettings settings)
    {
        if (settings == Settings)
            return;
        bool rebuild = settings.View != Settings.View || settings.History != Settings.History;
        Settings = settings;
        if (rebuild)
            Build();
        else
            Show();
        SettingsChanged?.Invoke(settings);
    }

    private void Build()
    {
        _keys.Clear();
        _labels.Clear();
        bool scientific = Settings.View == CalcMode.Scientific;
        _pad.Digits = scientific ? 16 : 9;
        double width = MainWidth;

        var main = new StackPanel { Width = width };
        main.Children.Add(Caption());

        var display = new Grid { Margin = new Thickness(18, 0, 18, 10) };
        var lines = new StackPanel();
        Detach(_line);
        Detach(_answer);
        lines.Children.Add(_line);
        lines.Children.Add(_answer);
        display.Children.Add(lines);
        Detach(_angle);
        _angle.VerticalAlignment = VerticalAlignment.Bottom;
        _angle.HorizontalAlignment = HorizontalAlignment.Left;
        _angle.Margin = new Thickness(0, 0, 0, 14);
        display.Children.Add(_angle);
        main.Children.Add(display);

        _converted = null;
        _measure = _from = _to = _swap = null;
        if (Settings.View == CalcMode.Convert)
            main.Children.Add(ConvertRow());
        main.Children.Add(Keys(scientific, width));

        var root = new StackPanel { Orientation = Orientation.Horizontal };
        root.Children.Add(main);
        ClearHistoryButton = null;
        if (Settings.History)
            root.Children.Add(HistoryPanel());
        Child = root;
        Show();
    }

    private static void Detach(FrameworkElement element)
    {
        if (element.Parent is Panel panel)
            panel.Children.Remove(element);
    }

    private Grid Caption()
    {
        var caps = new Grid { Height = CaptionHeight, Background = Brushes.Transparent };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right };
        MinimizeButton = Chrome(new FlatButton(CalcParts.Icon(LucideIcons.Minus, 14, _palette.Text2), "Minimize", 46, CaptionHeight, 0, _palette.Hover, () => Minimize?.Invoke()));
        MaximizeButton = Chrome(new FlatButton(CalcParts.Icon(LucideIcons.Square, 12, _palette.Text2), "Maximize", 46, CaptionHeight, 0, _palette.Hover, () => { }) { IsEnabled = false, Opacity = 0.35 });
        var closeGlyph = CalcParts.Icon(LucideIcons.Close, 14, _palette.Text2);
        CloseButton = Chrome(new FlatButton(closeGlyph, "Close", 46, CaptionHeight, 0, _palette.Hover, () => Close?.Invoke()) { HoverBrush = CalcPalette.CloseHover });
        CloseButton.MouseEnter += (_, _) => closeGlyph.Brush = Brushes.White;
        CloseButton.MouseLeave += (_, _) => closeGlyph.Brush = _palette.Text2;
        buttons.Children.Add(MinimizeButton);
        buttons.Children.Add(MaximizeButton);
        buttons.Children.Add(CloseButton);
        caps.Children.Add(buttons);
        return caps;
    }

    private static FlatButton Chrome(FlatButton button)
    {
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    private Grid Keys(bool scientific, double width)
    {
        int columns = scientific ? 10 : 4;
        var grid = new Grid { Width = width, Background = _palette.Line };
        for (int c = 0; c < columns; c++)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        for (int r = 0; r < 5; r++)
            grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(KeyHeight + 1) });
        int offset = scientific ? 6 : 0;
        if (scientific)
            for (int i = 0; i < Scientific.Length; i++)
            {
                var (label, second, key) = Scientific[i];
                Place(grid, new PadKey(label, KeyKind.Function, _palette, () => Press(key), small: true), key, i / 6, i % 6, 1);
                _labels[key] = [label, second];
            }
        int at = 0;
        for (int r = 0; r < 5; r++)
        {
            int c = 0;
            while (c < 4 && at < Basic.Length)
            {
                var (label, key, kind) = Basic[at++];
                bool wide = key == CalcKey.D0;
                Place(grid, new PadKey(label, kind, _palette, () => Press(key), wide), key, r, offset + c, wide ? 2 : 1);
                c += wide ? 2 : 1;
            }
        }
        return grid;
    }

    private void Place(Grid grid, PadKey key, CalcKey which, int row, int column, int span)
    {
        key.Margin = new Thickness(column > 0 ? 1 : 0, 1, 0, 0);
        Grid.SetRow(key, row);
        Grid.SetColumn(key, column);
        Grid.SetColumnSpan(key, span);
        grid.Children.Add(key);
        _keys[which] = key;
    }

    private DockPanel ConvertRow()
    {
        var row = new DockPanel { Margin = new Thickness(7, 0, 12, 12), LastChildFill = true };
        var pills = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
        DockPanel.SetDock(pills, Dock.Left);
        _measure = Pill(Settings.Measure, "Measure", () => Choose(_measure!, Chippi.Core.Calculation.Calculator.Measures.Select(m => m.Name), Settings.Measure, name =>
        {
            var units = Chippi.Core.Calculation.Calculator.Measures.First(m => m.Name == name).Units;
            Change(Settings with { Measure = name, From = units[0], To = units.Count > 1 ? units[1] : units[0] });
        }));
        _from = Pill(Settings.From, "From", () => Choose(_from!, UnitsOf(Settings.Measure), Settings.From, unit => Change(Settings with { From = unit })));
        _swap = new FlatButton(CalcParts.Icon(CalcParts.Swap, 16, _palette.Text2), "Swap units", 24, 24, 6, _palette.Hover, () => Change(Settings with { From = Settings.To, To = Settings.From }))
        {
            Margin = new Thickness(5, 0, 0, 0),
        };
        _to = Pill(Settings.To, "To", () => Choose(_to!, UnitsOf(Settings.Measure), Settings.To, unit => Change(Settings with { To = unit })));
        pills.Children.Add(_measure);
        pills.Children.Add(_from);
        pills.Children.Add(_swap);
        pills.Children.Add(_to);
        row.Children.Add(pills);
        _converted = new TextBlock { FontFamily = CalcParts.Font, FontSize = 20, FontWeight = FontWeights.Light, Foreground = _palette.Text, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        row.Children.Add(_converted);
        return row;
    }

    private static IEnumerable<string> UnitsOf(string measure) =>
        Chippi.Core.Calculation.Calculator.Measures.FirstOrDefault(m => m.Name == measure)?.Units ?? [];

    private FlatButton Pill(string text, string name, Action open)
    {
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        content.Children.Add(CalcParts.Text(text, 12, _palette.Text));
        content.Children.Add(new TextBlock { Text = " ▾", FontSize = 10, Foreground = _palette.Text2, VerticalAlignment = VerticalAlignment.Center });
        var pill = new FlatButton(content, name, double.NaN, 22, 6, _palette.Hover, open)
        {
            Rest = _palette.Pill,
            Padding = new Thickness(7, 0, 7, 0),
            Margin = new Thickness(5, 0, 0, 0),
        };
        pill.Lit = false;
        return pill;
    }

    private void Choose(FrameworkElement under, IEnumerable<string> choices, string current, Action<string> pick)
    {
        var menu = new ContextMenu { PlacementTarget = under, Placement = PlacementMode.Bottom };
        foreach (string choice in choices)
        {
            var item = new MenuItem { Header = choice, IsCheckable = true, IsChecked = choice == current };
            item.Click += (_, _) => pick(choice);
            menu.Items.Add(item);
        }
        menu.IsOpen = true;
    }

    private Border HistoryPanel()
    {
        var panel = new DockPanel { Width = HistoryWidth - 1 }; // and its 1 px edge
        var head = new Grid { Height = 32, Margin = new Thickness(12, 0, 12, 0) };
        head.Children.Add(CalcParts.Text("History", 13, _palette.Text, FontWeights.SemiBold));
        ClearHistoryButton = new FlatButton(CalcParts.Text("Clear", 12, _palette.Text), "Clear", double.NaN, 22, 6, _palette.Hover, () =>
        {
            _recalled = null;
            _pad.ClearHistory();
        })
        {
            Rest = _palette.Pill,
            Padding = new Thickness(10, 0, 10, 0),
            HorizontalAlignment = HorizontalAlignment.Right,
        };
        ClearHistoryButton.Lit = false;
        WindowChrome.SetIsHitTestVisibleInChrome(ClearHistoryButton, true);
        head.Children.Add(ClearHistoryButton);
        DockPanel.SetDock(head, Dock.Top);
        panel.Children.Add(head);
        _history = new StackPanel();
        _historyScroll = new ScrollViewer { Content = _history, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        panel.Children.Add(_historyScroll);
        return new Border { BorderBrush = _palette.Line, BorderThickness = new Thickness(1, 0, 0, 0), Child = panel };
    }

    private void FillHistory()
    {
        if (!Settings.History)
            return;
        if (_recalled is not null && !_pad.History.Any(s => ReferenceEquals(s, _recalled)))
            _recalled = null;
        int shown = _history.Children.Count;
        if (shown > _pad.History.Count)
        {
            _history.Children.Clear();
            shown = 0;
        }
        for (int i = shown; i < _pad.History.Count; i++)
            _history.Children.Add(HistoryRow(_pad.History[i]));
        foreach (var row in _history.Children.OfType<FlatButton>())
        {
            row.Rest = ReferenceEquals(row.Tag, _recalled) ? _palette.Selected : Brushes.Transparent;
            row.Lit = row.IsMouseOver;
        }
        if (_pad.History.Count > shown)
            _historyScroll.ScrollToEnd();
    }

    private FlatButton HistoryRow(CalcSum sum)
    {
        var text = new StackPanel { HorizontalAlignment = HorizontalAlignment.Right };
        text.Children.Add(new TextBlock { Text = sum.Line, FontFamily = CalcParts.Font, FontSize = 12, Foreground = _palette.Text2, TextAlignment = TextAlignment.Right, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(new TextBlock { Text = CalcDisplay.Format(sum.Answer, 16, _pad.Format), FontFamily = CalcParts.Font, FontSize = 14, Foreground = _palette.Text, TextAlignment = TextAlignment.Right });
        var row = new FlatButton(new Border { Child = text, BorderBrush = _palette.Line, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(14, 8, 14, 8) },
            sum.Line, double.NaN, double.NaN, 0, _palette.Hover, () =>
            {
                _recalled = sum;
                _pad.Recall(sum);
            })
        {
            Tag = sum,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        return row;
    }

    /// <summary>Puts the pad's state on screen: the answer (fitted), the line, the lit operator, AC/C, 2nd's labels, Convert, History.</summary>
    private void Show()
    {
        _line.Text = _pad.Line;
        double room = MainWidth - 36;
        if (_pad.IsError)
        {
            _answer.Text = CalcDisplay.Error;
            _answer.FontSize = 44;
        }
        else
        {
            var (text, size) = CalcDisplay.Fit(_pad.Display, _pad.Value, _pad.Digits, _pad.Format, room, MeasureText);
            _answer.Text = text;
            _answer.FontSize = size;
        }
        _angle.Visibility = Settings.View == CalcMode.Scientific && _pad.Angles == AngleUnit.Radians ? Visibility.Visible : Visibility.Collapsed;
        foreach (var (key, button) in _keys)
            button.Lit = key switch
            {
                CalcKey.Add => _pad.Lit == "+",
                CalcKey.Subtract => _pad.Lit == CalcDisplay.Minus,
                CalcKey.Multiply => _pad.Lit == "×",
                CalcKey.Divide => _pad.Lit == "÷",
                CalcKey.Power => _pad.Lit == "^",
                CalcKey.Root => _pad.Lit == "ʸ√",
                CalcKey.Second => _pad.Second,
                _ => false,
            };
        _keys[CalcKey.Clear].Label = _pad.ClearLabel;
        foreach (var (key, labels) in _labels)
            _keys[key].Label = key == CalcKey.Angle ? (_pad.Angles == AngleUnit.Degrees ? "Rad" : "Deg") : labels[_pad.Second ? 1 : 0];
        if (_keys.TryGetValue(CalcKey.MemoryRecall, out var recall))
            recall.Marked = _pad.Memory is not null;
        if (_converted is not null)
        {
            double? result = _pad.Value is { } value ? Chippi.Core.Calculation.Calculator.Convert(value, Settings.From, Settings.To) : null;
            _converted.Text = result is { } r ? ConvertedText(r) : "";
        }
        FillHistory();
        if (_pad.Angles != Settings.Angles)
        {
            Settings = Settings with { Angles = _pad.Angles };
            SettingsChanged?.Invoke(Settings);
        }
    }

    // The converted number, with as many digits as fit beside the pills (9 at most, 3 at least).
    private string ConvertedText(double value)
    {
        double pills = _measure is null ? 0 : new[] { _measure, _from, _to }.Sum(p => Natural(p!)) + Natural(_swap!) + 5 * 4;
        double room = MainWidth - 7 - 12 - 8 - pills;
        string text = CalcDisplay.Format(value, 3, _pad.Format);
        for (int digits = _pad.Digits; digits >= 3; digits--)
        {
            string candidate = CalcDisplay.Format(value, digits, _pad.Format);
            var formatted = new FormattedText(candidate, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
                new Typeface(CalcParts.Font, FontStyles.Normal, FontWeights.Light, FontStretches.Normal), 20, Brushes.Black, 1.0);
            if (formatted.WidthIncludingTrailingWhitespace <= room)
            {
                text = candidate;
                break;
            }
        }
        return text;
    }

    private static double Natural(FrameworkElement element)
    {
        element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return element.DesiredSize.Width;
    }

    private double MeasureText(string text, double size)
    {
        var formatted = new FormattedText(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
            new Typeface(CalcParts.Display, FontStyles.Normal, FontWeights.Light, FontStretches.Normal), size, Brushes.Black, 1.0);
        return formatted.WidthIncludingTrailingWhitespace;
    }

    /// <summary>Ends the keyboard's flash now (the shots, which don't wait for its timer).</summary>
    internal void EndFlash()
    {
        _flash.Stop();
        if (_flashed is { } key)
            key.Down = false;
        _flashed = null;
    }

    /// <summary>A key of the pad, by press or keyboard; the keyboard's flashes its key.</summary>
    public void Press(CalcKey key, bool flash = false)
    {
        if (flash && _keys.TryGetValue(key, out var button))
        {
            if (_flashed is { } old)
                old.Down = false;
            button.Down = true;
            _flashed = button;
            _flash.Stop();
            _flash.Start();
        }
        _recalled = null;
        _pad.Press(key);
    }

    /// <summary>The keyboard's keys that type nothing: Enter, Esc, Backspace, Delete and the Ctrl shortcuts. True when taken.</summary>
    public bool Key(Key key, ModifierKeys modifiers)
    {
        bool ctrl = modifiers == ModifierKeys.Control;
        switch (key)
        {
            case System.Windows.Input.Key.Enter when modifiers == ModifierKeys.None:
                Press(CalcKey.Equals, flash: true);
                return true;
            case System.Windows.Input.Key.Escape when modifiers == ModifierKeys.None:
                Press(CalcKey.AllClear);
                return true;
            case System.Windows.Input.Key.Back when modifiers == ModifierKeys.None:
                Press(CalcKey.Backspace);
                return true;
            case System.Windows.Input.Key.Delete when modifiers == ModifierKeys.None:
                Press(CalcKey.ClearEntry);
                return true;
            case System.Windows.Input.Key.C when ctrl:
                Copy?.Invoke();
                return true;
            case System.Windows.Input.Key.V when ctrl:
                Paste?.Invoke();
                return true;
            case System.Windows.Input.Key.D1 or System.Windows.Input.Key.NumPad1 when ctrl:
                Change(Settings with { View = CalcMode.Basic });
                return true;
            case System.Windows.Input.Key.D2 or System.Windows.Input.Key.NumPad2 when ctrl:
                Change(Settings with { View = CalcMode.Scientific });
                return true;
            case System.Windows.Input.Key.D3 or System.Windows.Input.Key.NumPad3 when ctrl:
                Change(Settings with { View = CalcMode.Convert });
                return true;
            case System.Windows.Input.Key.T when ctrl:
                Change(Settings with { History = !Settings.History });
                return true;
            default:
                return false;
        }
    }

    /// <summary>A typed character: digits, the point (Windows' or "."), + - * / x ^ % ( ) and =. True when taken.</summary>
    public bool Type(string text)
    {
        if (text.Length == 0)
            return false;
        if (text == _pad.Format.NumberDecimalSeparator)
        {
            Press(CalcKey.Point, flash: true);
            return true;
        }
        CalcKey? key = text[0] switch
        {
            >= '0' and <= '9' => CalcKey.D0 + (text[0] - '0'),
            '.' => CalcKey.Point,
            '+' => CalcKey.Add,
            '-' => CalcKey.Subtract,
            '*' or 'x' or 'X' => CalcKey.Multiply,
            '/' => CalcKey.Divide,
            '^' => CalcKey.Power,
            '%' => CalcKey.Percent,
            '(' => CalcKey.Open,
            ')' => CalcKey.Close,
            '=' => CalcKey.Equals,
            _ => null,
        };
        if (key is not { } k || text.Length != 1)
            return false;
        Press(k, flash: true);
        return true;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        var key = e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key;
        if (Key(key, Keyboard.Modifiers))
            e.Handled = true;
    }

    protected override void OnPreviewTextInput(TextCompositionEventArgs e)
    {
        base.OnPreviewTextInput(e);
        if (Keyboard.Modifiers is ModifierKeys.None or ModifierKeys.Shift && Type(e.Text))
            e.Handled = true;
    }
}
