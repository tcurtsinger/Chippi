// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Chippi.UI.Controls;
using Chippi.Core.Config;
using Chippi.UI.Pet;

namespace Chippi.App.Island;

/// <summary>A page the notch's rail offers: its tile key (null for Controls, the home), glyph and name.</summary>
internal sealed record NotchRailPage(string? Key, Geometry Glyph, string Name);

/// <summary>
/// The open notch's band and rail (Shared/island-notch-brief.md; Designs/macos-island/a-notch.html), drawn over the black
/// shape in DIPs from its top-left, 420 wide. The band: Chippi at 16, the page's name in 13 / 600, then Pin and ⋯. The
/// rail: a 30-wide button per installed page, then a divider and Settings; the lit one has a 12% white fill. Up and Down
/// move along it, Enter opens a page, and Tab goes into the page: only the lit item is in the tab order.
/// </summary>
internal sealed class NotchChrome : Canvas
{
    private static readonly Brush Ink = Frozen(Colors.White);
    private static readonly Brush Second = Frozen(Color.FromRgb(0xB4, 0xB4, 0xB4));
    private static readonly Brush Lit = Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
    private static readonly Brush Divider = Frozen(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
    private static readonly ControlTemplate ButtonTemplate = (ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ButtonBase">
          <Grid>
            <Border x:Name="Ring" Margin="-3" CornerRadius="11" BorderBrush="White" BorderThickness="2" Visibility="Collapsed" />
            <Border x:Name="Fill" CornerRadius="8" Background="{TemplateBinding Background}">
              <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center" />
            </Border>
          </Grid>
          <ControlTemplate.Triggers>
            <Trigger Property="IsKeyboardFocused" Value="True"><Setter TargetName="Ring" Property="Visibility" Value="Visible" /></Trigger>
            <Trigger Property="IsMouseOver" Value="True"><Setter TargetName="Fill" Property="Background" Value="#24FFFFFF" /></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """);

    private readonly ChippiPet _pet = new() { Size = 16, IsDecorative = true, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _title = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Foreground = Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly ToggleButton _pin;
    private readonly Button _more;
    private readonly StackPanel _rail = new() { Width = IslandGeometry.NotchRail };
    private readonly List<(NotchRailPage Page, Button Button)> _buttons = [];
    private readonly Button _settings;
    private string? _lit;

    /// <summary>A rail button was pressed or Entered: its page (null for Controls).</summary>
    public event Action<string?>? PageAsked;

    public event Action? SettingsAsked;

    /// <summary>⋯ was pressed: the island's menu.</summary>
    public event Action<FrameworkElement>? MoreAsked;

    public NotchChrome()
    {
        Width = IslandGeometry.NotchWidth;
        _pin = Styled(new ToggleButton { Width = 26, Height = 26, Content = Glyph(LucideIcons.Pin, 14), ToolTip = "Pin" });
        AutomationProperties.SetName(_pin, "Pin");
        _more = Styled(new Button { Width = 26, Height = 26, Content = Glyph(LucideIcons.Ellipsis, 14), ToolTip = "More" });
        AutomationProperties.SetName(_more, "More");
        _more.Click += (_, _) => MoreAsked?.Invoke(_more);
        _pin.Checked += (_, _) => _pin.Background = Lit;
        _pin.Unchecked += (_, _) => _pin.Background = Brushes.Transparent;

        var band = new DockPanel { Width = IslandGeometry.NotchWidth, Height = IslandGeometry.NotchBand, LastChildFill = true };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        right.Children.Add(_pin);
        right.Children.Add(_more);
        DockPanel.SetDock(right, Dock.Right);
        band.Children.Add(right);
        var left = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(_pet);
        _title.Margin = new Thickness(7, 0, 0, 0);
        left.Children.Add(_title);
        band.Children.Add(left);
        Children.Add(band);

        _settings = RailButton(LucideIcons.Settings, "Settings");
        _settings.Click += (_, _) => SettingsAsked?.Invoke();
        KeyboardNavigation.SetTabNavigation(_rail, KeyboardNavigationMode.Once);
        KeyboardNavigation.SetDirectionalNavigation(_rail, KeyboardNavigationMode.None);
        _rail.PreviewKeyDown += OnRailKey;
        SetLeft(_rail, IslandGeometry.NotchBody.Left);
        SetTop(_rail, IslandGeometry.NotchBand + IslandGeometry.NotchBody.Top);
        Children.Add(_rail);
    }

    /// <summary>Pin keeps the notch open when a press lands outside it.</summary>
    public bool Pinned => _pin.IsChecked == true;

    public PetColor PetColor { set => _pet.PetColor = value; }

    /// <summary>The rail's pages, top to bottom; Settings comes after a divider.</summary>
    public void SetPages(IReadOnlyList<NotchRailPage> pages)
    {
        if (pages.Select(p => p.Key).SequenceEqual(_buttons.Select(b => b.Page.Key)))
            return;
        _rail.Children.Clear();
        _buttons.Clear();
        foreach (var page in pages)
        {
            var button = RailButton(page.Glyph, page.Name);
            button.Click += (_, _) => PageAsked?.Invoke(page.Key);
            _buttons.Add((page, button));
            _rail.Children.Add(button);
        }
        _rail.Children.Add(new Border { Height = 1, Background = Divider, Margin = new Thickness(6, 3, 6, 3) });
        _rail.Children.Add(_settings);
        Light(_lit, _title.Text);
    }

    /// <summary>
    /// The page showing: its rail button is lit and is the rail's one tab stop, and the band names it (a page off the rail,
    /// opened from the bar, by <paramref name="name"/>).
    /// </summary>
    public void Light(string? key, string? name = null)
    {
        _lit = key;
        var lit = _buttons.FirstOrDefault(b => b.Page.Key == key);
        _title.Text = lit.Page?.Name ?? (string.IsNullOrEmpty(name) ? null : name) ?? key ?? "Controls";
        foreach (var (page, button) in _buttons)
        {
            bool on = page.Key == key;
            button.Background = on ? Lit : Brushes.Transparent;
            button.Foreground = on ? Ink : Second;
            button.IsTabStop = on;
        }
        _settings.IsTabStop = lit.Button is null;
    }

    /// <summary>
    /// How tall the rail is, in DIPs from its first button to Settings: the open notch is never shorter, so no button is cut
    /// off. Each button is 28 and 1 apart; the divider takes 7.
    /// </summary>
    public double RailHeight => (_buttons.Count + 1) * RailStep + DividerHeight;

    internal const double RailStep = 29, DividerHeight = 7;

    /// <summary>The rail's buttons by name, top to bottom, and the lit one, for the tests.</summary>
    internal IReadOnlyList<string> RailNames => [.. _buttons.Select(b => b.Page.Name), "Settings"];
    internal string Title => _title.Text;
    internal IReadOnlyList<Button> RailButtons => [.. _buttons.Select(b => b.Button), _settings];

    /// <summary>Puts the keyboard on the lit rail button.</summary>
    public void FocusRail() => (_buttons.FirstOrDefault(b => b.Page.Key == _lit).Button ?? _settings).Focus();

    // Up and Down move along the rail and wrap; Enter (the button's own) opens the page.
    private void OnRailKey(object sender, KeyEventArgs e)
    {
        if (e.Key is not (Key.Up or Key.Down))
            return;
        var all = RailButtons;
        int at = all.ToList().FindIndex(b => b.IsKeyboardFocused);
        if (at < 0)
            return;
        all[(at + (e.Key == Key.Down ? 1 : all.Count - 1)) % all.Count].Focus();
        e.Handled = true;
    }

    private static Button RailButton(Geometry glyph, string name)
    {
        var button = Styled(new Button { Width = IslandGeometry.NotchRail, Height = 28, Margin = new Thickness(0, 0, 0, 1), Content = Glyph(glyph, 15), ToolTip = name, Foreground = Second });
        AutomationProperties.SetName(button, name);
        return button;
    }

    private static T Styled<T>(T button) where T : ButtonBase
    {
        button.Template = ButtonTemplate;
        button.Background = Brushes.Transparent;
        button.Foreground = Second;
        button.FocusVisualStyle = null;
        button.Cursor = Cursors.Arrow;
        return button;
    }

    private static LucideIcon Glyph(Geometry data, double size)
    {
        var icon = new LucideIcon { Data = data, Size = size };
        icon.SetBinding(LucideIcon.BrushProperty, new System.Windows.Data.Binding(nameof(Control.Foreground))
        {
            RelativeSource = new System.Windows.Data.RelativeSource(System.Windows.Data.RelativeSourceMode.FindAncestor, typeof(ButtonBase), 1),
        });
        return icon;
    }

    private static Brush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
