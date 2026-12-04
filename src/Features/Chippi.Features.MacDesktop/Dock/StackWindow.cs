// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Controls;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// An open stack over its tile: never activated, never in Alt+Tab. It holds the keyboard as the dock's menus do
/// (<see cref="MenuFocus"/>), so Esc closes it, and so does a press anywhere else. While a file is dragged out it stays
/// open; the drop target decides copy or move, and the stack itself never deletes anything.
/// </summary>
internal sealed class StackWindow : Window
{
    private const double ShadowRoom = 40, Gap = 12;

    private readonly Point _anchor;
    private readonly DockEdge _edge;
    private readonly double _scale;
    private readonly object _holder = new();
    private readonly DispatcherTimer _watch;
    private readonly TranslateTransform _rise = new();
    private nint _hwnd;
    private bool _dragging, _pressedBefore, _closing;

    public StackCard Card { get; }

    public StackWindow(StackCard card, Point anchor, DockEdge edge, double scale, ShellThumbnails pictures, Action<string> open, Action openFolder)
    {
        Card = card;
        _anchor = anchor;
        _edge = edge;
        _scale = scale;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        ResizeMode = ResizeMode.NoResize;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        card.Margin = new Thickness(ShadowRoom);
        card.RenderTransform = _rise;
        Content = card;
        SizeToContent = SizeToContent.WidthAndHeight;
        card.Opened += entry => { Close(); open(entry.Path); };
        card.OpenFolder += () => { Close(); openFolder(); };
        card.DragOut += (entry, from) => DragOut(entry, from);
        Fill(pictures);

        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, (_, _) => WatchPress(), Dispatcher);
        SourceInitialized += (_, _) => _hwnd = Native.MakeNoActivate(this);
        ContentRendered += (_, _) =>
        {
            Place();
            Rise();
            _pressedBefore = Pressing();
            _watch.Start();
        };
        Closed += (_, _) =>
        {
            _watch.Stop();
            MenuFocus.Shared.Release(_holder);
        };
    }

    public new void Show()
    {
        base.Show();
        // The keyboard, for Esc; another app coming forward closes it as it closes a menu.
        MenuFocus.Shared.Hold(_holder, Native.Cursor(), () => Dispatcher.BeginInvoke(Close));
    }

    public new void Close()
    {
        if (_closing)
            return;
        _closing = true;
        base.Close();
    }

    /// <summary>Each file's picture: at once when it's been read before, else as Windows reads it.</summary>
    private void Fill(ShellThumbnails pictures)
    {
        foreach (var (entry, image) in Card.Pictures)
        {
            int pixels = (int)Math.Round(image.Width * _scale);
            if (pictures.Cached(entry.Path, entry.Modified, entry.Size, pixels) is { } known)
            {
                image.Source = known;
                continue;
            }
            _ = Load(entry, image, pixels);
        }

        async Task Load(DockStacks.Entry entry, System.Windows.Controls.Image image, int pixels)
        {
            try { image.Source = await pictures.GetAsync(entry.Path, entry.Modified, entry.Size, pixels, CancellationToken.None) ?? image.Source; }
            catch (OperationCanceledException) { }
        }
    }

    private void DragOut(DockStacks.Entry entry, FrameworkElement from)
    {
        _dragging = true;
        try
        {
            var data = new DataObject(DataFormats.FileDrop, new[] { entry.Path });
            DragDrop.DoDragDrop(from, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link);
        }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Log.Warn("macOS shell: dragging a file out of a stack failed", ex);
        }
        finally
        {
            _dragging = false;
            _pressedBefore = Pressing();
        }
    }

    /// <summary>A press outside the card closes it, which its no-activate window can't see from a click elsewhere.</summary>
    private void WatchPress()
    {
        if (_dragging || _hwnd == 0)
            return;
        bool pressing = Pressing();
        if (pressing && !_pressedBefore && !Card.IsMouseOver)
        {
            var at = Native.Cursor();
            var card = Card.PointFromScreen(at);
            if (!new Rect(Card.RenderSize).Contains(card))
                Close();
        }
        _pressedBefore = pressing;
    }

    private static bool Pressing() => (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;

    /// <summary>Above the tile (beside it on a side dock), 12 clear of it, inside the display.</summary>
    private void Place()
    {
        if (_hwnd == 0)
            return;
        double width = ActualWidth * _scale, height = ActualHeight * _scale, room = ShadowRoom * _scale, gap = Gap * _scale;
        var bounds = _edge switch
        {
            DockEdge.Left => new Rect(_anchor.X + gap - room, _anchor.Y - height / 2, width, height),
            DockEdge.Right => new Rect(_anchor.X - width - gap + room, _anchor.Y - height / 2, width, height),
            _ => new Rect(_anchor.X - width / 2, _anchor.Y - height - gap + room, width, height),
        };
        if (Native.Area(Native.MonitorFromPoint(new Native.Point { X = (int)_anchor.X, Y = (int)_anchor.Y }, Native.MonitorDefaultToNearest)) is { } m)
        {
            bounds.X = Math.Clamp(bounds.X, m.Monitor.Left - room, Math.Max(m.Monitor.Left - room, m.Monitor.Right - width + room));
            bounds.Y = Math.Clamp(bounds.Y, m.Monitor.Top - room, Math.Max(m.Monitor.Top - room, m.Monitor.Bottom - height + room));
        }
        Native.Place(_hwnd, bounds);
    }

    /// <summary>The mock's rise: 8 up and in over 220 ms; at once with reduced motion.</summary>
    private void Rise()
    {
        if (Motion.IsReduced)
            return;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        double from = _edge switch { DockEdge.Left => -8, DockEdge.Right => 8, _ => 8 };
        var duration = TimeSpan.FromMilliseconds(220);
        if (_edge == DockEdge.Bottom)
            _rise.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(from, 0, duration) { EasingFunction = ease });
        else
            _rise.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(from, 0, duration) { EasingFunction = ease });
        Card.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, duration) { EasingFunction = ease });
    }
}
