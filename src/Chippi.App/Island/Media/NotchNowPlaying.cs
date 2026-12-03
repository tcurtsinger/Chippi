// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Chippi.Core.Config;
using Chippi.Core.Diagnostics;
using Chippi.UI.Controls;
using Chippi.UI.Pet;

namespace Chippi.App.Island.Media;

/// <summary>
/// What's playing, in the macOS shell's open notch (Designs/macos-island/a-notch.html), 366 wide. As the Controls home's
/// <see cref="Row"/>: a card with a 40 cover, the title and artist, and the transport. As the Now Playing
/// <see cref="Page"/>: an 84 cover, the title (15 / 600), the artist, the transport and the timeline. Nothing playing is
/// one compact row: Chippi asleep and "Nothing playing".
/// </summary>
internal sealed class NotchNowPlaying : UserControl
{
    public enum Kind { Row, Page }

    private readonly IMediaSessions _media;
    private readonly Kind _kind;
    private readonly Border _cover;
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _artist = new() { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly Button _previous, _playPause, _next;
    private readonly LucideIcon _playGlyph = new() { Data = LucideIcons.Play, Filled = true };
    private readonly Grid _timeline = new() { Margin = new Thickness(0, 10, 0, 0) };
    private readonly Border _fill = new() { Height = 4, CornerRadius = new CornerRadius(2), HorizontalAlignment = HorizontalAlignment.Left };
    private readonly TextBlock _elapsed = new() { FontSize = 11, MinWidth = 30 }, _remaining = new() { FontSize = 11, MinWidth = 34, TextAlignment = TextAlignment.Right };
    private readonly FrameworkElement _playing, _nothing;
    private readonly ChippiPet _asleep = new() { Size = 40, Mood = PetMood.Sleepy, IsDecorative = true };
    private readonly DispatcherTimer _tick = new() { Interval = TimeSpan.FromMilliseconds(500) };

    public NotchNowPlaying(IMediaSessions media, Kind kind)
    {
        _media = media;
        _kind = kind;
        bool page = kind == Kind.Page;
        double cover = page ? 84 : 40;
        _cover = new Border { Width = cover, Height = cover, CornerRadius = new CornerRadius(page ? 12 : 8), ClipToBounds = true, VerticalAlignment = VerticalAlignment.Center };
        _cover.SetResourceReference(Border.BackgroundProperty, "IslandButtonBrush");
        _title.FontSize = page ? 15 : 13;
        if (page)
            _title.LineHeight = 20;
        _artist.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextSecondaryBrush");
        _artist.Margin = new Thickness(0, 1, 0, page ? 8 : 0);
        double box = page ? 32 : 28, main = page ? 38 : 32;
        _previous = Transport(LucideIcons.SkipBack, box, "Previous", () => _media.PreviousAsync());
        _playGlyph.Size = page ? 14 : 12;
        _playPause = Transport(_playGlyph, main, "Play", () => _media.PlayPauseAsync(), primary: true);
        _next = Transport(LucideIcons.SkipForward, box, "Next", () => _media.NextAsync());
        var transport = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Children = { _previous, _playPause, _next } };
        foreach (Button button in transport.Children)
            button.Margin = new Thickness(page ? 3 : 1, 0, page ? 3 : 1, 0);

        var words = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(page ? 12 : 10, 0, 0, 0), Children = { _title, _artist } };
        if (page)
        {
            transport.HorizontalAlignment = HorizontalAlignment.Left;
            transport.Margin = new Thickness(-3, 0, 0, 0);
            words.Children.Add(transport);
            var row = new DockPanel { Children = { _cover, words } };
            DockPanel.SetDock(_cover, Dock.Left);
            _timeline.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _timeline.ColumnDefinitions.Add(new ColumnDefinition());
            _timeline.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var track = new Grid { Height = 4, Margin = new Thickness(8, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            var trough = new Border { CornerRadius = new CornerRadius(2) };
            trough.SetResourceReference(Border.BackgroundProperty, "IslandTrackBrush");
            _fill.SetResourceReference(Border.BackgroundProperty, "IslandTextBrush");
            track.Children.Add(trough);
            track.Children.Add(_fill);
            track.SizeChanged += (_, _) => ShowTime();
            Grid.SetColumn(track, 1);
            Grid.SetColumn(_remaining, 2);
            foreach (var text in new[] { _elapsed, _remaining })
            {
                System.Windows.Documents.Typography.SetNumeralAlignment(text, FontNumeralAlignment.Tabular);
                text.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextSecondaryBrush");
                text.VerticalAlignment = VerticalAlignment.Center;
            }
            _timeline.Children.Add(_elapsed);
            _timeline.Children.Add(track);
            _timeline.Children.Add(_remaining);
            _playing = new StackPanel { Children = { row, _timeline } };
        }
        else
        {
            var row = new DockPanel { LastChildFill = true };
            DockPanel.SetDock(_cover, Dock.Left);
            DockPanel.SetDock(transport, Dock.Right);
            row.Children.Add(_cover);
            row.Children.Add(transport);
            row.Children.Add(words);
            _playing = Card(row);
        }

        var nothingText = new TextBlock { Text = "Nothing playing", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        nothingText.SetResourceReference(TextBlock.ForegroundProperty, "IslandTextSecondaryBrush");
        _asleep.Size = page ? 40 : 28;
        var nothing = new StackPanel { Orientation = Orientation.Horizontal, Children = { _asleep, nothingText } };
        // On the page: 120 tall at least, centered in whatever height the notch gives it (the rail's, when that's taller).
        _nothing = page ? new Border { MinHeight = 120, Child = new Border { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, Child = nothing } } : Card(nothing);

        Content = new Grid { Children = { _playing, _nothing } };
        _tick.Tick += (_, _) => ShowTime();
        Loaded += (_, _) => { _media.Changed += OnChanged; Show(); };
        Unloaded += (_, _) => { _media.Changed -= OnChanged; _tick.Stop(); };
        Show();
    }

    internal void SetPetColor(PetColor color) => _asleep.PetColor = color;

    /// <summary>Whether it shows "Nothing playing", for the tests.</summary>
    internal bool ShowsNothing => _nothing.Visibility == Visibility.Visible;

    /// <summary>The 12-cornered card the Controls home's rows sit on.</summary>
    internal static Border Card(UIElement child)
    {
        var card = new Border { CornerRadius = new CornerRadius(12), Padding = new Thickness(10, 8, 10, 8), Child = child };
        card.SetResourceReference(Border.BackgroundProperty, "IslandPanelBrush");
        return card;
    }

    private Button Transport(Geometry data, double box, string name, Func<Task> run) =>
        Transport(new LucideIcon { Data = data, Size = _kind == Kind.Page ? 14 : 12, Filled = true }, box, name, run);

    private static Button Transport(LucideIcon glyph, double box, string name, Func<Task> run, bool primary = false)
    {
        var button = new Button { Width = box, Height = box, Content = glyph, ToolTip = name };
        button.SetResourceReference(StyleProperty, "IslandIconButtonStyle");
        if (primary)
        {
            // The play disc: white with a black glyph, as in the design.
            button.Background = Brushes.White;
            glyph.Brush = Brushes.Black;
            button.Template = Round(box);
        }
        else
            glyph.SetResourceReference(LucideIcon.BrushProperty, "IslandTextBrush");
        AutomationProperties.SetName(button, name);
        button.Click += async (_, _) =>
        {
            try { await run(); }
            catch (Exception ex) { Log.Warn($"Island: {name} failed", ex); }
        };
        return button;
    }

    private static ControlTemplate Round(double box)
    {
        var template = new ControlTemplate(typeof(Button));
        var disc = new FrameworkElementFactory(typeof(Border));
        disc.SetValue(Border.CornerRadiusProperty, new CornerRadius(box / 2));
        disc.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        content.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        disc.AppendChild(content);
        template.VisualTree = disc;
        return template;
    }

    private void OnChanged(object? sender, EventArgs e) => Dispatcher.BeginInvoke(Show);

    private void Show()
    {
        var track = _media.Current;
        bool nothing = track is null;
        _playing.Visibility = nothing ? Visibility.Collapsed : Visibility.Visible;
        _nothing.Visibility = nothing ? Visibility.Visible : Visibility.Collapsed;
        if (track is null)
        {
            _tick.Stop();
            return;
        }
        _title.Text = track.Title;
        _artist.Text = track.Artist;
        _cover.Child = track.Artwork is { } art ? new Image { Source = art, Stretch = Stretch.UniformToFill } : null;
        _playGlyph.Data = track.Playing ? LucideIcons.Pause : LucideIcons.Play;
        string verb = track.Playing ? "Pause" : "Play";
        AutomationProperties.SetName(_playPause, verb);
        _playPause.ToolTip = verb;
        _previous.IsEnabled = track.CanPrevious;
        _next.IsEnabled = track.CanNext;
        _playPause.IsEnabled = track.PlayPause != PlayPauseCommand.None;
        if (_kind == Kind.Page)
        {
            ShowTime();
            if (track.Playing && IsLoaded) _tick.Start(); else _tick.Stop();
        }
    }

    private void ShowTime()
    {
        if (_media.Current is not { } track || track.Duration <= TimeSpan.Zero)
        {
            _timeline.Visibility = Visibility.Collapsed;
            return;
        }
        _timeline.Visibility = Visibility.Visible;
        var at = track.PositionAt(DateTimeOffset.Now);
        if (at > track.Duration) at = track.Duration;
        _elapsed.Text = NowPlayingView.Clock(at);
        _remaining.Text = "-" + NowPlayingView.Clock(track.Duration - at);
        double width = (_fill.Parent as FrameworkElement)?.ActualWidth ?? 0;
        _fill.Width = width * (at.TotalSeconds / track.Duration.TotalSeconds);
    }
}
