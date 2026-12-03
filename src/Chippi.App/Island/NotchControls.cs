// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Markup;
using System.Windows.Media;
using Chippi.App.Island.Media;
using Chippi.Core.Config;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.UI.Controls;

namespace Chippi.App.Island;

/// <summary>
/// A switch on the Controls home: its tile key, name, glyph, whether it's on, and what a press does. An
/// <paramref name="Alert"/> switch (Microphone muted) draws a Critical disc; otherwise the accent marks what's on, and a
/// <paramref name="Neutral"/> switch (Microphone live) stays plain while on.
/// </summary>
internal sealed record NotchSwitch(string Key, string Name, Geometry Glyph, bool On, Func<Task> Toggle, bool Alert = false, bool Neutral = false);

/// <summary>
/// Controls, the open notch's home (Designs/macos-island/a-notch.html), 366 wide: what's playing, then Sound and Display
/// side by side, then Keep awake and Microphone. A row whose feature isn't installed doesn't show; a lone slider or switch
/// takes the row. Its height is its content's: the notch hugs it. A refresh updates what shows in place, so a drag or the
/// keyboard's focus on it carries on.
/// </summary>
internal sealed class NotchControls : UserControl
{
    private const double Gap = 6;

    /// <summary>The bar's Critical, behind the muted microphone.</summary>
    private static readonly Brush Critical = Frozen(Color.FromRgb(0xC4, 0x2B, 0x1C));

    // Control Center's level: an 18-tall pill, white filled to the value, no thumb. A Slider still, so the keyboard and
    // UI Automation's value work.
    private static readonly ControlTemplate PillTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
          <Grid Height="18" VerticalAlignment="Center">
            <Border x:Name="Ring" Margin="-3" CornerRadius="12" BorderBrush="White" BorderThickness="2" Visibility="Collapsed" />
            <Border CornerRadius="9" Background="#1FFFFFFF" />
            <Track x:Name="PART_Track">
              <Track.DecreaseRepeatButton>
                <RepeatButton Command="Slider.DecreaseLarge" Focusable="False" IsTabStop="False">
                  <RepeatButton.Template>
                    <ControlTemplate TargetType="RepeatButton"><Border CornerRadius="9" Background="White" /></ControlTemplate>
                  </RepeatButton.Template>
                </RepeatButton>
              </Track.DecreaseRepeatButton>
              <Track.IncreaseRepeatButton>
                <RepeatButton Command="Slider.IncreaseLarge" Focusable="False" IsTabStop="False">
                  <RepeatButton.Template>
                    <ControlTemplate TargetType="RepeatButton"><Border Background="Transparent" /></ControlTemplate>
                  </RepeatButton.Template>
                </RepeatButton>
              </Track.IncreaseRepeatButton>
              <Track.Thumb>
                <Thumb Width="0" Focusable="False">
                  <Thumb.Template><ControlTemplate TargetType="Thumb"><Border /></ControlTemplate></Thumb.Template>
                </Thumb>
              </Track.Thumb>
            </Track>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Ring" Property="Visibility" Value="Visible" /></Trigger>
            <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.4" /></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    private readonly NotchNowPlaying? _media;
    private readonly Grid _levels = new(), _switches = new();
    private readonly Level _sound, _display;
    private readonly Dictionary<string, Switch> _shownSwitches = [];
    private bool _reading;

