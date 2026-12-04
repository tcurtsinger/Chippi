// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.ForceQuit;

/// <summary>
/// Force Quit's panel (Shared/mission-control-brief.md, the mock's Force Quit states): the title, the apps in a list with each app's icon, name,
/// "Not responding" in red when it has stopped, and the UAC shield in its own narrow column for an app running as admin; then the shortcut (or the
/// last failure) and Force quit. The question covers the panel: "Force quit Teams?" with Cancel and Force quit. Always dark, over Windows' acrylic.
/// Built without a window, so the tests and the shots lay it out offscreen.
/// </summary>
internal sealed class ForceQuitView : UserControl
{
    public const double PanelWidth = 440, ListHeight = 300, RowHeight = 30, Corner = 14;

    private static readonly Brush Ink = Frozen(Colors.White), Dim = Frozen(Color.FromArgb(0x8C, 0xFF, 0xFF, 0xFF)),
        Red = Frozen(Color.FromRgb(0xFF, 0x6B, 0x6B)), DarkRed = Frozen(Color.FromRgb(0x7A, 0x0D, 0x0D)), Go = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C)),
        Plain = Frozen(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)), Well = Frozen(Color.FromArgb(0x40, 0x00, 0x00, 0x00)),
        WellEdge = Frozen(Color.FromArgb(0x14, 0xFF, 0xFF, 0xFF)), Edge = Frozen(Color.FromArgb(0x24, 0xFF, 0xFF, 0xFF)),
        Shade = Frozen(Color.FromArgb(0xB3, 0x14, 0x14, 0x18)), Card = Frozen(Color.FromArgb(0xFA, 0x2C, 0x2C, 0x34)),
        OnAccent = Frozen(Color.FromRgb(0x14, 0x14, 0x1A));

    /// <summary>The selected row: Chippi's accent, as Mission Control's ring.</summary>
    private static readonly Brush Accent = Freeze(new LinearGradientBrush(Color.FromRgb(0xB7, 0x8F, 0xFF), Color.FromRgb(0x82, 0xAE, 0xFF), new Point(0, 0), new Point(1, 1)));

    private readonly ForceQuitModel _model;
    private readonly Func<string, int, Task<ImageSource?>> _icon;
    private readonly Border _panel = new() { Width = PanelWidth, CornerRadius = new CornerRadius(Corner), BorderThickness = new Thickness(1), Padding = new Thickness(16, 14, 16, 16) };
    private readonly StackPanel _rows = new();
    private readonly ScrollViewer _scroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Focusable = false };
    private readonly TextBlock _foot = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _none = new() { Text = "No apps", FontSize = 13, Foreground = Dim, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
    private readonly Button _go;
    private readonly Border _ask = new() { CornerRadius = new CornerRadius(Corner), Visibility = Visibility.Collapsed };
    private readonly TextBlock _question = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 14) };
    private readonly Button _cancel, _confirm;
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private string _shortcut = "";

    /// <summary>The Enter that opened the question is still down: its repeats never reach the question's buttons.</summary>
    private bool _enterHeld;

    public ForceQuitView(ForceQuitModel model, Func<string, int, Task<ImageSource?>> icon, bool blurred)
    {
        _model = model;
        _icon = icon;
        Focusable = true;
        FocusManager.SetIsFocusScope(this, true);
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        AutomationProperties.SetName(this, "Force Quit");
        _panel.BorderBrush = Edge;
        _go = Pill("Force quit", Go, () => _model.Ask());
        _cancel = Pill("Cancel", Plain, () => { _model.Cancel(); Focus(); });
        _confirm = Pill("Force quit", Go, () => _ = _model.ConfirmAsync());

        var list = new Grid();
        _scroll.Content = _rows;
        list.Children.Add(_scroll);
        list.Children.Add(_none);
        var well = new Border { Height = ListHeight, Background = Well, BorderBrush = WellEdge, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4), Child = list };
        AutomationProperties.SetName(well, "Apps");

        var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
        DockPanel.SetDock(_go, System.Windows.Controls.Dock.Right);
        foot.Children.Add(_go);
        foot.Children.Add(_foot);

        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Force Quit", FontSize = 14, FontWeight = FontWeights.SemiBold, Foreground = Ink, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 12) });
        body.Children.Add(well);
        body.Children.Add(foot);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        _cancel.Margin = new Thickness(0, 0, 8, 0);
        buttons.Children.Add(_cancel);
        buttons.Children.Add(_confirm);
        var card = new StackPanel();
        card.Children.Add(_question);
        card.Children.Add(buttons);
        _ask.Background = Shade;
        _ask.Child = new Border { Width = 300, Padding = new Thickness(18), CornerRadius = new CornerRadius(12), Background = Card, BorderBrush = Edge, BorderThickness = new Thickness(1),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = card };

        var layers = new Grid();
        layers.Children.Add(body);
        // The question covers the panel to its edges, padding included.
        _ask.Margin = new Thickness(-16, -14, -16, -16);
        layers.Children.Add(_ask);
        _panel.Child = layers;
        Content = _panel;
        SetBlurred(blurred);
        _model.Changed += Render;
        PreviewKeyDown += OnKey;
        PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Enter)
                _enterHeld = false;
        };
        Render();
    }

    /// <summary>Esc with no question showing: the window closes.</summary>
    public event Action? Dismissed;

    /// <summary>Over Windows' acrylic, a light tint; without it (transparency effects off) a dense one.</summary>
    public void SetBlurred(bool blurred) => _panel.Background = new SolidColorBrush(blurred ? Color.FromArgb(0xB8, 0x24, 0x24, 0x2A) : Color.FromArgb(0xF5, 0x24, 0x24, 0x2A));

    /// <summary>The shortcut the footer shows ("Ctrl+Alt+Esc"), or nothing.</summary>
    public void SetShortcut(string? keys)
    {
        _shortcut = keys ?? "";
        Render();
    }

    /// <summary>The rows' words as drawn (tests): name, then status, then "admin" for a shield.</summary>
    internal IReadOnlyList<string> RowTexts => [.. _rows.Children.OfType<Border>().Select(r => (string)r.Tag)];

    internal string Footer => _foot.Text;

    internal string? Question => _ask.Visibility == Visibility.Visible ? _question.Text : null;

    internal bool CanForceQuit => _go.IsEnabled;

    /// <summary>The question's buttons (tests): Cancel holds the keyboard when it opens.</summary>
    internal System.Windows.Controls.Button CancelButton => _cancel;

    internal System.Windows.Controls.Button ConfirmButton => _confirm;

    private void Render()
    {
        RenderRows();
        _none.Visibility = _model.Apps.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _foot.Text = _model.Status ?? _shortcut;
        _foot.Foreground = _model.Status is null ? Dim : Red;
        _go.IsEnabled = _model.Current is not null && !_model.Busy && _model.Asking is null;
        _go.Opacity = _go.IsEnabled ? 1 : 0.4;
        bool asking = _model.Asking is not null;
        _ask.Visibility = asking ? Visibility.Visible : Visibility.Collapsed;
        if (asking)
        {
            _question.Text = $"Force quit {_model.Asking!.Name}?";
            _confirm.IsEnabled = _cancel.IsEnabled = !_model.Busy;
            _confirm.Opacity = _cancel.Opacity = _model.Busy ? 0.5 : 1;
            // Cancel holds the keyboard, so a stray Enter or Space never ends an app.
            if (!_model.Busy)
                Dispatcher.BeginInvoke(() =>
                {
                    FocusManager.SetFocusedElement(this, _cancel);
                    _cancel.Focus();
                });
        }
    }

    private void RenderRows()
    {
        _rows.Children.Clear();
        for (int i = 0; i < _model.Apps.Count; i++)
            _rows.Children.Add(Row(_model.Apps[i], i, i == _model.Selected));
        if (_model.Selected >= 0 && _model.Selected < _rows.Children.Count && _rows.Children[_model.Selected] is FrameworkElement on)
            on.BringIntoView();
    }

    private Border Row(QuitApp app, int index, bool selected)
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(26) });
        var picture = new Image { Width = 18, Height = 18, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left };
        RenderOptions.SetBitmapScalingMode(picture, BitmapScalingMode.HighQuality);
        Fill(picture, app.Path);
        grid.Children.Add(picture);
        var name = new TextBlock { Text = app.Name, FontSize = 13, Foreground = selected ? OnAccent : Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        Grid.SetColumn(name, 1);
        grid.Children.Add(name);
        if (app.NotResponding)
        {
            var status = new TextBlock { Text = "Not responding", FontSize = 12, FontWeight = FontWeights.SemiBold, Foreground = selected ? DarkRed : Red, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
            Grid.SetColumn(status, 2);
            grid.Children.Add(status);
        }
        if (app.Admin)
        {
            var shield = new UacShield(14) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 2, 0) };
            AutomationProperties.SetName(shield, "Admin");
            Grid.SetColumn(shield, 3);
            grid.Children.Add(shield);
        }
        var row = new Border
        {
            Height = RowHeight, CornerRadius = new CornerRadius(6), Padding = new Thickness(8, 0, 8, 0), Child = grid,
            Background = selected ? Accent : Brushes.Transparent,
            Tag = string.Join(" · ", new[] { app.Name, app.NotResponding ? "Not responding" : null, app.Admin ? "admin" : null }.Where(s => s is not null)),
        };
        AutomationProperties.SetName(row, app.Name);
        row.MouseLeftButtonDown += (_, e) =>
        {
            _model.Select(index);
            if (e.ClickCount == 2)
                _model.Ask();
            e.Handled = true;
        };
        return row;
    }

    private void Fill(Image picture, string path)
    {
        if (path.Length == 0)
            return;
        if (_icons.TryGetValue(path, out var known))
        {
            picture.Source = known;
            return;
        }
        _ = Load(picture, path);
    }

    private async Task Load(Image picture, string path)
    {
        try
        {
            var source = await _icon(path, 36);
            _icons[path] = source;
            picture.Source = source;
        }
        catch (Exception ex) when (ex is not OutOfMemoryException)
        {
            _icons[path] = null;
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        // A held Enter opens the question once; its repeats (and any press until it comes up) never press a button there.
        if (e.Key == Key.Enter && (e.IsRepeat || _enterHeld) && _model.Asking is not null)
        {
            e.Handled = true;
            return;
        }
        switch (e.Key)
        {
            case Key.Escape when _model.Asking is not null:
                _model.Cancel();
                Focus();
                break;
            case Key.Escape:
                Dismissed?.Invoke();
                break;
            case Key.Up when _model.Asking is null:
                _model.Move(-1);
                break;
            case Key.Down when _model.Asking is null:
                _model.Move(1);
                break;
            case Key.Home when _model.Asking is null:
                _model.Select(0);
                break;
            case Key.End when _model.Asking is null:
                _model.Select(_model.Apps.Count - 1);
                break;
            case Key.Enter when _model.Asking is null:
                _model.Ask();
                _enterHeld = _model.Asking is not null;
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private static Button Pill(string text, Brush fill, Action press)
    {
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.BackgroundProperty, fill);
        face.SetValue(Border.CornerRadiusProperty, new CornerRadius(7));
        face.SetValue(Border.PaddingProperty, new Thickness(16, 5, 16, 6));
        var words = new FrameworkElementFactory(typeof(ContentPresenter));
        words.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        face.AppendChild(words);
        var button = new Button
        {
            Content = new TextBlock { Text = text, FontSize = 13, Foreground = Ink },
            Template = new ControlTemplate(typeof(Button)) { VisualTree = face }, Cursor = Cursors.Hand,
        };
        AutomationProperties.SetName(button, text);
        button.Click += (_, _) => press();
        return button;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
