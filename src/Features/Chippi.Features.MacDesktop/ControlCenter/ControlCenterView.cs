// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Markup;
using System.Windows.Media;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>
/// Control Center's panel (Designs/macos-control-center/control-center.html): the tiles in four columns on glass, 340 wide,
/// then Edit. Built without a window, so the tests lay it out and shoot it offscreen. A refresh updates the tiles in place,
/// so the keyboard's focus and a level's drag carry on.
/// </summary>
public sealed class ControlCenterView : UserControl
{
    private const double Gap = 8;

    private readonly CcModel _model;
    private readonly Border _glass = new() { CornerRadius = new CornerRadius(20), BorderThickness = new Thickness(1), Padding = new Thickness(10) };
    private readonly Grid _grid = new();
    private readonly Button _edit;
    private readonly TextBlock _editText = new() { Text = "Edit", FontSize = 12 };
    private readonly Dictionary<string, TileView> _views = [];
    private IReadOnlyList<CcTile> _tiles = [];
    private IReadOnlyList<CcCell> _cells = [];
    private CcPalette _palette;

    /// <summary>A press on a tile's name that has a list (Wi-Fi, Bluetooth, Sound's chevron): the tile, and where it is.</summary>
    public event Action<string>? ListRequested;

    /// <summary>Edit was pressed: Settings opens on Control Center's tiles.</summary>
    public event Action? EditRequested;

    /// <summary>A Chippi tile opened a page or ran a command that takes the screen: the panel closes.</summary>
    public event Action? Done;

