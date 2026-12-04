// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using Chippi.Features.AppSwitcher.Windows;
using Chippi.Features.MacDesktop.Shell;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// An app's windows over its dock icon, as the App switcher shows them: Windows' own live previews (DWM thumbnails, never
/// captured), each with its title. A click brings that window to the front.
/// </summary>
internal sealed class DockPreview : Window
{
    internal const double SlotWidth = 200, SlotHeight = 124, TitleHeight = 24, Pad = 10, ShadowRoom = 24;

    private readonly DockApp _app;
    private readonly Point _anchor;
    private readonly MacDesktop.DockEdge _edge;
    private readonly double _scale;
    private readonly Action<nint> _chosen;
    private readonly List<(WindowPreview? Preview, Border Slot)> _slots = [];
    private nint _hwnd;

    public DockPreview(DockApp app, Point anchor, MacDesktop.DockEdge edge, double scale, bool light, Action<nint> chosen)
    {
        _app = app;
        _anchor = anchor;
        _edge = edge;
        _scale = scale;
        _chosen = chosen;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var palette = PreviewPalette.For(light);
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var window in app.Windows.Take(6))
        {
            var slot = Slot(window.Title.Length > 0 ? window.Title : app.Name, palette);
            nint handle = window.Handle;
            slot.MouseLeftButtonUp += (_, _) => _chosen(handle);
            row.Children.Add(slot);
            _slots.Add((null, slot));
        }
        var card = new Border
        {
            Margin = new Thickness(ShadowRoom), Padding = new Thickness(Pad), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
            Child = row,
            Background = palette.Card, BorderBrush = palette.Edge,
            Effect = new DropShadowEffect { BlurRadius = 24, ShadowDepth = 6, Direction = 270, Opacity = light ? 0.16 : 0.3 },
        };
        Content = card;
        SizeToContent = SizeToContent.WidthAndHeight;
        SourceInitialized += (_, _) => _hwnd = Native.MakeNoActivate(this);
        MouseLeave += (_, _) => Dispatcher.BeginInvoke(() => { if (!IsMouseOver) Close(); });
        ContentRendered += (_, _) => PlaceAndDraw();
        Closed += (_, _) => { foreach (var (preview, _) in _slots) preview?.Dispose(); };
    }

    /// <summary>
    /// One window's place: the picture's room on top (Windows draws the window there, over the card) and its title in a
    /// row of its own under it, so the picture never covers it.
    /// </summary>
    internal static Border Slot(string title, PreviewPalette palette)
    {
        var text = new TextBlock
        {
            Text = title, ToolTip = title, FontSize = 12, Foreground = palette.Ink, TextTrimming = TextTrimming.CharacterEllipsis,
            TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 4, 0),
        };
        var grid = new Grid { RowDefinitions = { new RowDefinition { Height = new GridLength(SlotHeight - 8) }, new RowDefinition { Height = new GridLength(TitleHeight) } } };
        Grid.SetRow(text, 1);
        grid.Children.Add(text);
        var slot = new Border
        {
            Width = SlotWidth, Height = SlotHeight + TitleHeight, Padding = new Thickness(4), CornerRadius = new CornerRadius(6),
            Background = Brushes.Transparent, Child = grid,
        };
        slot.MouseEnter += (_, _) => slot.Background = palette.Hover;
        slot.MouseLeave += (_, _) => slot.Background = Brushes.Transparent;
        return slot;
    }

    /// <summary>Hangs the card over the icon, inside the display, then has Windows draw each window into its slot.</summary>
    private void PlaceAndDraw()
    {
        if (_hwnd == 0)
            return;
        double width = ActualWidth * _scale, height = ActualHeight * _scale;
        var monitor = Native.Area(Native.MonitorFromPoint(new Native.Point { X = (int)_anchor.X, Y = (int)_anchor.Y }, Native.MonitorDefaultToNearest));
        var bounds = _edge switch
        {
            MacDesktop.DockEdge.Left => new Rect(_anchor.X, _anchor.Y - height / 2, width, height),
            MacDesktop.DockEdge.Right => new Rect(_anchor.X - width, _anchor.Y - height / 2, width, height),
            _ => new Rect(_anchor.X - width / 2, _anchor.Y - height + ShadowRoom * _scale - 6 * _scale, width, height),
        };
        if (monitor is { } m)
            bounds.X = Math.Clamp(bounds.X, m.Monitor.Left, Math.Max(m.Monitor.Left, m.Monitor.Right - width));
        Native.Place(_hwnd, bounds);
        for (int i = 0; i < _slots.Count; i++)
        {
            var slot = _slots[i].Slot;
            var preview = WindowPreview.Create(_hwnd, _app.Windows[i].Handle);
            _slots[i] = (preview, slot);
            if (preview is null)
                continue;
            var topLeft = slot.TranslatePoint(new Point(4, 4), this);
            var (sourceWidth, sourceHeight) = preview.SourceSize;
            double room = (SlotWidth - 8) * _scale, roomHeight = (SlotHeight - 8) * _scale;
            double fit = sourceWidth > 0 && sourceHeight > 0 ? Math.Min(room / sourceWidth, roomHeight / sourceHeight) : 1;
            double w = sourceWidth * fit, h = sourceHeight * fit;
            double left = topLeft.X * _scale + (room - w) / 2, top = topLeft.Y * _scale + (roomHeight - h) / 2;
            preview.Place((int)left, (int)top, (int)(left + w), (int)(top + h));
        }
    }
}

/// <summary>The preview card's colors, the dock's own (its name labels'), so it reads the same in dark and light.</summary>
internal sealed record PreviewPalette(Brush Card, Brush Edge, Brush Ink, Brush Hover)
{
    public static PreviewPalette For(bool light) => light
        ? new(Frozen(Color.FromArgb(0xF5, 0xF6, 0xF6, 0xF8)), Frozen(Color.FromArgb(0x14, 0x00, 0x00, 0x00)), Frozen(Color.FromRgb(0x1A, 0x1A, 0x1A)), Frozen(Color.FromArgb(0x14, 0x00, 0x00, 0x00)))
        : new(Frozen(Color.FromArgb(0xF5, 0x28, 0x28, 0x2C)), Frozen(Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF)), Frozen(Colors.White), Frozen(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
