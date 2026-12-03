// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Shell;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Shell;

namespace Chippi.Features.Finder.Views;

/// <summary>
/// Quick Look's card: the name and Open over the preview. A picture shows Windows' own large thumbnail of it; another
/// file with a preview handler shows that (in the window only: a handler draws in a child window); the rest show their
/// icon, name, kind and size.
/// </summary>
internal sealed class QuickLookCard : Border
{
    public const double CardWidth = 560, HeaderHeight = 40, StageHeight = 330;

    private static readonly HashSet<string> Pictures = new(StringComparer.OrdinalIgnoreCase)
    {
        ".jpg", ".jpeg", ".png", ".gif", ".bmp", ".tif", ".tiff", ".webp", ".heic", ".ico", ".jfif",
    };

    private readonly FinderModel _model;
    private readonly FinderPalette _palette;
    private readonly bool _live;
    private readonly TextBlock _name;
    private readonly Border _stage = new() { Height = StageHeight, ClipToBounds = true };
    private PreviewHost? _host;
    private CancellationTokenSource? _loading;

    public QuickLookCard(FinderModel model, FinderPalette palette, bool glass, bool live)
    {
        _model = model;
        _palette = palette;
        _live = live;
        Width = CardWidth;
        Height = HeaderHeight + StageHeight;
        VerticalAlignment = VerticalAlignment.Center;
        HorizontalAlignment = HorizontalAlignment.Center;
        CornerRadius = new CornerRadius(live ? 0 : 14);
        // Over the view (no blur behind it) the card is near solid; in its window Windows' acrylic is the glass.
        Background = glass ? Brushes.Transparent : palette.GlassSolid;
        BorderBrush = live ? null : palette.GlassEdge;
        BorderThickness = new Thickness(live ? 0 : 1);
        ClipToBounds = true;
        var layout = new DockPanel();
        var header = new Grid { Height = HeaderHeight };
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        header.ColumnDefinitions.Add(new ColumnDefinition());
        header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(80) });
        _name = Parts.Text("", 13, palette.GlassText, FontWeights.SemiBold);
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        Grid.SetColumn(_name, 1);
        header.Children.Add(_name);
        var open = Parts.Button(Parts.Text("Open", 12, palette.GlassText), "Open", 56, 26, 6, palette.GlassButton, () =>
        {
            if (Item is { } item)
                _model.Services.Launch(item.Path);
        });
        open.Background = palette.GlassButton;
        open.HoverBrush = palette.GlassButton;
        open.MouseLeave += (_, _) => open.Background = palette.GlassButton;
        open.HorizontalAlignment = HorizontalAlignment.Right;
        open.Margin = new Thickness(0, 0, 12, 0);
        WindowChrome.SetIsHitTestVisibleInChrome(open, true);
        Grid.SetColumn(open, 2);
        header.Children.Add(open);
        DockPanel.SetDock(header, Dock.Top);
        layout.Children.Add(header);
        layout.Children.Add(_stage);
        Child = layout;
    }

    public FinderItem? Item { get; private set; }

    /// <summary>What the stage shows: "picture", "handler" or "card". The tests read it.</summary>
    public string Shows { get; private set; } = "";

    public void Show(FinderItem item)
    {
        Item = item;
        _name.Text = item.DisplayName;
        _loading?.Cancel();
        _host?.Unload();
        if (!item.IsFolder && Pictures.Contains(item.Extension))
        {
            Shows = "picture";
            var picture = new ItemPicture(StageHeight / 2, _palette, null);
            var image = new Image { Stretch = Stretch.Uniform, Margin = new Thickness(0) };
            RenderOptions.SetBitmapScalingMode(image, BitmapScalingMode.HighQuality);
            var cached = _model.Services.Thumbnails.Cached(item, 1024);
            if (cached is not null)
                image.Source = cached;
            else
            {
                picture.Item = item;
                _stage.Child = picture;
                _ = LoadAsync(item, image);
                return;
            }
            _stage.Child = image;
            return;
        }
        if (_live && !item.IsFolder && PreviewHost.HasHandler(item.Path))
        {
            Shows = "handler";
            _host ??= new PreviewHost();
            _stage.Child = _host;
            if (_host.Show(item.Path))
                return;
        }
        Shows = "card";
        _stage.Child = Card(item);
    }

    private async Task LoadAsync(FinderItem item, Image image)
    {
        var cancel = _loading = new CancellationTokenSource();
        try
        {
            var source = await _model.Services.Thumbnails.GetAsync(item, 1024, cancel.Token);
            if (cancel.IsCancellationRequested || !ReferenceEquals(Item, item))
                return;
            if (source is null)
            {
                Shows = "card";
                _stage.Child = Card(item);
                return;
            }
            image.Source = source;
            _stage.Child = image;
        }
        catch (OperationCanceledException) { }
    }

    private FrameworkElement Card(FinderItem item)
    {
        var panel = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(new ItemPicture(128, _palette, _model.Services.Thumbnails) { Item = item });
        var name = Parts.Text(item.DisplayName, 15, _palette.GlassText, FontWeights.SemiBold);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 14, 0, 4);
        name.MaxWidth = CardWidth - 48;
        panel.Children.Add(name);
        string facts = item.IsFolder ? _model.Kind(item) : $"{_model.Kind(item)}, {FinderFormat.Size(item.Size)}";
        var line = Parts.Text(facts, 12, _palette.GlassText);
        line.Opacity = 0.62;
        line.HorizontalAlignment = HorizontalAlignment.Center;
        panel.Children.Add(line);
        return panel;
    }

    public void Unload()
    {
        _loading?.Cancel();
        _host?.Unload();
        _stage.Child = null;
        Item = null;
    }
}