    public ControlCenterView(CcModel model, CcPalette palette)
    {
        _model = model;
        _palette = palette;
        Width = CcPlacement.Width;
        // Four equal columns with an 8 gap between each: the gaps are columns of their own, so every square is as wide.
        for (int i = 0; i < CcLayout.Columns; i++)
        {
            if (i > 0)
                _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
            _grid.ColumnDefinitions.Add(new ColumnDefinition());
        }
        _edit = new Button
        {
            Template = Templates.Plain,
            Content = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(14, 5, 14, 5), Child = _editText },
            HorizontalAlignment = HorizontalAlignment.Center,
            Margin = new Thickness(0, Gap, 0, 0),
            FocusVisualStyle = null,
        };
        AutomationProperties.SetName(_edit, "Edit");
        _edit.Click += (_, _) => EditRequested?.Invoke();
        _edit.GotKeyboardFocus += (_, _) => ((Border)_edit.Content).BorderBrush = _palette.Ring;
        _edit.LostKeyboardFocus += (_, _) => ((Border)_edit.Content).BorderBrush = null;
        var stack = new StackPanel();
        stack.Children.Add(_grid);
        stack.Children.Add(_edit);
        _glass.Child = stack;
        Content = _glass;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        PreviewKeyDown += OnKey;
        Apply();
    }

    /// <summary>The theme changed, or transparency did.</summary>
    public void SetPalette(CcPalette palette)
    {
        _palette = palette;
        Apply();
        foreach (var view in _views.Values)
            view.Apply(palette);
        Show();
    }

    private void Apply()
    {
        _glass.Background = _palette.Glass;
        _glass.BorderBrush = _palette.Edge;
        _editText.Foreground = _palette.Ink;
        var edit = (Border)_edit.Content;
        edit.Background = _palette.Tile;
        edit.BorderThickness = new Thickness(1.5);
    }

    private int _reads;

    /// <summary>
    /// Reads Windows and Chippi again and shows the tiles as they are now. Only the newest read shows: a slow older one
    /// (an earlier open's) that comes in after it is dropped.
    /// </summary>
    public async Task RefreshAsync()
    {
        int read = ++_reads;
        var tiles = await _model.ReadAsync();
        if (read != _reads)
            return;
        _tiles = tiles;
        Show();
    }

    /// <summary>The tiles showing, for the tests: each tile's name and caption.</summary>
    internal IReadOnlyList<CcTile> Tiles => _tiles;

    internal TileView? ViewOf(string id) => _views.GetValueOrDefault(id);

    private void Show()
    {
        _cells = CcLayout.Place([.. _tiles.Select(t => t.Span)]);
        var keep = new HashSet<string>(_tiles.Select(t => t.Id));
        foreach (string gone in _views.Keys.Where(id => !keep.Contains(id)).ToList())
            _views.Remove(gone);
        var order = new List<FrameworkElement>();
        for (int i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            if (!_views.TryGetValue(tile.Id, out var view))
            {
                _views[tile.Id] = view = TileView.For(tile, _model, _palette);
                view.Pressed += id => _ = PressAsync(id);
                view.ListPressed += id => ListRequested?.Invoke(id);
            }
            view.Show(tile);
            var cell = _cells[i];
            Grid.SetRow(view.Root, cell.Row);
            Grid.SetColumn(view.Root, cell.Column * 2);
            Grid.SetColumnSpan(view.Root, cell.Span * 2 - 1);
            view.Root.Margin = new Thickness(0, cell.Row == 0 ? 0 : Gap, 0, 0);
            order.Add(view.Root);
        }
        int rows = CcLayout.Rows(_cells);
        while (_grid.RowDefinitions.Count < rows)
            _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        while (_grid.RowDefinitions.Count > rows)
            _grid.RowDefinitions.RemoveAt(_grid.RowDefinitions.Count - 1);
        if (_grid.Children.Count != order.Count || order.Where((e, i) => !ReferenceEquals(_grid.Children[i], e)).Any())
        {
            _grid.Children.Clear();
            foreach (var element in order)
                _grid.Children.Add(element);
        }
    }

    private async Task PressAsync(string id)
    {
        await _model.PressAsync(id);
        if (CcTiles.Runs(id) is { } runs && id is not (CcTiles.KeepAwake or CcTiles.Mic))
        {
            Done?.Invoke(); // a page or a capture takes over from the panel
            return;
        }
        await RefreshAsync();
    }

    /// <summary>A tile's glyph, for Settings' list of tiles.</summary>
    public static Geometry TileGlyph(string id) => id switch
    {
        CcTiles.Display => LucideIcons.Sun,
        CcTiles.Sound => LucideIcons.Volume,
        CcTiles.NowPlaying => LucideIcons.Music,
        _ => TileView.Glyph(id),
    };

    /// <summary>Puts the keyboard on the first tile, as the panel opens from the keyboard's point of view.</summary>
    public void FocusFirst()
    {
        if (_tiles.Count > 0 && _views.TryGetValue(_tiles[0].Id, out var view))
            view.Target.Focus();
    }

    private int Focused()
    {
        for (int i = 0; i < _tiles.Count; i++)
            if (_views.TryGetValue(_tiles[i].Id, out var view) && view.Root.IsKeyboardFocusWithin)
                return i;
        return -1;
    }

    /// <summary>Arrow keys move between tiles; Space switches the focused one; Enter opens its list, or switches it.</summary>
    internal void OnKey(object? sender, KeyEventArgs e)
    {
        int at = Focused();
        CcArrow? arrow = e.Key switch { Key.Left => CcArrow.Left, Key.Right => CcArrow.Right, Key.Up => CcArrow.Up, Key.Down => CcArrow.Down, _ => null };
        if (arrow is { } move)
        {
            // A level takes Left and Right for itself.
            if (at >= 0 && move is CcArrow.Left or CcArrow.Right && _views[_tiles[at].Id] is LevelView && Keyboard.FocusedElement is Slider)
                return;
            if (at < 0 && _edit.IsKeyboardFocused)
            {
                if (move == CcArrow.Up && _tiles.Count > 0)
                    _views[_tiles[^1].Id].Target.Focus();
                e.Handled = true;
                return;
            }
            int next = at < 0 ? 0 : CcLayout.Move(_cells, at, move);
            if (move == CcArrow.Down && next == at && at >= 0)
                _edit.Focus();
            else if (next >= 0)
                _views[_tiles[next].Id].Target.Focus();
            e.Handled = true;
            return;
        }
        if (at < 0)
            return;
        var tile = _tiles[at];
        if (e.Key == Key.Space && _views[tile.Id] is not (LevelView or MediaView))
        {
            _ = PressAsync(tile.Id);
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            if (tile.HasList)
                ListRequested?.Invoke(tile.Id);
            else if (_views[tile.Id] is not (LevelView or MediaView))
                _ = PressAsync(tile.Id);
            e.Handled = true;
        }
    }

    // ----- The tiles -----

    internal abstract class TileView
    {
        public abstract FrameworkElement Root { get; }

        /// <summary>What the keyboard lands on.</summary>
        public abstract Control Target { get; }

        public event Action<string>? Pressed, ListPressed;

        protected string Id = "";

        protected void Press() => Pressed?.Invoke(Id);

        protected void List() => ListPressed?.Invoke(Id);

        public abstract void Show(CcTile tile);

        public abstract void Apply(CcPalette palette);

        public static TileView For(CcTile tile, CcModel model, CcPalette palette) => tile.Id switch
        {
            CcTiles.Display => new LevelView(tile.Id, LucideIcons.Sun, model.Sources.Display, palette),
            CcTiles.Sound => new LevelView(tile.Id, LucideIcons.Volume, model.Sources.Sound, palette),
            CcTiles.NowPlaying => new MediaView(model.Sources.NowPlaying?.Invoke(), palette),
            _ when tile.Span == 1 => new SquareView(tile.Id, palette),
            _ => new WideView(tile.Id, palette),
        };

        public static Geometry Glyph(string id, bool alert = false) => id switch
        {
            CcTiles.WiFi => LucideIcons.Wifi,
            CcTiles.Bluetooth => LucideIcons.Bluetooth,
            CcTiles.KeepAwake => LucideIcons.Coffee,
            CcTiles.DarkMode => LucideIcons.Contrast,
            CcTiles.Mic => alert ? LucideIcons.MicOff : LucideIcons.Mic,
            CcTiles.Capture => LucideIcons.Camera,
            CcTiles.Record => LucideIcons.Circle,
            CcTiles.Displays => LucideIcons.Monitor,
            CcTiles.PickColor => LucideIcons.Pipette,
            CcTiles.CopyText => LucideIcons.ScanText,
            CcTiles.Clipboard => LucideIcons.Clipboard,
            CcTiles.Shelf => LucideIcons.Inbox,
            _ => LucideIcons.Sliders,
        };

        protected static Border Card(CcPalette palette) => new()
        {
            Background = palette.Tile,
            CornerRadius = new CornerRadius(16),
            BorderThickness = new Thickness(1.5),
            BorderBrush = Brushes.Transparent,
        };

        /// <summary>The focus ring: the card's edge while the keyboard is on it.</summary>
        protected static void Ring(Border card, Control target, Func<CcPalette> palette)
        {
            target.FocusVisualStyle = null;
            target.GotKeyboardFocus += (_, _) => card.BorderBrush = palette().Ring;
            target.LostKeyboardFocus += (_, _) => card.BorderBrush = Brushes.Transparent;
        }
    }

    /// <summary>A disc (switches) and a name with its caption (switches too, or opens the list), 2 wide.</summary>
    internal sealed class WideView : TileView
    {
        private readonly Border _card;
        private readonly Disc _disc = new(32, 16);
        private readonly Button _discButton, _label;
        private readonly TextBlock _name = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly TextBlock _caption = new() { FontSize = 11, TextTrimming = TextTrimming.CharacterEllipsis };
        private readonly LucideIcon _chevron = new() { Data = LucideIcons.ChevronRight, Size = 14, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 };
        private CcPalette _palette;
        private CcTile? _tile;

        public WideView(string id, CcPalette palette)
        {
            Id = id;
            _palette = palette;
            _card = Card(palette);
            _discButton = new Button { Template = Templates.Plain, Content = _disc.Root, VerticalAlignment = VerticalAlignment.Center, Focusable = false };
            _discButton.Click += (_, _) => Press();
            var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
            words.Children.Add(_name);
            words.Children.Add(_caption);
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_chevron, System.Windows.Controls.Dock.Right);
            row.Children.Add(_chevron);
            row.Children.Add(words);
            _label = new Button { Template = Templates.Plain, Content = row, HorizontalContentAlignment = HorizontalAlignment.Stretch };
            _label.Click += (_, _) =>
            {
                if (_tile?.HasList == true)
                    List();
                else
                    Press();
            };
            var grid = new DockPanel { Margin = new Thickness(10), MinHeight = 36 };
            DockPanel.SetDock(_discButton, System.Windows.Controls.Dock.Left);
            grid.Children.Add(_discButton);
            grid.Children.Add(_label);
            _card.Child = grid;
            Ring(_card, _label, () => _palette);
            Apply(palette);
        }

        public override FrameworkElement Root => _card;

        public override Control Target => _label;

        public override void Show(CcTile tile)
        {
            _tile = tile;
            _name.Text = tile.Name;
            _caption.Text = tile.Caption ?? "";
            _caption.Visibility = tile.Caption is null ? Visibility.Collapsed : Visibility.Visible;
            _chevron.Visibility = tile.HasList ? Visibility.Visible : Visibility.Collapsed;
            _disc.Show(TileView.Glyph(tile.Id), tile.On, false, _palette);
            AutomationProperties.SetName(_label, tile.Name);
            AutomationProperties.SetItemStatus(_label, tile.Caption ?? "");
            AutomationProperties.SetName(_discButton, tile.Name);
            AutomationProperties.SetItemStatus(_discButton, tile.On ? "On" : "Off");
        }

        public override void Apply(CcPalette palette)
        {
            _palette = palette;
            _card.Background = palette.Tile;
            _name.Foreground = palette.Ink;
            _caption.Foreground = palette.Ink2;
            _chevron.Brush = palette.Ink;
            if (_tile is { } tile)
                Show(tile);
        }

        internal Brush? DiscFill => _disc.Root.Background;

        internal string Caption => _caption.Text;
    }

    /// <summary>A square: the disc over its name; a press runs it.</summary>
    internal sealed class SquareView : TileView
    {
        private readonly Border _card;
        private readonly Disc _disc = new(32, 16);
        private readonly Button _button;
        private readonly TextBlock _name = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 4, 0, 0) };
        private CcPalette _palette;
        private CcTile? _tile;

        public SquareView(string id, CcPalette palette)
        {
            Id = id;
            _palette = palette;
            _card = Card(palette);
            var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 8, 4, 8) };
            _disc.Root.HorizontalAlignment = HorizontalAlignment.Center;
            stack.Children.Add(_disc.Root);
            stack.Children.Add(_name);
            _button = new Button { Template = Templates.Plain, Content = stack, MinHeight = 56 };
            _button.Click += (_, _) => Press();
            _card.Child = _button;
            Ring(_card, _button, () => _palette);
            Apply(palette);
        }

        public override FrameworkElement Root => _card;

        public override Control Target => _button;

        public override void Show(CcTile tile)
        {
            _tile = tile;
            _name.Text = tile.Caption ?? tile.Name;
            _disc.Show(TileView.Glyph(tile.Id, tile.Alert), false, tile.Alert, _palette);
            AutomationProperties.SetName(_button, tile.Name);
            AutomationProperties.SetItemStatus(_button, tile.Id == CcTiles.Mic ? (tile.Alert ? "Muted" : "Live") : tile.Caption ?? "");
            _button.ToolTip = tile.Name;
        }

        public override void Apply(CcPalette palette)
        {
            _palette = palette;
            _card.Background = palette.Tile;
            _name.Foreground = palette.Ink;
            if (_tile is { } tile)
                Show(tile);
        }

        internal Brush? DiscFill => _disc.Root.Background;
    }

    /// <summary>Display or Sound: its name over the 18-tall pill, with the notch's gesture: a press sets, a drag carries on.</summary>
    internal sealed class LevelView : TileView
    {
        private readonly Border _card;
        private readonly TextBlock _name = new() { FontSize = 12, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 0, 0, 8) };
        private readonly LucideIcon _icon = new() { Size = 14, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
        private readonly Button _chevron;
        private readonly LucideIcon _chevronIcon = new() { Data = LucideIcons.ChevronRight, Size = 14, Opacity = 0.7 };
        private readonly IslandTileVolume? _source;
        private CcPalette _palette;
        private bool _reading;

        public readonly Slider Slider;
        public bool Dragging;

        public LevelView(string id, Geometry glyph, Func<IslandTileVolume?>? source, CcPalette palette)
        {
            Id = id;
            _palette = palette;
            _source = source?.Invoke();
            _icon.Data = glyph;
            _card = Card(palette);
            Slider = new Slider
            {
                Minimum = 0, Maximum = 100, SmallChange = 5, LargeChange = 10, IsMoveToPointEnabled = false,
                FocusVisualStyle = null, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0),
            };
            _chevron = new Button { Template = Templates.Plain, Content = _chevronIcon, Margin = new Thickness(8, 0, 0, 0), Focusable = false, VerticalAlignment = VerticalAlignment.Center };
            _chevron.Click += (_, _) => List();
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_icon, System.Windows.Controls.Dock.Left);
            DockPanel.SetDock(_chevron, System.Windows.Controls.Dock.Right);
            row.Children.Add(_icon);
            row.Children.Add(_chevron);
            row.Children.Add(Slider);
            var stack = new StackPanel { Margin = new Thickness(10) };
            stack.Children.Add(_name);
            stack.Children.Add(row);
            _card.Child = stack;
            Ring(_card, Slider, () => _palette);
            Slider.ValueChanged += (_, e) => Moved(e.NewValue);
            Slider.PreviewMouseLeftButtonDown += (_, e) =>
            {
                if (!Slider.IsEnabled || !Pointer.Capture(Slider))
                    return;
                Slider.Focus();
                StartDrag();
                Slider.Value = ValueAt(Pointer.X(e, Slider));
                e.Handled = true;
            };
            Slider.PreviewMouseMove += (_, e) =>
            {
                if (Dragging && Pointer.Captured(Slider))
                    Slider.Value = ValueAt(Pointer.X(e, Slider));
            };
            Slider.PreviewMouseLeftButtonUp += (_, e) =>
            {
                if (Pointer.Captured(Slider))
                {
                    Pointer.Release(Slider);
                    e.Handled = true;
                }
            };
            Slider.LostMouseCapture += (_, _) => EndDrag();
            Apply(palette);
        }

        public override FrameworkElement Root => _card;

        public override Control Target => Slider;

        public override void Show(CcTile tile)
        {
            _name.Text = tile.Caption ?? tile.Name;
            AutomationProperties.SetName(Slider, tile.Name);
            _chevron.Visibility = tile.HasList ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetName(_chevron, "Outputs");
            Read();
        }

        public override void Apply(CcPalette palette)
        {
            _palette = palette;
            _card.Background = palette.Tile;
            _name.Foreground = palette.Ink;
            _icon.Brush = palette.Ink;
            _chevronIcon.Brush = palette.Ink;
            Slider.Template = Templates.Pill(palette);
        }

        private void Read()
        {
            if (Dragging)
                return; // the hand moving it wins over a reading
            double? now = null;
            try { now = _source?.Level(); }
            catch (Exception ex) { Log.Warn("Control Center: reading a level failed", ex); }
            _reading = true;
            Slider.IsEnabled = now is not null;
            Slider.Value = Math.Round((now ?? 0) * 100);
            _reading = false;
        }

        private void Moved(double value)
        {
            if (_reading || _source is not { } source)
                return;
            try
            {
                if (Dragging)
                    source.Set(value / 100);
                else
                {
                    // A key's step is a gesture of its own.
                    source.Begin?.Invoke();
                    try { source.Set(value / 100); }
                    finally { source.End?.Invoke(); }
                }
            }
            catch (Exception ex) { Log.Warn("Control Center: setting a level failed", ex); }
        }

        internal void StartDrag()
        {
            if (Dragging)
                return;
            Dragging = true;
            try { _source?.Begin?.Invoke(); }
            catch (Exception ex) { Log.Warn("Control Center: starting a level's drag failed", ex); }
        }

        internal void EndDrag()
        {
            if (!Dragging)
                return;
            Dragging = false;
            try { _source?.End?.Invoke(); }
            catch (Exception ex) { Log.Warn("Control Center: ending a level's drag failed", ex); }
        }

        private double ValueAt(double x) => Math.Round(Math.Clamp(Slider.ActualWidth > 0 ? x / Slider.ActualWidth : 0, 0, 1) * 100);

        internal bool ChevronShown => _chevron.Visibility == Visibility.Visible;
    }

    /// <summary>The notch's media row, 4 wide, on the tile's card.</summary>
    internal sealed class MediaView : TileView
    {
        private readonly Border _card;
        private readonly Control _target;

        public MediaView(FrameworkElement? row, CcPalette palette)
        {
            Id = CcTiles.NowPlaying;
            _card = Card(palette);
            _card.Padding = new Thickness(10);
            _target = row as Control ?? new ContentControl { Content = row, Focusable = true };
            _card.Child = _target;
            Ring(_card, _target, () => palette);
        }

        public override FrameworkElement Root => _card;

        public override Control Target => _target;

        public override void Show(CcTile tile) => AutomationProperties.SetName(_card, tile.Name);

        public override void Apply(CcPalette palette) => _card.Background = palette.Tile;
    }

    /// <summary>A round disc with a glyph: the accent while on, Critical with white for an alert, plain otherwise.</summary>
    internal sealed class Disc
    {
        public readonly Border Root;
        private readonly LucideIcon _glyph;

        public Disc(double size, double glyph)
        {
            _glyph = new LucideIcon { Size = glyph, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
            Root = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size / 2), Child = _glyph };
        }

        public void Show(Geometry glyph, bool on, bool alert, CcPalette palette)
        {
            _glyph.Data = glyph;
            (Root.Background, _glyph.Brush) = alert ? (palette.Critical, Brushes.White)
                : on ? (palette.Accent, palette.OnAccent)
                : (palette.Disc, palette.Ink);
        }
    }

    /// <summary>The mouse, as a level's drag uses it. Tests stand in for it: a slider that isn't on a screen can't capture.</summary>
    internal static class Pointer
    {
        public static Func<Slider, bool> Capture = slider => slider.CaptureMouse();
        public static Func<Slider, bool> Captured = slider => slider.IsMouseCaptured;
        public static Action<Slider> Release = slider => slider.ReleaseMouseCapture();
        public static Func<MouseEventArgs, Slider, double> X = (e, slider) => e.GetPosition(slider).X;
    }
}

