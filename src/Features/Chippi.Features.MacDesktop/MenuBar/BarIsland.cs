// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Shapes;
using Chippi.Core.Config;
using Chippi.UI.Controls;
using Chippi.UI.Pet;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.MenuBar;

/// <summary>What leads the island's line: nothing, a glyph in the bar's ink, a song's cover, a recording's red dot, or a glyph on the amber disc of something waiting on the user.</summary>
public enum IslandLead { None, Glyph, Cover, Recording, Attention }

/// <summary>What ends it: nothing, the equalizer of a song playing, or the mark of one paused.</summary>
public enum IslandTail { None, Equalizer, Paused }

/// <summary>What rides beside it: a state the bar has no icon for.</summary>
public enum IslandBadge { MicMuted, Awake, Agent }

/// <summary>
/// What the island shows (docs/mac-style/brief.md, Island): Chippi, then the highest activity as a lead, a line and a
/// tail. <paramref name="Module"/> is the feature it stands for, so that feature gets no badge beside it.
/// </summary>
public sealed record BarIslandFace(PetMood Mood, IslandLead Lead, Geometry? Glyph, ImageSource? Cover, string Text, string Detail, IslandTail Tail, string? Module, string Name)
{
    /// <summary>Nothing going on: Chippi alone.</summary>
    public static BarIslandFace Rest(PetMood mood) => new(mood, IslandLead.None, null, null, "", "", IslandTail.None, null, "Chippi");

    public bool IsRest => Lead == IslandLead.None && Text.Length == 0;
}

/// <summary>
/// The island: what's live, in a black notch in the middle of the main display's menu bar (Shared/island-notch-brief.md).
/// As tall as the bar and flush with its top, with 12 corners at the bottom; at least 120 wide, and it only widens. Its text
/// and glyphs are white on the black whatever the wallpaper; Chippi, a cover, the amber disc and the red dot keep their
/// own colours. A pointer resting on it for 120 ms grows it 3 taller with a soft shadow; a press opens the notch.
/// </summary>
internal sealed class BarIsland : Border
{
    public const double Tall = 28, Top = 0, Least = 120, Grown = 3;
    private const double Gap = 6, MaxLine = 240;
    internal static readonly TimeSpan HoverDelay = TimeSpan.FromMilliseconds(120);
    private static readonly TimeSpan GrowTime = TimeSpan.FromMilliseconds(150);
    private static readonly Brush Text = Frozen(new SolidColorBrush(Colors.White));
    private static readonly Brush Second = Frozen(new SolidColorBrush(Color.FromRgb(0xB4, 0xB4, 0xB4)));

