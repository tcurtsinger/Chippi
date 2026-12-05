// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.Features.Clock.Engine;

namespace Chippi.Features.Clock.Views;

/// <summary>
/// The notch while something rings (the mock's "Ringing" and "Timer done"): the time and label, with Snooze (an alarm that allows it) and
/// Stop. It never takes the keyboard: Esc stops it only once Tab or a press has put focus on its buttons.
/// </summary>
internal sealed class RingingView : Border
{
    private readonly TextBlock _time, _label;
    private readonly FlatButton _snooze, _stop;
    private Ringing? _ring;

    public RingingView(Action<Ringing> snooze, Action<Ringing> stop)
    {
        Background = Brushes.Black;
        Padding = new Thickness(20, 14, 20, 18);
        _time = ClockParts.Text("", 22, Brushes.White, FontWeights.Light);
        _label = ClockParts.Text("", 12, ClockPalette.Solid(0x9D, 0x9D, 0xA6));
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        text.Children.Add(_time);
        text.Children.Add(_label);
        _snooze = Button("Snooze", ClockPalette.Solid(255, 255, 255, 0.14), Brushes.White, () => { if (_ring is { } r) snooze(r); });
        _stop = Button("Stop", ClockPalette.Orange, Brushes.Black, () => { if (_ring is { } r) stop(r); });
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        buttons.Children.Add(_snooze);
        buttons.Children.Add(_stop);
        var grid = new Grid();
        grid.Children.Add(text);
        grid.Children.Add(buttons);
        Child = grid;
    }

    internal FlatButton SnoozeButton => _snooze;

    internal FlatButton StopButton => _stop;

    internal string TimeText => _time.Text;

    internal string LabelText => _label.Text;

    public void Show(Ringing ring)
    {
        _ring = ring;
        _time.Text = ring.IsAlarm ? ring.Time : "00:00";
        _label.Text = ring.Label;
        _snooze.Visibility = ring.CanSnooze ? Visibility.Visible : Visibility.Collapsed;
    }

    private static FlatButton Button(string text, Brush back, Brush ink, Action click)
    {
        var button = new FlatButton(ClockParts.Text(text, 13, ink), text, double.NaN, 32, 16, back, click)
        {
            Rest = back, Padding = new Thickness(14, 0, 14, 0), Margin = new Thickness(8, 0, 0, 0), Focusable = true, IsTabStop = true,
        };
        button.Lit = false;
        return button;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (e.Key == Key.Escape && IsKeyboardFocusWithin)
        {
            _stop.Press();
            e.Handled = true;
        }
    }
}