/// <summary>The panel's control templates.</summary>
internal static class Templates
{
    /// <summary>A button that draws only its content, hit-testable across its box, a little faded while pressed.</summary>
    /// Sealed when made, so whichever thread uses it first can apply it: tests build panels on threads of their own.
    public static readonly ControlTemplate Plain = Seal((ControlTemplate)XamlReader.Parse("""
        <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                         xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="ButtonBase">
          <Border x:Name="Box" Background="Transparent">
            <ContentPresenter HorizontalAlignment="{TemplateBinding HorizontalContentAlignment}" VerticalAlignment="{TemplateBinding VerticalContentAlignment}" />
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property="IsPressed" Value="True"><Setter TargetName="Box" Property="Opacity" Value="0.7" /></Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
        """));

    private static ControlTemplate Seal(ControlTemplate template)
    {
        template.Seal();
        return template;
    }

    private static ControlTemplate? _darkPill, _lightPill;

    /// <summary>The notch's level: an 18-tall pill filled to the value, no thumb, in the panel's ink. Still a Slider, so the keyboard and UI Automation's value work.</summary>
    public static ControlTemplate Pill(CcPalette palette)
    {
        ref var cached = ref palette.Light ? ref _lightPill : ref _darkPill;
        return cached ??= (ControlTemplate)XamlReader.Parse($$"""
            <ControlTemplate xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
                             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml" TargetType="Slider">
              <Grid Height="18" VerticalAlignment="Center">
                <Border CornerRadius="9" Background="{{Hex(palette.Track)}}" />
                <Track x:Name="PART_Track">
                  <Track.DecreaseRepeatButton>
                    <RepeatButton Command="Slider.DecreaseLarge" Focusable="False" IsTabStop="False">
                      <RepeatButton.Template>
                        <ControlTemplate TargetType="RepeatButton"><Border CornerRadius="9" Background="{{Hex(palette.Fill)}}" /></ControlTemplate>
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
                <Trigger Property="IsEnabled" Value="False"><Setter Property="Opacity" Value="0.4" /></Trigger>
              </ControlTemplate.Triggers>
            </ControlTemplate>
            """);
    }

    private static string Hex(Brush brush) => brush is SolidColorBrush solid ? solid.Color.ToString() : "#FFFFFFFF";
}
