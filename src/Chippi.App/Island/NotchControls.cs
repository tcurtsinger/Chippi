// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Chippi.App.Island.Media;
using Chippi.Core.Config;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.UI.Controls;

namespace Chippi.App.Island;

/// <summary>A switch on the Controls home: its tile key, name, glyph, whether it's on, and what a press does.</summary>
internal sealed record NotchSwitch(string Key, string Name, Geometry Glyph, bool On, Func<Task> Toggle);

/// <summary>
/// Controls, the open notch's home (Designs/macos-island/a-notch.html), 366 wide: what's playing, then Sound and Display
/// side by side, then Keep awake and Microphone. A row whose feature isn't installed doesn't show; a lone slider or switch
/// takes the row. Its height is its content's: the notch hugs it.
/// </summary>
internal sealed class NotchControls : UserControl
{
    private const double Gap = 6;

    private readonly NotchNowPlaying? _media;
    private readonly Grid _levels = Two(), _switches = Two();
    private readonly (Border Card, Slider Slider, TextBlock Percent) _sound, _display;
    private IslandTileVolume? _soundSource, _displaySource;
    private bool _reading;

    public NotchControls(IMediaSessions? media)
    {
        var stack = new StackPanel();
        if (media is not null)
        {
            _media = new NotchNowPlaying(media, NotchNowPlaying.Kind.Row) { Margin = new Thickness(0, 0, 0, Gap) };
            stack.Children.Add(_media);
        }
        _sound = Level(LucideIcons.Volume, "Sound");
        _display = Level(LucideIcons.Sun, "Display");
        _sound.Slider.ValueChanged += (_, e) => Moved(_soundSource, _sound, e.NewValue);
        _display.Slider.ValueChanged += (_, e) => Moved(_displaySource, _display, e.NewValue);
        _levels.Margin = new Thickness(0, 0, 0, Gap);
        stack.Children.Add(_levels);
        stack.Children.Add(_switches);
        Content = stack;
    }

    internal void SetPetColor(PetColor color) => _media?.SetPetColor(color);

    /// <summary>The system volume and the displays' brightness, read now; null for a feature that isn't installed.</summary>
    public void SetLevels(IslandTileVolume? sound, IslandTileVolume? display)
    {
        (_soundSource, _displaySource) = (sound, display);
        _levels.Children.Clear();
        _levels.ColumnDefinitions.Clear();
        var shown = new List<Border>();
        if (Show(sound, _sound))
            shown.Add(_sound.Card);
        if (Show(display, _display))
            shown.Add(_display.Card);
        Lay(_levels, shown);
    }

    /// <summary>Keep awake and Microphone, as they are now; empty when neither is installed.</summary>
    public void SetSwitches(IReadOnlyList<NotchSwitch> switches)
    {
        _switches.Children.Clear();
        _switches.ColumnDefinitions.Clear();
        Lay(_switches, [.. switches.Select(Switch)]);
    }

    /// <summary>The rows showing, for the tests: Media, Sound, Display and the switches' names.</summary>
    internal IReadOnlyList<string> Showing =>
    [
        .. _media is null ? [] : new[] { _media.ShowsNothing ? "Nothing playing" : "Media" },
        .. _levels.Children.OfType<Border>().Select(b => AutomationProperties.GetName(b)),
        .. _switches.Children.OfType<Button>().Select(b => AutomationProperties.GetName(b)),
    ];

    private bool Show(IslandTileVolume? source, (Border Card, Slider Slider, TextBlock Percent) level)
    {
        if (source is null)
            return false;
        double? now = null;
        try { now = source.Level(); }
        catch (Exception ex) { Log.Warn("Island: reading a level failed", ex); }
        _reading = true;
        level.Slider.IsEnabled = now is not null;
        level.Slider.Value = Math.Round((now ?? 0) * 100);
        level.Percent.Text = now is null ? "–" : $"{level.Slider.Value:0}%";
        _reading = false;
        return true;
    }

    private void Moved(IslandTileVolume? source, (Border Card, Slider Slider, TextBlock Percent) level, double value)
    {
        level.Percent.Text = $"{value:0}%";
        if (_reading || source is null)
            return;
        try { source.Set(value / 100); }
        catch (Exception ex) { Log.Warn("Island: setting a level failed", ex); }
    }

    private static (Border, Slider, TextBlock) Level(Geometry glyph, string name)
    {
        var icon = new LucideIcon { Data = glyph, Size = 14, VerticalAlignment = VerticalAlignment.Center };
        icon.SetResourceReference(LucideIcon.BrushProperty, "IslandTextSecondaryBrush");
        var slider = new Slider { Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, IsMoveToPointEnabled = true, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        slider.SetResourceReference(StyleProperty, "IslandSliderStyle");
        AutomationProperties.SetName(slider, name);
        var percent = new TextBlock { FontSize = 12, Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        System.Windows.Documents.Typography.SetNumeralAlignment(percent, FontNumeralAlignment.Tabular);
        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(icon, Dock.Left);
        DockPanel.SetDock(percent, Dock.Right);
        row.Children.Add(icon);
        row.Children.Add(percent);
        row.Children.Add(slider);
        var card = NotchNowPlaying.Card(row);
        AutomationProperties.SetName(card, name);
        return (card, slider, percent);
    }

    private static Button Switch(NotchSwitch item)
    {
        var disc = new Border { Width = 24, Height = 24, CornerRadius = new CornerRadius(12) };
        var glyph = new LucideIcon { Data = item.Glyph, Size = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        disc.SetResourceReference(Border.BackgroundProperty, item.On ? "IslandAccentFillBrush" : "IslandButtonBrush");
        glyph.SetResourceReference(LucideIcon.BrushProperty, item.On ? "IslandOnAccentBrush" : "IslandTextBrush");
        disc.Child = glyph;
        var label = new TextBlock { Text = item.Name, FontSize = 12, Margin = new Thickness(7, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var button = new Button
        {
            Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { disc, label } },
            HorizontalContentAlignment = HorizontalAlignment.Left,
            Padding = new Thickness(8, 6, 8, 6),
            ToolTip = item.Name,
        };
        button.SetResourceReference(StyleProperty, "IslandCardButtonStyle");
        AutomationProperties.SetName(button, item.Name);
        AutomationProperties.SetItemStatus(button, item.On ? "On" : "Off");
        button.Click += async (_, _) =>
        {
            try { await item.Toggle(); }
            catch (Exception ex) { Log.Warn($"Island: {item.Name} failed", ex); }
        };
        return button;
    }

    private static Grid Two() => new();

    // Two side by side with a 6 gap; one alone takes the row.
    private static void Lay(Grid grid, IReadOnlyList<FrameworkElement> items)
    {
        grid.Visibility = items.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        for (int i = 0; i < items.Count; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition());
            items[i].Margin = new Thickness(i == 0 ? 0 : Gap / 2, 0, i == items.Count - 1 ? 0 : Gap / 2, 0);
            Grid.SetColumn(items[i], i);
            grid.Children.Add(items[i]);
        }
    }
}