    private static readonly Brush Critical = Frozen(new SolidColorBrush(Color.FromRgb(0xC4, 0x2B, 0x1C)));
    private static readonly Brush Amber = Frozen(new SolidColorBrush(Color.FromRgb(0xE8, 0x87, 0x5B)));

    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly ChippiPet _pet = new() { Size = 18, IsDecorative = true, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly List<UIElement> _inked = [];
    private Run? _detail;
    private readonly System.Windows.Threading.DispatcherTimer _hover = new() { Interval = HoverDelay };
    private BarIslandFace? _face;
    private string _badges = "";

    public event Action? Pressed;

    /// <summary>Its width changed on its own (a HUD came or went): the bar lays itself out again.</summary>
    public event Action? Resized;

    /// <summary>How long a volume or brightness reading widens the notch.</summary>
    internal static readonly TimeSpan HudTime = TimeSpan.FromSeconds(1.5);
    private const double HudLeast = 240, HudTrack = 96;
    private readonly System.Windows.Threading.DispatcherTimer _hudTimer = new() { Interval = HudTime };
    private IReadOnlyList<IslandBadge> _lastBadges = [];
    private PetColor _lastColor;

    /// <summary>A HUD shows now, for the tests.</summary>
    internal bool ShowsHud { get; private set; }

    /// <summary>
    /// A volume or brightness change: the notch widens to at least 240 for 1.5 s with <paramref name="glyph"/>, a bar at
    /// <paramref name="level"/> (0–1) and the percentage, then shows what it showed. Reading only: it never sets anything.
    /// </summary>
    public void ShowHud(Geometry glyph, double level, string name)
    {
        level = Math.Clamp(level, 0, 1);
        _row.Children.Clear();
        _inked.Clear();
        _detail = null;
        _row.Children.Add(Inked(new LucideIcon { Data = glyph, Size = 14, VerticalAlignment = VerticalAlignment.Center }));
        var track = new Grid { Width = HudTrack, Height = 4, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Frozen(new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF))) });
        track.Children.Add(new Border { CornerRadius = new CornerRadius(2), Background = Text, Width = HudTrack * level, HorizontalAlignment = HorizontalAlignment.Left });
        _row.Children.Add(track);
        string percent = $"{Math.Round(level * 100)}%";
        var text = new TextBlock { Text = percent, FontSize = 12, Width = 34, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0) };
        text.FontFeatures();
        _row.Children.Add(Inked(text));
        MinWidth = HudLeast;
        Paint();
        AutomationProperties.SetName(this, $"{name} {percent}");
        bool was = ShowsHud;
        ShowsHud = true;
        _face = null; // shown again in full when the HUD goes
        _hudTimer.Stop();
        _hudTimer.Start();
        if (!was)
            Resized?.Invoke();
    }

    internal void EndHud()
    {
        _hudTimer.Stop();
        if (!ShowsHud)
            return;
        ShowsHud = false;
        MinWidth = Least;
        if (_shown is { } face)
            Show(face, _lastBadges, _lastColor);
        Resized?.Invoke();
    }

    private BarIslandFace? _shown;
    public event Action? MenuAsked;

    public BarIsland()
    {
        Height = Tall;
        MinWidth = Least;
        CornerRadius = new CornerRadius(0, 0, 12, 12);
        Background = Brushes.Black;
        SnapsToDevicePixels = true;
        _row.HorizontalAlignment = HorizontalAlignment.Center;
        Child = _row;
        ToolTipService.SetInitialShowDelay(this, 700);
        ToolTipService.SetPlacement(this, PlacementMode.Bottom);
        _hover.Tick += (_, _) => { _hover.Stop(); Grow(true); };
        _hudTimer.Tick += (_, _) => EndHud();
        MouseEnter += (_, _) => _hover.Start();
        MouseLeave += (_, _) => { _hover.Stop(); Grow(false); };
        MouseLeftButtonDown += (_, e) => { e.Handled = true; Pressed?.Invoke(); };
        MouseRightButtonUp += (_, e) => { e.Handled = true; MenuAsked?.Invoke(); };
    }

    /// <summary>Shows <paramref name="face"/> with <paramref name="badges"/> beside it. Built again only when what shows changes.</summary>
    public void Show(BarIslandFace face, IReadOnlyList<IslandBadge> badges, PetColor color)
    {
        (_shown, _lastBadges, _lastColor) = (face, badges, color);
        _pet.PetColor = color;
        _pet.ShowMood(face.Mood);
        if (ShowsHud)
            return; // shown when the HUD goes
        string key = string.Join(',', badges);
        if (face with { Mood = PetMood.Idle } == (_face is { } now ? now with { Mood = PetMood.Idle } : null) && key == _badges)
            return;
        (_face, _badges) = (face, key);
        _row.Children.Clear();
        _inked.Clear();
        _detail = null;
        _row.Children.Add(_pet);
        if (Lead(face) is { } lead)
            Add(lead);
        if (face.Text.Length > 0)
        {
            var line = new TextBlock { FontSize = 12, MaxWidth = MaxLine, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
            line.FontFeatures();
            line.Inlines.Add(new Run(face.Text) { FontWeight = FontWeights.SemiBold });
            if (face.Detail.Length > 0)
                line.Inlines.Add(_detail = new Run(" · " + face.Detail));
            Add(Inked(line));
        }
        if (face.Tail == IslandTail.Equalizer)
            Add(Bars([(5, 12, 0.42), (5, 12, 0.36), (5, 12, 0.5)], 2, animate: true));
        else if (face.Tail == IslandTail.Paused)
            Add(Bars([(10, 10, 0), (10, 10, 0)], 3, animate: false));
        foreach (var badge in badges)
            Add(Badge(badge));
        Padding = new Thickness(9, 0, 9, 0);
        Paint();
        AutomationProperties.SetName(this, face.Name);
        ToolTip = face.Name;
    }

    private void Add(UIElement element)
    {
        if (element is FrameworkElement framework)
            framework.Margin = new Thickness(Gap, 0, 0, 0);
        _row.Children.Add(element);
    }

    private T Inked<T>(T element) where T : UIElement
    {
        _inked.Add(element);
        return element;
    }

    private UIElement? Lead(BarIslandFace face) => face.Lead switch
    {
        IslandLead.Glyph when face.Glyph is { } glyph => Inked(new LucideIcon { Data = glyph, Size = 14, VerticalAlignment = VerticalAlignment.Center }),
        IslandLead.Cover when face.Cover is { } art => new Ellipse { Width = 16, Height = 16, Fill = new ImageBrush(art) { Stretch = Stretch.UniformToFill }, VerticalAlignment = VerticalAlignment.Center },
        IslandLead.Cover => Inked(new LucideIcon { Data = LucideIcons.Music, Size = 14, VerticalAlignment = VerticalAlignment.Center }),
        IslandLead.Recording => new Ellipse { Width = 10, Height = 10, Fill = Critical, VerticalAlignment = VerticalAlignment.Center },
        IslandLead.Attention => Disc(face.Glyph ?? LucideIcons.Gauge, Amber),
        _ => null,
    };

    private UIElement Badge(IslandBadge badge) => badge switch
    {
        IslandBadge.MicMuted => Disc(LucideIcons.MicOff, Critical),
        IslandBadge.Agent => Disc(LucideIcons.Gauge, Amber),
        _ => Inked(new LucideIcon { Data = LucideIcons.Coffee, Size = 13, VerticalAlignment = VerticalAlignment.Center }),
    };

    /// <summary>What needs the eye keeps its colour, whatever the ink: a white glyph on a 16 disc.</summary>
    private static Border Disc(Geometry glyph, Brush fill) => new()
    {
        Width = 16, Height = 16, CornerRadius = new CornerRadius(8), Background = fill, VerticalAlignment = VerticalAlignment.Center,
        Child = new LucideIcon { Data = glyph, Size = 10, Brush = Brushes.White, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
    };

    /// <summary>3-wide bars in the ink, from the bottom: the equalizer's move, the pause mark's don't.</summary>
    private StackPanel Bars(IReadOnlyList<(double From, double To, double Seconds)> bars, double gap, bool animate)
    {
        var panel = new StackPanel { Orientation = Orientation.Horizontal, Height = 12, VerticalAlignment = VerticalAlignment.Center };
        for (int i = 0; i < bars.Count; i++)
        {
            var (from, to, seconds) = bars[i];
            var bar = new Rectangle { Width = 3, Height = animate && Motion.IsReduced ? 8 : to, RadiusX = 1.5, RadiusY = 1.5, Margin = new Thickness(i == 0 ? 0 : gap, 0, 0, 0), VerticalAlignment = VerticalAlignment.Bottom };
            if (animate && !Motion.IsReduced)
                bar.BeginAnimation(HeightProperty, new DoubleAnimation(from, to, TimeSpan.FromSeconds(seconds)) { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
            panel.Children.Add(Inked(bar));
        }
        return panel;
    }

    /// <summary>Whether it's grown under a resting pointer, for the tests.</summary>
    internal bool IsGrown { get; private set; }

    /// <summary>Grows 3 taller with a soft shadow under a resting pointer, and back when it leaves; at once with reduced motion.</summary>
    internal void Grow(bool grown)
    {
        if (grown == IsGrown)
            return;
        IsGrown = grown;
        double to = Tall + (grown ? Grown : 0);
        if (Motion.IsReduced)
        {
            BeginAnimation(HeightProperty, null);
            Height = to;
        }
        else
            BeginAnimation(HeightProperty, new DoubleAnimation(to, GrowTime) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        Effect = grown ? new DropShadowEffect { Color = Colors.Black, BlurRadius = 14, ShadowDepth = 4, Direction = 270, Opacity = 0.35 } : null;
    }

    /// <summary>White on the black notch, whatever the wallpaper under the bar.</summary>
    private void Paint()
    {
        foreach (var element in _inked)
        {
            switch (element)
            {
                case TextBlock block:
                    block.Foreground = Text;
                    break;
                case LucideIcon icon:
                    icon.Brush = Text;
                    break;
                case Rectangle bar:
                    bar.Fill = Text;
                    break;
            }
        }
        if (_detail is not null)
            _detail.Foreground = Second;
    }

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