/// <summary>
/// Quick Look's window: the card on Windows' acrylic, over the middle of the Finder window, never taking the keyboard from
/// it (arrows move, Space or Esc closes, in Finder). A click on it passes its keys back the same way.
/// </summary>
internal sealed class QuickLookWindow : Window, IQuickLook
{
    private readonly Window _owner;
    private readonly FinderView _view;
    private readonly QuickLookCard _card;

    public QuickLookWindow(Window owner, FinderView view, bool light)
    {
        _owner = owner;
        _view = view;
        Owner = owner;
        ShowActivated = false;
        ShowInTaskbar = false;
        WindowStyle = WindowStyle.None;
        ResizeMode = ResizeMode.NoResize;
        Width = QuickLookCard.CardWidth;
        Height = QuickLookCard.HeaderHeight + QuickLookCard.StageHeight;
        Title = "Quick Look";
        bool glass = Glass.On;
        Background = glass ? Brushes.Transparent : view.Palette.Glass;
        WindowChrome.SetWindowChrome(this, new WindowChrome
        {
            CaptionHeight = QuickLookCard.HeaderHeight,
            ResizeBorderThickness = new Thickness(0),
            GlassFrameThickness = glass ? new Thickness(-1) : new Thickness(0, 0, 0, 1),
            UseAeroCaptionButtons = false,
            CornerRadius = new CornerRadius(0),
        });
        _card = new QuickLookCard(view.Model, view.Palette, glass, live: true);
        Content = _card;
        SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(this).Handle;
            if (HwndSource.FromHwnd(handle) is { CompositionTarget: { } target } && glass)
                target.BackgroundColor = Colors.Transparent;
            Glass.Apply(handle, light, glass);
        };
        PreviewKeyDown += (_, e) =>
        {
            e.Handled = _view.Key(e.Key == Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
            if (e.Handled)
                _owner.Activate();
        };
    }

    public bool Shown => IsVisible;

    public void Show(FinderItem item)
    {
        _card.Show(item);
        if (!IsVisible)
        {
            Left = _owner.Left + (_owner.ActualWidth - Width) / 2;
            Top = _owner.Top + Math.Max(60, (_owner.ActualHeight - Height) / 2);
            base.Show();
        }
    }

    public new void Hide()
    {
        _card.Unload();
        base.Hide();
    }
}
