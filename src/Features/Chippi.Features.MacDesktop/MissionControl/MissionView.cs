// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace Chippi.Features.MacDesktop.MissionControl;

/// <summary>
/// Mission Control's content, the size of the display (Shared/mission-control-brief.md): Windows' virtual desktops by name
/// along the top, the current one outlined, then every window's picture where <see cref="MissionLayout"/> puts it, with its
/// app's icon and title under it, and Enter and Esc at the bottom. Windows draws each live picture over the window
/// (<see cref="Pictures"/> says where), above anything drawn there, so the icon sits under the picture beside the title,
/// never on it. Built without a window, so the tests and the shots lay it out offscreen; there a still stands in for each
/// picture.
/// </summary>
internal sealed class MissionView : UserControl
{
    public const double TileWidth = 192, TileHeight = 108, StripTop = 44, Side = 64, HintRoom = 72, IconSize = 24;

    private readonly MissionModel _model;
    private readonly Func<string, int, Task<ImageSource?>> _icon;
    private readonly Func<MissionWindow, ImageSource?>? _still;
    private readonly Grid _root = new();
    private readonly StackPanel _strip = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, StripTop, 0, 0) };
    private readonly Canvas _windows = new() { Background = Brushes.Transparent };
    private readonly Border _typed = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 58), Padding = new Thickness(12, 4, 12, 4), CornerRadius = new CornerRadius(8), MinWidth = 120, Opacity = 0 };
    private readonly TextBox _field = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 14, Padding = new Thickness(0), FocusVisualStyle = null, HorizontalContentAlignment = HorizontalAlignment.Center, MinWidth = 96 };
    private readonly StackPanel _hint = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 24), Opacity = 0.6, IsHitTestVisible = false };
    private readonly TextBlock _none = new() { Text = "No windows", Foreground = Brushes.White, FontSize = 15, Opacity = 0.7, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed, IsHitTestVisible = false };
    private readonly TextBlock _status = new() { Foreground = Brushes.White, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 92), Opacity = 0.85, IsHitTestVisible = false };
    private readonly List<Slot> _slots = [];
    private IReadOnlyList<Rect> _pictures = [];
    private ImageSource? _wallpaper;
    private Size _laidOutFor;

    /// <summary>The selection's ring: Chippi's accent, as Control Center's (Mission Control is always dark).</summary>
    private static readonly Brush Accent = Frozen(new LinearGradientBrush(Color.FromRgb(0xB7, 0x8F, 0xFF), Color.FromRgb(0x82, 0xAE, 0xFF), new Point(0, 0), new Point(1, 1)));

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private sealed record Slot(MissionWindow Window, Border Picture, Border Ring, FrameworkElement Label, Border Title);

    public MissionView(MissionModel model, Func<string, int, Task<ImageSource?>> icon, bool blurred, Func<MissionWindow, ImageSource?>? still = null)
    {
        _model = model;
        _icon = icon;
        _still = still;
        Focusable = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        AutomationProperties.SetName(_field, "Filter");
        AutomationProperties.SetName(_windows, "Windows");
        _typed.Background = new SolidColorBrush(Color.FromArgb(0xD9, 0x1E, 0x1E, 0x24));
        _typed.Child = _field;
        _field.TextChanged += (_, _) => _model.Type(_field.Text);
        _hint.Children.Add(KeyCap("Enter"));
        _hint.Children.Add(Words("Switch", 18));
        _hint.Children.Add(KeyCap("Esc"));
        _hint.Children.Add(Words("Close", 0));
        _root.Children.Add(_windows);
        _root.Children.Add(_strip);
        _root.Children.Add(_none);
        _root.Children.Add(_status);
        _root.Children.Add(_typed);
        _root.Children.Add(_hint);
        Content = _root;
        SetBlurred(blurred);
        _model.Changed += relaid => Render(relaid);
        PreviewKeyDown += OnKey;
        MouseLeftButtonUp += OnUp;
    }

    /// <summary>Esc or a press on empty space: the window closes.</summary>
    public event Action? Dismissed;

    /// <summary>The pictures moved (laid out again): the window places Windows' live pictures there.</summary>
    public event Action? Placed;

    public TextBox Field => _field;

    /// <summary>Each shown window's picture, in DIPs from the view's top-left, in <see cref="MissionModel.Shown"/>' order.</summary>
    public IReadOnlyList<Rect> Pictures => _pictures;

    /// <summary>The names in the desktops strip as drawn (tests).</summary>
    internal IReadOnlyList<string> DesktopNames => [.. _strip.Children.OfType<FrameworkElement>().Select(e => e.Tag as string ?? "")];

    /// <summary>Over Windows' acrylic, a light tint; without it (transparency effects off) a dense one.</summary>
    public void SetBlurred(bool blurred) =>
        _root.Background = new SolidColorBrush(blurred ? Color.FromArgb(0x8C, 0x08, 0x08, 0x0E) : Color.FromArgb(0xF0, 0x14, 0x14, 0x1A));

    /// <summary>The desktop picture the strip's tiles show; null draws a plain one.</summary>
    public void SetWallpaper(ImageSource? wallpaper)
    {
        _wallpaper = wallpaper;
        RenderStrip();
    }

    /// <summary>Opened: nothing typed, the field holding the keyboard.</summary>
    public void Opened()
    {
        if (_field.Text.Length > 0)
            _field.Text = "";
    }

    /// <summary>Where the pictures may go: under the strip (when it shows), above the hint, inside the sides.</summary>
    internal Rect Area(Size size)
    {
        double top = _model.Desktops is null ? 48 : StripTop + TileHeight + 28 + 24;
        return new Rect(Side, top, Math.Max(1, size.Width - 2 * Side), Math.Max(1, size.Height - top - HintRoom - 24));
    }

    protected override Size MeasureOverride(Size constraint)
    {
        double width = double.IsInfinity(constraint.Width) ? 1920 : constraint.Width;
        double height = double.IsInfinity(constraint.Height) ? 1080 : constraint.Height;
        return base.MeasureOverride(new Size(width, height));
    }

    protected override Size ArrangeOverride(Size size)
    {
        var arranged = base.ArrangeOverride(size);
        if (size != _laidOutFor)
            Render(true, size);
        return arranged;
    }

    // ----- Drawing -----

    private void Render(bool relaid, Size? at = null)
    {
        // Laid out for the size the view was last arranged at (the display's); before that, a full HD display's.
        var size = at ?? (_laidOutFor is { Width: > 0, Height: > 0 } laid ? laid : new Size(1920, 1080));
        if (relaid)
        {
            _laidOutFor = size;
            RenderStrip();
            Lay(size);
        }
        for (int i = 0; i < _slots.Count; i++)
        {
            bool selected = i == _model.Selected;
            _slots[i].Ring.Visibility = selected ? Visibility.Visible : Visibility.Hidden;
            _slots[i].Title.Background = selected ? new SolidColorBrush(Color.FromArgb(0xD9, 0x1E, 0x1E, 0x24)) : Brushes.Transparent;
            AutomationProperties.SetItemStatus(_slots[i].Picture, selected ? "Selected" : "");
        }
        _typed.Opacity = _field.Text.Length > 0 ? 1 : 0;
        _none.Visibility = _model.Shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _none.Text = _model.Windows.Count == 0 ? "No windows" : "No results";
        _status.Text = _model.Status ?? "";
        if (relaid)
            Placed?.Invoke();
    }

    private void RenderStrip()
    {
        _strip.Children.Clear();
        if (_model.Desktops is not { } desktops)
        {
            _strip.Visibility = Visibility.Collapsed;
            return;
        }
        _strip.Visibility = Visibility.Visible;
        for (int i = 0; i < desktops.Names.Count; i++)
        {
            bool current = i == desktops.Current;
            var tile = new Border
            {
                Width = TileWidth, Height = TileHeight, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(2),
                BorderBrush = current ? Brushes.White : Brushes.Transparent,
                Background = _wallpaper is { } picture ? new ImageBrush(picture) { Stretch = Stretch.UniformToFill }
                    : new LinearGradientBrush(Color.FromRgb(0x26, 0x1E, 0x46), Color.FromRgb(0x1A, 0x0F, 0x22), 30),
            };
            var desk = new StackPanel { Margin = new Thickness(14, 0, 14, 0), Tag = desktops.Names[i] };
            desk.Children.Add(tile);
            desk.Children.Add(new TextBlock
            {
                Text = desktops.Names[i], Foreground = Brushes.White, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 0), MaxWidth = TileWidth, TextTrimming = TextTrimming.CharacterEllipsis,
                FontWeight = current ? FontWeights.SemiBold : FontWeights.Normal,
            });
            AutomationProperties.SetName(desk, desktops.Names[i]);
            AutomationProperties.SetItemStatus(desk, current ? "Current" : "");
            _strip.Children.Add(desk);
        }
    }

    private void Lay(Size size)
    {
        _windows.Children.Clear();
        _slots.Clear();
        var shown = _model.Shown;
        _pictures = MissionLayout.Place([.. shown.Select(w => w.Frame)], size, Area(size));
        double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        for (int i = 0; i < shown.Count && i < _pictures.Count; i++)
        {
            var window = shown[i];
            var r = _pictures[i];
            var picture = new Border
            {
                Width = r.Width, Height = r.Height, Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x1F, 0x25)),
                Effect = new DropShadowEffect { BlurRadius = 36, ShadowDepth = 12, Direction = 270, Opacity = 0.45 },
                Opacity = window.Minimized ? 0.55 : 1,
                Cursor = Cursors.Hand,
            };
            if (_still?.Invoke(window) is { } still)
                picture.Child = new Image { Source = still, Stretch = Stretch.Fill };
            AutomationProperties.SetName(picture, window.Title.Length > 0 ? window.Title : window.App);
            Canvas.SetLeft(picture, r.X);
            Canvas.SetTop(picture, r.Y);
            var ring = new Border
            {
                Width = r.Width + 14, Height = r.Height + 14, CornerRadius = new CornerRadius(6), BorderThickness = new Thickness(4),
                Visibility = Visibility.Hidden, IsHitTestVisible = false,
            };
            ring.BorderBrush = Accent;
            Canvas.SetLeft(ring, r.X - 7);
            Canvas.SetTop(ring, r.Y - 7);
            var icon = new Image { Width = IconSize, Height = IconSize, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, Visibility = Visibility.Collapsed };
            _ = LoadIcon(icon, window.Path, (int)Math.Round(IconSize * scale));
            var text = new TextBlock
            {
                Text = window.Title.Length > 0 ? window.Title : window.App, Foreground = Brushes.White, FontSize = 13,
                TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center,
            };
            var title = new Border { CornerRadius = new CornerRadius(7), Padding = new Thickness(8, 3, 8, 3), Child = text };
            var label = new StackPanel { Orientation = Orientation.Horizontal, Children = { icon, title }, IsHitTestVisible = false, Tag = r };
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            double room = Math.Max(IconSize + 40, r.Width + MissionLayout.Gap - 8);
            text.MaxWidth = Math.Max(24, room - IconSize - 6 - 16);
            label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            Canvas.SetLeft(label, r.X + (r.Width - label.DesiredSize.Width) / 2);
            Canvas.SetTop(label, r.Y + r.Height + 10);
            int index = i;
            picture.MouseEnter += (_, _) => _model.Select(index);
            picture.MouseLeave += (_, _) => { if (_model.Selected == index && !IsKeyboardSelecting) _model.Select(-1); };
            picture.MouseLeftButtonUp += (_, e) =>
            {
                e.Handled = true;
                _model.Switch(window);
            };
            _windows.Children.Add(ring);
            _windows.Children.Add(picture);
            _windows.Children.Add(label);
            _slots.Add(new Slot(window, picture, ring, label, title));
        }
    }

    /// <summary>The last selection came from the arrows: the pointer leaving a picture doesn't clear it.</summary>
    private bool IsKeyboardSelecting { get; set; }

    private async Task LoadIcon(Image image, string path, int pixels)
    {
        if (path.Length == 0)
            return;
        try
        {
            image.Source = await _icon(path, Math.Clamp(pixels, 16, 256));
            if (image.Source is null)
                return;
            image.Visibility = Visibility.Visible;
            // The label grew by the icon: centre it under its picture again.
            if (image.Parent is FrameworkElement label && label.Tag is Rect picture)
            {
                label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                Canvas.SetLeft(label, picture.X + (picture.Width - label.DesiredSize.Width) / 2);
            }
        }
        catch (Exception ex) { Chippi.Core.Diagnostics.Log.Warn("Mission Control: an icon didn't load", ex); }
    }

    private static Border KeyCap(string text) => new()
    {
        Background = new SolidColorBrush(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)), CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 1),
        Margin = new Thickness(0, 0, 6, 0), Child = new TextBlock { Text = text, Foreground = Brushes.White, FontSize = 13 },
    };

    private static TextBlock Words(string text, double after) =>
        new() { Text = text, Foreground = Brushes.White, FontSize = 13, Margin = new Thickness(0, 0, after, 0) };

    // ----- Input -----

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                e.Handled = true;
                if (_field.Text.Length > 0)
                    _field.Text = "";
                else
                    Dismissed?.Invoke();
                break;
            case Key.Enter:
                e.Handled = true;
                _model.SwitchSelected();
                break;
            case Key.Left or Key.Right or Key.Up or Key.Down:
                e.Handled = true;
                IsKeyboardSelecting = true;
                _model.Move(e.Key == Key.Left ? -1 : e.Key == Key.Right ? 1 : 0, e.Key == Key.Up ? -1 : e.Key == Key.Down ? 1 : 0, _pictures);
                break;
            default:
                if (!_field.IsKeyboardFocused)
                    _field.Focus();
                break;
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        if (e.Handled)
            return;
        // A press off every picture (the strip's names too: they don't switch) closes, as Esc does.
        e.Handled = true;
        Dismissed?.Invoke();
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        IsKeyboardSelecting = false;
    }

    /// <summary>The picture under <paramref name="at"/> (view DIPs), or -1 (tests stand in for the pointer).</summary>
    internal int PictureAt(Point at)
    {
        for (int i = 0; i < _pictures.Count; i++)
            if (_pictures[i].Contains(at))
                return i;
        return -1;
    }
}