    public NotchControls(IMediaSessions? media)
    {
        var stack = new StackPanel();
        if (media is not null)
        {
            _media = new NotchNowPlaying(media, NotchNowPlaying.Kind.Row) { Margin = new Thickness(0, 0, 0, Gap) };
            stack.Children.Add(_media);
        }
        _sound = new Level(LucideIcons.Volume, "Sound");
        _display = new Level(LucideIcons.Sun, "Display");
        foreach (var level in new[] { _sound, _display })
        {
            var each = level;
            each.Slider.ValueChanged += (_, e) => Moved(each, e.NewValue);
            // A press sets the level where it lands and a drag carries it on: one gesture, one Begin and End. The Slider's
            // own move-to-point is off: its class handler would take the press first and end the gesture at once.
            each.Slider.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (!each.Slider.IsEnabled || !Pointer.Capture(each.Slider))
                    return;
                each.Slider.Focus();
                StartDrag(each);
                each.Slider.Value = ValueAt(each.Slider, Pointer.X(e, each.Slider));
                e.Handled = true;
            };
            each.Slider.PreviewMouseMove += (_, e) =>
            {
                if (each.Dragging && Pointer.Captured(each.Slider))
                    each.Slider.Value = ValueAt(each.Slider, Pointer.X(e, each.Slider));
            };
            each.Slider.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (Pointer.Captured(each.Slider))
                {
                    Pointer.Release(each.Slider); // LostMouseCapture ends the gesture
                    e.Handled = true;
                }
            };
            each.Slider.LostMouseCapture += (_, _) => EndDrag(each);
        }
        _levels.Margin = new Thickness(0, 0, 0, Gap);
        stack.Children.Add(_levels);
        stack.Children.Add(_switches);
        Content = stack;
    }

    internal void SetPetColor(PetColor color) => _media?.SetPetColor(color);

    /// <summary>The system volume and the displays' brightness, read now; null for a feature that isn't installed.</summary>
    public void SetLevels(IslandTileVolume? sound, IslandTileVolume? display)
    {
        _sound.Source = sound;
        _display.Source = display;
        var shown = new List<FrameworkElement>();
        foreach (var level in new[] { _sound, _display })
            if (level.Source is not null)
            {
                Read(level);
                shown.Add(level.Card);
            }
        if (!SameAs(_levels, shown))
            Lay(_levels, shown);
    }

    /// <summary>Keep awake and Microphone, as they are now; empty when neither is installed.</summary>
    public void SetSwitches(IReadOnlyList<NotchSwitch> switches)
    {
        foreach (var item in switches)
        {
            if (!_shownSwitches.TryGetValue(item.Key, out var shown))
                _shownSwitches[item.Key] = shown = new Switch(item.Name);
            shown.Show(item);
        }
        foreach (string gone in _shownSwitches.Keys.Except(switches.Select(s => s.Key)).ToList())
            _shownSwitches.Remove(gone);
        var buttons = switches.Select(s => (FrameworkElement)_shownSwitches[s.Key].Button).ToList();
        if (!SameAs(_switches, buttons))
            Lay(_switches, buttons);
    }

    /// <summary>The rows showing, for the tests: Media, Sound, Display and the switches' names.</summary>
    internal IReadOnlyList<string> Showing =>
    [
        .. _media is null ? [] : new[] { _media.ShowsNothing ? "Nothing playing" : "Media" },
        .. _levels.Children.OfType<Border>().Select(b => AutomationProperties.GetName(b)),
        .. _switches.Children.OfType<Button>().Select(b => AutomationProperties.GetName(b)),
    ];

    private void Read(Level level)
    {
        if (level.Dragging)
            return; // the hand moving it wins over a reading
        double? now = null;
        try { now = level.Source!.Level(); }
        catch (Exception ex) { Log.Warn("Island: reading a level failed", ex); }
        _reading = true;
        level.Slider.IsEnabled = now is not null;
        level.Slider.Value = Math.Round((now ?? 0) * 100);
        level.Percent.Text = now is null ? "–" : $"{level.Slider.Value:0}%";
        _reading = false;
    }

    private void Moved(Level level, double value)
    {
        level.Percent.Text = $"{value:0}%";
        if (_reading || level.Source is not { } source)
            return;
        try
        {
            if (level.Dragging)
                source.Set(value / 100);
            else
            {
                // A key's step is a gesture of its own.
                source.Begin?.Invoke();
                try { source.Set(value / 100); }
                finally { source.End?.Invoke(); }
            }
        }
        catch (Exception ex) { Log.Warn("Island: setting a level failed", ex); }
    }

    /// <summary>A drag on a level begins: readings wait, and the feature takes its baseline.</summary>
    internal static void StartDrag(Level level)
    {
        if (level.Dragging)
            return;
        level.Dragging = true;
        try { level.Source?.Begin?.Invoke(); }
        catch (Exception ex) { Log.Warn("Island: starting a level's drag failed", ex); }
    }

    /// <summary>The drag ends.</summary>
    internal static void EndDrag(Level level)
    {
        if (!level.Dragging)
            return;
        level.Dragging = false;
        try { level.Source?.End?.Invoke(); }
        catch (Exception ex) { Log.Warn("Island: ending a level's drag failed", ex); }
    }

    /// <summary>The mouse, as a level's drag uses it. Tests stand in for it: a slider that isn't on a screen can't capture.</summary>
    internal static class Pointer
    {
        public static Func<Slider, bool> Capture = slider => slider.CaptureMouse();
        public static Func<Slider, bool> Captured = slider => slider.IsMouseCaptured;
        public static Action<Slider> Release = slider => slider.ReleaseMouseCapture();
        public static Func<System.Windows.Input.MouseEventArgs, Slider, double> X = (e, slider) => e.GetPosition(slider).X;
    }

    private static double ValueAt(Slider slider, double x) =>
        Math.Round(Math.Clamp(slider.ActualWidth > 0 ? x / slider.ActualWidth : 0, 0, 1) * 100);

    /// <summary>Sound's and Display's levels, for the tests.</summary>
    internal Level SoundLevel => _sound;

    internal Level DisplayLevel => _display;

    internal sealed class Level
    {
        public readonly Border Card;
        public readonly Slider Slider;
        public readonly TextBlock Percent = new() { FontSize = 12, Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        public IslandTileVolume? Source;
        public bool Dragging;

        public Level(Geometry glyph, string name)
        {
            var icon = new LucideIcon { Data = glyph, Size = 14, VerticalAlignment = VerticalAlignment.Center };
            icon.SetResourceReference(LucideIcon.BrushProperty, "IslandTextSecondaryBrush");
            Slider = new Slider
            {
                Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, IsMoveToPointEnabled = false,
                Template = PillTemplate, FocusVisualStyle = null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            };
            AutomationProperties.SetName(Slider, name);
            System.Windows.Documents.Typography.SetNumeralAlignment(Percent, FontNumeralAlignment.Tabular);
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(icon, Dock.Left);
            DockPanel.SetDock(Percent, Dock.Right);
            row.Children.Add(icon);
            row.Children.Add(Percent);
            row.Children.Add(Slider);
            Card = NotchNowPlaying.Card(row);
            AutomationProperties.SetName(Card, name);
        }

        public double Value => Slider.Value;
    }

    private sealed class Switch
    {
        public readonly Button Button;
        private readonly Border _disc = new() { Width = 24, Height = 24, CornerRadius = new CornerRadius(12) };
        private readonly LucideIcon _glyph = new() { Size = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _label = new() { FontSize = 12, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        private NotchSwitch? _item;

        public Switch(string name)
        {
            _disc.Child = _glyph;
            Button = new Button
            {
                Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { _disc, _label } },
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(8, 6, 8, 6),
            };
            Button.SetResourceReference(StyleProperty, "IslandCardButtonStyle");
            Button.Click += async (_, _) =>
            {
                if (_item is not { } item)
                    return;
                try { await item.Toggle(); }
                catch (Exception ex) { Log.Warn($"Island: {item.Name} failed", ex); }
            };
        }

        /// <summary>Shows <paramref name="item"/> on the same button, so its focus and press carry on.</summary>
        public void Show(NotchSwitch item)
        {
            _item = item;
            _label.Text = item.Name;
            Button.ToolTip = item.Name;
            _glyph.Data = item.Glyph;
            AutomationProperties.SetName(Button, item.Name);
            AutomationProperties.SetItemStatus(Button, item.On ? "On" : "Off");
            if (item.Alert)
            {
                _disc.Background = Critical;
                _glyph.Brush = Brushes.White;
            }
            else if (item.On && !item.Neutral)
            {
                _disc.SetResourceReference(Border.BackgroundProperty, "IslandAccentFillBrush");
                _glyph.SetResourceReference(LucideIcon.BrushProperty, "IslandOnAccentBrush");
            }
            else
            {
                _disc.SetResourceReference(Border.BackgroundProperty, "IslandButtonBrush");
                _glyph.SetResourceReference(LucideIcon.BrushProperty, "IslandTextBrush");
            }
        }

        /// <summary>The disc's fill, for the tests.</summary>
        internal Brush? Disc => _disc.Background;
    }

    /// <summary>The switches' discs by name, for the tests.</summary>
    internal Brush? DiscOf(string name) => _shownSwitches.Values.FirstOrDefault(s => AutomationProperties.GetName(s.Button) == name)?.Disc;

    private static bool SameAs(Grid grid, IReadOnlyList<FrameworkElement> items) =>
        grid.Children.Count == items.Count && items.Select((item, i) => ReferenceEquals(grid.Children[i], item)).All(same => same);

    // Two side by side with a 6 gap; one alone takes the row.
    private static void Lay(Grid grid, IReadOnlyList<FrameworkElement> items)
    {
        grid.Children.Clear();
        grid.ColumnDefinitions.Clear();
        grid.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < items.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            items[i].Margin = new Thickness(i == 0 ? 0 : Gap / 2, 0, i == items.Count - 1 ? 0 : Gap / 2, 0);
            Grid.SetColumn(items[i], i);
            grid.Children.Add(items[i]);
        }
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
