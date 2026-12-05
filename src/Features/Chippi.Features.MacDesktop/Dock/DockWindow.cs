// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;
using System.Windows.Threading;
using Chippi.Core.Input;
using Chippi.Features.AppSwitcher.Windows;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Controls;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>
/// The dock's window on the main display: a glass shelf of 48-DIP icons, 16 corners, a dot under each running app, with
/// Windows' acrylic blurring what's behind it (DockBackdrop). Icons near the pointer grow (DockLayout.Magnified), easing in
/// and out. An AppBar while it's always shown, so maximized windows stop above it. Never takes the keyboard. Its clear
/// margin around the shelf passes clicks through (a layered window's clear pixels do).
/// </summary>
internal sealed class DockWindow : Window
{
    /// <summary>
    /// The window's depth from its edge: the shelf, its gap, the largest magnified icon's reach past the shelf, and the name
    /// above it with its shadow.
    /// </summary>
    private static readonly double Depth = DockLayout.Reserved + DockLayout.Overhang(MacDesktopSettings.MaxMagnified) + 10 + 28 + 16;

    /// <summary>A clear color that still takes the pointer: a layered window passes clicks through only where it's fully clear.</summary>
    private static readonly Brush Touchable = Frozen(Color.FromArgb(1, 0, 0, 0));

    private readonly DockController _dock;
    private readonly Grid _root = new();
    private readonly Border _band = new() { Background = Touchable, Visibility = Visibility.Collapsed };
    private double _fit = 1;
    private bool _holdMagnify;
    private bool _transparency = true;
    private readonly Border _shelf = new();
    private readonly Border _shadow = new() { IsHitTestVisible = false };
    // The shelf and its shadow sit in a holder that is centered on the dock's edge and never changes length while the
    // icons grow: the shelf grows inside it, from margins that shrink by whole pixels (Seat).
    private readonly Grid _holder = new();
    private readonly StackPanel _row = new() { Orientation = Orientation.Horizontal };
    private readonly Canvas _overlay = new() { IsHitTestVisible = false };
    private readonly Border _label = new() { Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 10, 4), BorderThickness = new Thickness(1) };
    private readonly Border _status = new() { Visibility = Visibility.Collapsed, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 3, 4, 3), BorderThickness = new Thickness(1) };
    private readonly TextBlock _statusText = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _statusUndo = new() { Content = "Undo", Margin = new Thickness(8, 0, 0, 0), Padding = new Thickness(8, 1, 8, 2), FontSize = 12 };
    private DispatcherTimer? _statusTimer;
    private Action? _undo;
    private DockTile? _labelTile;
    private readonly TranslateTransform _labelGlide = new();
    private readonly DispatcherTimer _settle;
    private bool _still = true;
    private double _grown;
    private DockBackdrop? _backdrop;
    private bool _framing;
    private TimeSpan _lastFrame;
    private DateTime _edgeSince = DateTime.MaxValue;
    private DateTime _slideUntil = DateTime.MinValue;
    private readonly TextBlock _labelText = new() { FontSize = 12, MaxWidth = 320, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TranslateTransform _slide = new();
    private readonly DispatcherTimer _watch;
    private readonly List<DockTile> _tiles = [];
    private AppBar? _appBar;
    private nint _hwnd;
    private Rect _monitor;
    private double _scale = 1;

    /// <summary>Device pixels per DIP on the dock's monitor.</summary>
    internal double Scale => _scale;
    private bool _shown = true;
    private bool _fullscreen;
    private DateTime _leftAt = DateTime.MaxValue;
    private int _tick;
    private DockTile? _pressed;
    private Point _pressAt, _dragOrigin;
    private Vector _grip;
    private bool _dragging;
    private DockPreview? _preview;
    private DockTile? _previewTile;
    private DispatcherTimer? _previewDelay;
    private ContextMenu? _menu;

    public DockWindow(DockController dock)
    {
        _dock = dock;
        Title = "Chippi dock";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        UseLayoutRounding = true;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        Content = _root;

        _shelf.CornerRadius = new CornerRadius(DockLayout.Corner);
        _shelf.BorderThickness = new Thickness(1);
        _shelf.Child = _row;
        _shelf.RenderTransform = _slide;
        // The tint and shadow are their own layer behind the shelf, so the icons growing don't redraw through an effect.
        _shadow.CornerRadius = new CornerRadius(DockLayout.Corner);
        _shadow.RenderTransform = _slide;
        _shadow.SetBinding(WidthProperty, new System.Windows.Data.Binding(nameof(ActualWidth)) { Source = _shelf });
        _shadow.SetBinding(HeightProperty, new System.Windows.Data.Binding(nameof(ActualHeight)) { Source = _shelf });
        _shelf.SizeChanged += (_, _) => { SizeBand(); SyncBackdrop(); };
        // Under everything: while the icons are magnified, the strip they grow into takes the pointer, so a click on a round
        // icon's clear corner lands on the icon and the pointer crossing between two grown icons stays in the dock.
        _band.RenderTransform = _slide;
        _root.Children.Add(_band);
        _shelf.HorizontalAlignment = _shadow.HorizontalAlignment = HorizontalAlignment.Left;
        _shelf.VerticalAlignment = _shadow.VerticalAlignment = VerticalAlignment.Top;
        _holder.Children.Add(_shadow);
        _shelf.AllowDrop = true;
        _shelf.Drop += OnShelfDrop;
        _shelf.DragOver += (_, e) =>
        {
            e.Effects = Files(e) is { } f && (f.All(IsProgram) || (RightSide(e.GetPosition(_root)) && f.All(Directory.Exists))) ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        _holder.Children.Add(_shelf);
        _root.Children.Add(_holder);
        _label.Child = _labelText;
        _label.RenderTransform = _labelGlide;
        _label.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Direction = 270, Opacity = 0.28 };
        _overlay.Children.Add(_label);
        _root.Children.Add(_overlay);
        _statusUndo.SetResourceReference(StyleProperty, "SubtleButtonStyle");
        _statusUndo.Click += (_, _) => { var undo = _undo; HideStatus(); undo?.Invoke(); };
        _status.Child = new StackPanel { Orientation = Orientation.Horizontal, Children = { _statusText, _statusUndo } };
        _status.Effect = new DropShadowEffect { BlurRadius = 16, ShadowDepth = 4, Direction = 270, Opacity = 0.28 };
        _status.MouseEnter += (_, _) => _statusTimer?.Stop();
        _status.MouseLeave += (_, _) => _statusTimer?.Start();
        _root.Children.Add(_status);
        ApplyTheme();
        ThemeManager.ThemeChanged += OnThemeChanged;

        _root.MouseMove += (_, e) => Magnify(e.GetPosition(_row));
        // An open menu holds the mouse, which reads as the pointer leaving: the icons stay as they are under it.
        _root.MouseLeave += (_, _) => { if (!_dragging && !_holdMagnify) Magnify(null); _leftAt = DateTime.UtcNow; HideLabel(); };
        _root.MouseEnter += (_, _) => _leftAt = DateTime.MaxValue;
        // Files dragged over the dock grow the icons under them too, as the pointer does.
        _root.AllowDrop = true;
        _root.PreviewDragOver += (_, e) => { _leftAt = DateTime.MaxValue; Magnify(e.GetPosition(_row)); };
        _root.DragLeave += (_, e) =>
        {
            // Leave bubbles up from each icon as the drag crosses it; only leaving the shelf puts them at rest.
            if (OverShelf(e.GetPosition(_row)))
                return;
            Magnify(null);
            HideLabel();
            _leftAt = DateTime.UtcNow;
        };
        _root.Drop += (_, _) => Magnify(null);
        // A press on an empty spot of the dock (no icon took it) shows the desktop.
        // The dock's ends show the desktop before any icon sees the press: a grown icon drawn over the end doesn't take it.
        _root.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!_dock.Settings.ShowDesktop || _dragging || _pressed is not null || !OverShelf(e.GetPosition(_row)))
                return;
            var at = e.GetPosition(_root);
            if (!AtEnd(at, out double start, out double end))
                return;
            Chippi.Core.Diagnostics.Log.Info($"macOS shell: end press at {Along(at):0} (icons rest {start:0} to {end:0}) over {Under(e.OriginalSource)}");
            e.Handled = true;
            _endPress.Press();
            // Held through the release, wherever it is: a release off the dock still ends the press.
            if (!_root.CaptureMouse())
                _endPress.Cancel();
        };
        _root.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!_endPress.Held)
                return;
            e.Handled = true;
            var at = e.GetPosition(_root);
            var shelf = _shelf.TransformToAncestor(_root).TransformBounds(new Rect(_shelf.RenderSize));
            bool show = _endPress.Release(DockLayout.OnDock(at, shelf, Edge) && AtEnd(at, out double _, out double _));
            if (_root.IsMouseCaptured)
                _root.ReleaseMouseCapture();
            if (show)
                _dock.ToggleDesktop();
        };
        _root.LostMouseCapture += (_, _) => _endPress.Cancel();
        foreach (var empty in new FrameworkElement[] { _shelf, _band })
        {
            empty.MouseLeftButtonDown += (_, e) => { if (!e.Handled) _emptyPress = true; };
            empty.MouseLeftButtonUp += (_, e) =>
            {
                bool pressed = _emptyPress;
                _emptyPress = false;
                if (!e.Handled && pressed && _pressed is null && !_dragging)
                    EmptyPress(e.GetPosition(_root));
            };
        }

        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(100), DispatcherPriority.Background, (_, _) => Watch(), Dispatcher);
        // The icons and the name follow the pointer by fractions of a pixel; once they've been still this long, the ones
        // at rest and the name settle onto whole pixels, where they're sharp.
        _settle = new DispatcherTimer(TimeSpan.FromMilliseconds(250), DispatcherPriority.Background, (_, _) =>
        {
            _settle!.Stop();
            _still = true;
            Seat();
            PlaceLabel();
        }, Dispatcher);
        _settle.Stop();
        DpiChanged += (_, _) => Seat(); // slots are whole pixels of the display the dock is on
        SourceInitialized += (_, _) =>
        {
            _hwnd = Native.MakeNoActivate(this, Hook);
            _transparency = DockBackdrop.TransparencyOn();
            _backdrop = DockBackdrop.Create(ThemeManager.IsLight);
            ApplyTheme();
            Place();
            SyncSlots();
            _watch.Start();
        };
        IsVisibleChanged += (_, _) => SyncBackdrop();
        Closed += (_, _) =>
        {
            _watch.Stop();
            _statusTimer?.Stop();
            _settle.Stop();
            StopFrames();
            ThemeManager.ThemeChanged -= OnThemeChanged;
            _appBar?.Dispose();
            ClosePreview();
            CloseStack();
            CloseSlots();
            BarQuestion.Close();
            if (_menu is { IsOpen: true })
                _menu.IsOpen = false;
            _backdrop?.Dispose();
            _backdrop = null;
        };
    }

    private void OnThemeChanged(object? sender, EventArgs e) => ApplyTheme();

    private DockEdge Edge => _dock.Settings.DockPosition;

    private bool Horizontal => Edge == DockEdge.Bottom;

    /// <summary>
    /// The glass in the app theme: the mockup's tint over Windows' acrylic, or a denser tint to read the same where there's
    /// no acrylic (transparency effects off). The shadow is the mockup's, deeper in dark.
    /// </summary>
    private void ApplyTheme()
    {
        bool light = ThemeManager.IsLight;
        bool blurred = _backdrop is not null && _backdrop.SetTint(light);
        byte fill = blurred ? (byte)0x73 : (byte)0xC4;
        // The tint is drawn by the shadow layer under the shelf, which casts the shadow from it: a drop shadow takes the
        // caster's alpha, so its opacity is the mockup's divided by the tint's. The shelf draws only its edge and the icons.
        _shadow.Background = Frozen(light ? Color.FromArgb(fill, 0xF6, 0xF6, 0xF8) : Color.FromArgb(fill, 0x28, 0x28, 0x2E));
        _shelf.Background = Brushes.Transparent;
        _shelf.BorderBrush = Frozen(light ? Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x21, 0xFF, 0xFF, 0xFF));
        _shadow.Effect = new DropShadowEffect { BlurRadius = 30, ShadowDepth = 10, Direction = 270, Opacity = Math.Min(1, (light ? 0.18 : 0.45) / (fill / 255.0)), Color = Colors.Black };
        var tip = Frozen(light ? Color.FromArgb(0xF0, 0xF6, 0xF6, 0xF8) : Color.FromArgb(0xF0, 0x28, 0x28, 0x2C));
        var tipEdge = Frozen(light ? Color.FromArgb(0x14, 0x00, 0x00, 0x00) : Color.FromArgb(0x1F, 0xFF, 0xFF, 0xFF));
        var ink = Frozen(light ? Color.FromRgb(0x1A, 0x1A, 0x1A) : Colors.White);
        _label.Background = _status.Background = tip;
        _label.BorderBrush = _status.BorderBrush = tipEdge;
        _labelText.Foreground = _statusText.Foreground = ink;
        if (_label.Effect is DropShadowEffect labelShadow)
            labelShadow.Opacity = light ? 0.14 : 0.28;
        if (_status.Effect is DropShadowEffect statusShadow)
            statusShadow.Opacity = light ? 0.14 : 0.28;
        var dot = Frozen(light ? Color.FromRgb(0x3A, 0x3A, 0x3A) : Color.FromRgb(0xE6, 0xE6, 0xE6));
        var settings = _dock.Settings;
        var tint = TintOf(settings);
        foreach (var tile in _tiles)
        {
            tile.Dot.Fill = dot;
            tile.SetLine(_shelf.BorderBrush);
            if (tile.App is { } app && !DockFinder.IsBundled(tile.Key))
                tile.UseIcon(Controller.IconOf(app));
            if (tile.Stack is not null)
                tile.RefreshStack();
            tile.SetStyle(settings.IconStyle, tint, light);
        }
    }

    /// <summary>Tinted's color: the one picked in Settings, else the app's accent.</summary>
    internal static Color TintOf(MacDesktopSettings settings) =>
        IconStyles.ParseTint(settings.Tint)
        ?? (Application.Current?.TryFindResource("AccentBrush") as SolidColorBrush)?.Color
        ?? DefaultTint;

    /// <summary>The accent's dark-theme blue, for a dock with no app around it (tests, shots).</summary>
    internal static readonly Color DefaultTint = Color.FromRgb(0x4C, 0xC2, 0xFF);

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private nint Hook(nint hwnd, int msg, nint wParam, nint lParam, ref bool handled)
    {
        if ((uint)msg == AppBar.CallbackMessage && (uint)wParam == Native.AbnPosChanged)
            Dispatcher.BeginInvoke(() => { _appBar?.Invalidate(); Place(); });
        return 0;
    }

    public void SettingsChanged()
    {
        Place();
        ApplyTheme();
    }

    /// <summary>
    /// Shrinks the shelf to fit its edge when there are more apps than the display has room for, leaving room for the icons
    /// to grow under the pointer. 1 while it fits.
    /// </summary>
    private void UpdateFit()
    {
        double extent = Horizontal ? _root.Width : _root.Height;
        if (double.IsNaN(extent) || extent <= 0)
            return;
        int dividers = _tiles.Count(t => t.IsDivider);
        var rest = Enumerable.Repeat(DockLayout.Icon, _tiles.Count - dividers).ToArray();
        double growth = _dock.Settings.Magnify ? DockLayout.Growth(_dock.Settings.MagnifiedSize) : 0;
        double fit = DockLayout.Fit(DockLayout.Length(rest, dividers) + 2 * DockLayout.Edge + growth, extent - 24);
        if (fit == _fit)
            return;
        _fit = fit;
        _holder.LayoutTransform = fit < 1 ? new ScaleTransform(fit, fit) : Transform.Identity;
    }

    /// <summary>The strip that takes the pointer while the icons are magnified: the shelf, its gap and the icons' reach.</summary>
    private void SizeBand()
    {
        double reach = (DockLayout.Reserved + DockLayout.Overhang(_dock.Settings.MagnifiedSize) + 4) * _fit;
        // Past each end too: the shelf grows as the icons do, so its ends move away under a pointer going for them; this
        // keeps them a steady target for Show desktop.
        double ends = 2 * DockLayout.EndReach * _fit;
        _band.Width = Horizontal ? _shelf.ActualWidth * _fit + ends : reach;
        _band.Height = Horizontal ? reach : _shelf.ActualHeight * _fit + ends;
    }

    /// <summary>Puts the window along the dock's edge of the main display and reserves its strip while it's always shown.</summary>
    public void Place()
    {
        if (_hwnd == 0 || Native.Area(DockController.MainDisplay) is not { } area)
            return;
        _monitor = area.Monitor;
        _scale = area.Scale;
        double depth = Math.Round(Depth * _scale);
        var bounds = Edge switch
        {
            DockEdge.Left => new Rect(_monitor.Left, area.Work.Top, depth, area.Work.Height),
            DockEdge.Right => new Rect(_monitor.Right - depth, area.Work.Top, depth, area.Work.Height),
            _ => new Rect(_monitor.Left, _monitor.Bottom - depth, _monitor.Width, depth),
        };
        bool reserve = _dock.Settings.DockHide == DockHiding.AlwaysShown;
        if (reserve)
        {
            _appBar ??= AppBar.Register(_hwnd);
            _appBar?.Reserve(Edge switch { DockEdge.Left => ScreenEdge.Left, DockEdge.Right => ScreenEdge.Right, _ => ScreenEdge.Bottom },
                _monitor, Math.Round(DockLayout.Reserved * _scale));
        }
        else
        {
            _appBar?.Dispose();
            _appBar = null;
        }
        Native.Place(_hwnd, bounds);
        _root.Width = bounds.Width / _scale;
        _root.Height = bounds.Height / _scale;
        _row.Orientation = Horizontal ? Orientation.Horizontal : Orientation.Vertical;
        _holder.HorizontalAlignment = Edge switch { DockEdge.Left => HorizontalAlignment.Left, DockEdge.Right => HorizontalAlignment.Right, _ => HorizontalAlignment.Center };
        _holder.VerticalAlignment = Horizontal ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        _holder.Margin = Edge switch
        {
            DockEdge.Left => new Thickness(DockLayout.EdgeGap, 0, 0, 0),
            DockEdge.Right => new Thickness(0, 0, DockLayout.EdgeGap, 0),
            _ => new Thickness(0, 0, 0, DockLayout.EdgeGap),
        };
        _band.HorizontalAlignment = _holder.HorizontalAlignment;
        _band.VerticalAlignment = _holder.VerticalAlignment;
        _status.HorizontalAlignment = Horizontal ? HorizontalAlignment.Center : _holder.HorizontalAlignment;
        _status.VerticalAlignment = Horizontal ? VerticalAlignment.Bottom : VerticalAlignment.Center;
        _status.Margin = Edge switch
        {
            DockEdge.Left => new Thickness(DockLayout.Reserved + 16, 0, 0, 0),
            DockEdge.Right => new Thickness(0, 0, DockLayout.Reserved + 16, 0),
            _ => new Thickness(0, 0, 0, DockLayout.Reserved + 34),
        };
        _shelf.Padding = Horizontal ? new Thickness(DockLayout.Padding, 0, DockLayout.Padding, 0) : new Thickness(0, DockLayout.Padding, 0, DockLayout.Padding);
        if (Horizontal) { _shelf.Height = DockLayout.Shelf; _shelf.Width = double.NaN; }
        else { _shelf.Width = DockLayout.Shelf; _shelf.Height = double.NaN; }
        foreach (var tile in _tiles)
        {
            tile.Orient(Edge);
            tile.Refresh(); // the display's scale or the magnified size may have changed
        }
        UpdateFit();
        Seat();
        SizeBand();
        if (!reserve && _shown && !PointerNear())
            SetShown(false, animate: false);
        else if (reserve && !_shown)
            SetShown(true, animate: false);
        SyncBackdrop();
    }

    // ----- Tiles -----

    public void SetApps(IReadOnlyList<DockApp> apps)
    {
        var wanted = new List<(string Key, Func<DockTile> Make, Action<DockTile> Update)>
        {
            ("start", () => DockTile.Start(this), _ => { }),
        };
        if (Controller.Finder is { } finder)
            wanted.Add((DockFinder.Key, () => DockTile.Finder(this, finder), tile => tile.Update(finder)));
        if (Controller.Settings.LaunchpadTile)
            wanted.Add((DockTile.LaunchpadKey, () => DockTile.Launchpad(this), _ => { }));
        if (Controller.Notes is { } notes)
            wanted.Add((DockNotes.Key, () => DockTile.Notes(this, notes), tile => tile.Update(notes)));
        foreach (var app in apps)
            wanted.Add((app.Key, () => DockTile.ForApp(this, app), tile => tile.Update(app)));
        if (Controller.Recent.Count > 0)
        {
            wanted.Add(("|recent", () => DockTile.Divider("|recent"), _ => { }));
            foreach (var app in Controller.Recent)
                wanted.Add((app.Key, () => DockTile.ForApp(this, app), tile => tile.Update(app)));
        }
        wanted.Add(("|", () => DockTile.Divider(), _ => { }));
        foreach (var (window, app) in Controller.Minimized)
            wanted.Add((DockTile.MinimizedKey(window.Handle), () => DockTile.ForMinimized(this, window, app), _ => { }));
        foreach (var stack in Controller.Stacks)
            wanted.Add((DockStacks.Key(stack.Folder), () => DockTile.ForStack(this, stack), tile => tile.UpdateStack(stack)));
        wanted.Add(("bin", () => DockTile.Bin(this), _ => { }));

        if (_dragging)
            return; // the drag ends with its own refresh
        var existing = _tiles.ToDictionary(t => t.Key);
        var next = new List<DockTile>();
        bool changed = wanted.Count != _tiles.Count;
        for (int i = 0; i < wanted.Count; i++)
        {
            var (key, make, update) = wanted[i];
            if (existing.TryGetValue(key, out var tile))
                update(tile);
            else
            {
                tile = make();
                tile.Orient(Edge);
            }
            changed |= i >= _tiles.Count || _tiles[i] != tile;
            next.Add(tile);
        }
        // Most reads change nothing but a dot: the row is put together again only when an app comes, goes or moves, so the
        // icon under the pointer keeps its name, its press and its preview.
        if (!changed)
            return;
        _tiles.Clear();
        _tiles.AddRange(next);
        _row.Children.Clear();
        foreach (var tile in _tiles)
            _row.Children.Add(tile);
        ApplyTheme();
        UpdateFit();
        Seat();
        SyncSlots();
    }

    // ----- Minimized windows' slots -----

    private readonly Dictionary<nint, (WindowPreview Preview, DockTile Tile)> _slots = [];
    private readonly Dictionary<nint, (int Left, int Top, int Right, int Bottom, bool Visible, byte Opacity)> _slotPlaces = [];
    private bool _followingSlots;

    /// <summary>
    /// Has Windows draw each minimized window's kept picture into its slot, and stops for slots that went. The pictures draw
    /// above the dock and can't be clipped, so while any is shown they're placed again on every frame the dock draws
    /// (magnification, sliding, a drag), from where each slot's card is drawn then.
    /// </summary>
    private void SyncSlots()
    {
        var wanted = _tiles.Where(t => t.Minimized is not null).ToDictionary(t => t.Minimized!.Handle);
        foreach (var gone in _slots.Keys.Where(h => !wanted.TryGetValue(h, out var tile) || tile != _slots[h].Tile).ToArray())
        {
            _slots[gone].Preview.Dispose();
            _slots.Remove(gone);
            _slotPlaces.Remove(gone);
        }
        if (_hwnd != 0)
            foreach (var (handle, tile) in wanted)
                if (!_slots.ContainsKey(handle) && WindowPreview.Create(_hwnd, handle) is { } preview)
                    _slots[handle] = (preview, tile);
        bool follow = _slots.Count > 0;
        if (follow && !_followingSlots)
            CompositionTarget.Rendering += FollowSlots;
        else if (!follow && _followingSlots)
            CompositionTarget.Rendering -= FollowSlots;
        _followingSlots = follow;
        if (follow)
            PlaceSlots();
    }

    private void FollowSlots(object? sender, EventArgs e) => PlaceSlots();

    private void PlaceSlots()
    {
        bool shown = IsVisible && _shown;
        foreach (var (handle, (preview, tile)) in _slots)
        {
            (int, int, int, int, bool, byte) place = default;
            if (shown && tile.IsVisible && PresentationSource.FromVisual(tile) is not null)
            {
                var (width, height) = preview.SourceSize;
                var picture = DockLayout.SlotPicture(width, height);
                var drawn = tile.Art.TransformToAncestor(_root).TransformBounds(picture);
                byte opacity = (byte)Math.Round(255 * Math.Clamp(tile.SlotOpacity, 0, 1));
                place = ((int)Math.Round(drawn.Left * _scale), (int)Math.Round(drawn.Top * _scale), (int)Math.Round(drawn.Right * _scale), (int)Math.Round(drawn.Bottom * _scale), true, opacity);
            }
            if (_slotPlaces.TryGetValue(handle, out var last) && last == place)
                continue;
            _slotPlaces[handle] = place;
            preview.Place(place.Item1, place.Item2, place.Item3, place.Item4, place.Item5, place.Item6);
        }
    }

    private void CloseSlots()
    {
        if (_followingSlots)
            CompositionTarget.Rendering -= FollowSlots;
        _followingSlots = false;
        foreach (var (preview, _) in _slots.Values)
            preview.Dispose();
        _slots.Clear();
        _slotPlaces.Clear();
    }

    /// <summary>The red badges again, after the hidden taskbar's buttons changed.</summary>
    public void RefreshBadges()
    {
        foreach (var tile in _tiles)
            if (tile.App is { } app)
                tile.SetBadge(_dock.BadgeOf(app));
    }

    // ----- Magnification -----

    /// <summary>Sets each icon's size for the pointer (null: all at rest); the frames ease them there.</summary>
    private void Magnify(Point? pointer)
    {
        if (_dragging)
            return;
        bool on = _dock.Settings.Magnify && pointer is { } p && OverShelf(p);
        _band.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        double along = pointer is { } q ? (Horizontal ? q.X : q.Y) : 0;
        double offset = 0;
        foreach (var tile in _tiles)
        {
            double center = offset + tile.Rest / 2;
            offset += tile.Rest + DockLayout.Gap;
            if (tile.IsDivider)
                continue;
            tile.Target = on ? DockLayout.Magnified((along - RestToNow(center)) / (DockLayout.Icon + DockLayout.Gap), _dock.Settings.MagnifiedSize) : DockLayout.Icon;
        }
        if (Motion.IsReduced)
        {
            if (_tiles.Any(t => !t.IsDivider && t.Size != t.Target))
                Moving();
            foreach (var tile in _tiles.Where(t => !t.IsDivider))
                tile.SetSize(tile.Target);
            Seat();
            _root.UpdateLayout();
            PlaceLabel();
            SyncBackdrop();
        }
        else
            StartFrames();
    }

    /// <summary>Puts every icon at rest at once (a drag starting).</summary>
    private void Rest()
    {
        foreach (var tile in _tiles.Where(t => !t.IsDivider))
        {
            tile.Target = DockLayout.Icon;
            tile.SetSize(DockLayout.Icon);
        }
        Seat();
    }

    /// <summary>An icon has changed size: the row glides until it has been still a moment.</summary>
    private void Moving()
    {
        _still = false;
        _settle.Stop();
        _settle.Start();
    }

    /// <summary>Device pixels per DIP, as layout rounds to them.</summary>
    private double Pixels => VisualTreeHelper.GetDpi(this).DpiScaleX;

    private void Seat() =>
        _grown = Seat(_tiles, _shelf, _shadow, Horizontal, _dock.Settings.Magnify ? _dock.Settings.MagnifiedSize : DockLayout.Icon, Pixels, _still);

    /// <summary>
    /// Puts every tile in its slot for its size now (DockLayout.Slots): slots on whole pixels, the icons in them drawn at
    /// their exact sizes and places. Returns how much longer the row is than at rest.
    /// </summary>
    /// <remarks>
    /// The shelf starts at the edge of its holder, after a margin that is its room to grow less half of what it has grown:
    /// whole pixels, so it grows a pixel to each side at a time and the holder's length never changes. Centered by layout
    /// on its own length, a middle on a half pixel is rounded to the even one, and the shelf grows 0 then 2 pixels to a
    /// side in turn, which a margin on a centered shelf doesn't change: the two are rounded as one.
    /// </remarks>
    internal static double Seat(IReadOnlyList<DockTile> tiles, FrameworkElement shelf, FrameworkElement shadow, bool horizontal, double magnified, double pixels, bool still)
    {
        var sizes = new double[tiles.Count];
        var rests = new double[tiles.Count];
        for (int i = 0; i < tiles.Count; i++)
        {
            rests[i] = tiles[i].Rest;
            sizes[i] = tiles[i].IsDivider ? rests[i] : tiles[i].Size;
        }
        var slots = DockLayout.Slots(sizes, rests, pixels, still, out double grown);
        for (int i = 0; i < tiles.Count; i++)
            tiles[i].Place(slots[i]);
        double room = DockLayout.Room(magnified, pixels) - grown / 2;
        var margin = horizontal ? new Thickness(room, 0, room, 0) : new Thickness(0, room, 0, room);
        if (shelf.Margin != margin)
            shelf.Margin = shadow.Margin = margin;
        return grown;
    }

    // ----- Frames: icons easing to their size, the name following its icon, the blur following the shelf -----

    private void StartFrames()
    {
        if (_framing)
            return;
        _framing = true;
        _lastFrame = TimeSpan.Zero;
        CompositionTarget.Rendering += OnFrame;
    }

    private void StopFrames()
    {
        if (!_framing)
            return;
        _framing = false;
        CompositionTarget.Rendering -= OnFrame;
    }

    /// <summary>
    /// Each frame: icons ease toward their size (about 60 ms to most of the way, so they keep up with the pointer and settle
    /// softly when it leaves), the name stays over its icon, and the blur follows the shelf while it slides.
    /// </summary>
    private void OnFrame(object? sender, EventArgs e)
    {
        var now = e is RenderingEventArgs r ? r.RenderingTime : TimeSpan.Zero;
        double dt = _lastFrame == TimeSpan.Zero ? 16 : Math.Clamp((now - _lastFrame).TotalMilliseconds, 1, 50);
        _lastFrame = now;
        double k = 1 - Math.Exp(-dt / 30);
        bool moving = false, changed = false;
        foreach (var tile in _tiles)
        {
            if (tile.IsDivider || tile.Size == tile.Target)
                continue;
            changed = true;
            double next = tile.Size + (tile.Target - tile.Size) * k;
            if (Math.Abs(tile.Target - next) < 0.25)
                next = tile.Target;
            else
                moving = true;
            tile.SetSize(next);
        }
        bool sliding = DateTime.UtcNow < _slideUntil;
        if (!moving && !sliding)
            StopFrames();
        if (changed)
            Moving();
        Seat();
        _root.UpdateLayout();
        PlaceLabel();
        SyncBackdrop();
    }

    /// <summary>Puts the blur under the shelf where it is now, inside its 1px edge; hidden while the dock is.</summary>
    private void SyncBackdrop()
    {
        if (_backdrop is null || _hwnd == 0)
            return;
        if (!IsVisible || _fullscreen || (!_shown && DateTime.UtcNow >= _slideUntil) || PresentationSource.FromVisual(_shelf) is null || _shelf.ActualWidth <= 0)
        {
            _backdrop.Hide();
            return;
        }
        var topLeft = _shelf.PointToScreen(new Point(1, 1));
        var bottomRight = _shelf.PointToScreen(new Point(_shelf.ActualWidth - 1, _shelf.ActualHeight - 1));
        _backdrop.Place(_hwnd, new Rect(topLeft, bottomRight), (DockLayout.Corner - 1) * _scale * _fit);
    }

    // Icons are measured against where they sit at rest, so the row doesn't chase the pointer: rest centers are offsets from
    // the row's start at rest, and the row's start moves as the shelf grows about its middle.
    private double RestToNow(double restCenter) => restCenter + _grown / 2;

    private bool OverShelf(Point inRow)
    {
        var size = _row.RenderSize;
        double reach = 28;
        return Horizontal
            ? inRow.X >= -reach && inRow.X <= size.Width + reach && inRow.Y >= -40 && inRow.Y <= size.Height + DockLayout.EdgeGap + 2
            : inRow.Y >= -reach && inRow.Y <= size.Height + reach;
    }

    // ----- Show desktop -----

    private bool _emptyPress;

    private readonly DockLayout.EndPress _endPress = new();

    /// <summary>A press between icons (the ends are taken earlier, <see cref="AtEnd"/>): only at rest.</summary>
    private void EmptyPress(Point at)
    {
        if (!_dock.Settings.ShowDesktop || _tiles.Count == 0)
            return;
        AtEnd(at, out double start, out double end);
        if (DockLayout.ShowsDesktop(Along(at), start, end, onIcon: false, magnified: _band.Visibility == Visibility.Visible))
            _dock.ToggleDesktop();
    }

    /// <summary>
    /// Whether <paramref name="at"/> is past the icons' resting extent: where the row's tiles would end at rest, centred on
    /// the row as it is now (it grows about its middle).
    /// </summary>
    private bool AtEnd(Point at, out double start, out double end)
    {
        double rest = _tiles.Sum(t => t.Rest + DockLayout.Gap);
        double middle = (Horizontal ? _row.ActualWidth : _row.ActualHeight) / 2;
        double from = middle - rest / 2, to = from + rest - DockLayout.Gap;
        Point Local(double along) => Horizontal ? new Point(along, _row.ActualHeight / 2) : new Point(_row.ActualWidth / 2, along);
        start = Along(_row.TranslatePoint(Local(from), _root));
        end = Along(_row.TranslatePoint(Local(to), _root));
        return _tiles.Count > 0 && DockLayout.ShowsDesktop(Along(at), start, end, onIcon: true, magnified: true);
    }

    /// <summary>What a press landed on, for the log: the tile's key, or the element's kind.</summary>
    private static string Under(object source)
    {
        for (var node = source as DependencyObject; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is DockTile tile)
                return "tile " + tile.Key;
        return source.GetType().Name;
    }

    // ----- The name above an icon -----

    private DispatcherTimer? _labelDelay;
    private DateTime? _labelHiddenAt;

    /// <summary>
    /// The pointer came onto an icon: its name shows after a short rest, or at once while the pointer moves along the dock;
    /// never while Labels is off or an icon is being dragged.
    /// </summary>
    internal void HoverLabel(DockTile tile, string name)
    {
        _labelDelay?.Stop();
        if (!_dock.Settings.Labels || _dragging)
            return;
        var wait = DockLayout.LabelWait(_labelHiddenAt, DateTime.UtcNow);
        if (wait == TimeSpan.Zero)
        {
            ShowLabel(tile, name);
            return;
        }
        _labelDelay ??= new DispatcherTimer(DispatcherPriority.Normal, Dispatcher);
        _labelDelay.Interval = wait;
        _labelDelay.Tick -= OnLabelDelay;
        _labelDelay.Tick += OnLabelDelay;
        _labelPending = (tile, name);
        _labelDelay.Start();
    }

    private (DockTile Tile, string Name)? _labelPending;

    private void OnLabelDelay(object? sender, EventArgs e)
    {
        _labelDelay?.Stop();
        if (_labelPending is { } pending && pending.Tile.IsMouseOver && !_dragging && !HasPreview(pending.Tile))
            ShowLabel(pending.Tile, pending.Name);
        _labelPending = null;
    }

    internal void ShowLabel(DockTile tile, string name)
    {
        _labelText.Text = name;
        _label.Visibility = Visibility.Visible;
        _labelTile = tile;
        PlaceLabel();
    }

    /// <summary>Keeps the name 10 off the icon's grown edge, centered on it, as the icons ease.</summary>
    private void PlaceLabel()
    {
        if (_labelTile is not { } tile || _label.Visibility != Visibility.Visible || PresentationSource.FromVisual(tile) is null)
            return;
        _label.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        var size = _label.DesiredSize;
        var art = tile.Art;
        switch (Edge)
        {
            case DockEdge.Left:
            {
                var at = art.TranslatePoint(new Point(art.ActualWidth, art.ActualHeight / 2), _overlay);
                MoveLabel(at.X + 10, at.Y - size.Height / 2);
                break;
            }
            case DockEdge.Right:
            {
                var at = art.TranslatePoint(new Point(0, art.ActualHeight / 2), _overlay);
                MoveLabel(at.X - size.Width - 10, at.Y - size.Height / 2);
                break;
            }
            default:
            {
                var at = art.TranslatePoint(new Point(art.ActualWidth / 2, 0), _overlay);
                MoveLabel(at.X - size.Width / 2, at.Y - size.Height - 10);
                break;
            }
        }
    }

    /// <summary>
    /// The name follows its icon by fractions of a pixel while the icon moves, and sits on whole pixels once it's still,
    /// so its text is sharp at rest.
    /// </summary>
    private void MoveLabel(double left, double top)
    {
        double pixels = Pixels;
        double x = Math.Round(left * pixels) / pixels, y = Math.Round(top * pixels) / pixels;
        Canvas.SetLeft(_label, x);
        Canvas.SetTop(_label, y);
        _labelGlide.X = _still ? 0 : left - x;
        _labelGlide.Y = _still ? 0 : top - y;
    }

    internal void HideLabel()
    {
        _labelDelay?.Stop();
        _labelPending = null;
        if (_label.Visibility == Visibility.Visible)
            _labelHiddenAt = DateTime.UtcNow;
        _label.Visibility = Visibility.Collapsed;
        _labelTile = null;
    }

    // ----- Status: what a drop or action did, and Undo for a removed pin -----

    /// <summary>A one- or two-word status over the dock for 5 seconds, with Undo when <paramref name="undo"/> is given.</summary>
    internal void ShowStatus(string text, Action? undo = null)
    {
        _statusText.Text = text;
        _undo = undo;
        _statusUndo.Visibility = undo is null ? Visibility.Collapsed : Visibility.Visible;
        _status.Padding = undo is null ? new Thickness(10, 3, 10, 4) : new Thickness(10, 3, 4, 3);
        _status.Visibility = Visibility.Visible;
        _statusTimer ??= new DispatcherTimer(TimeSpan.FromSeconds(5), DispatcherPriority.Normal, (_, _) => HideStatus(), Dispatcher);
        _statusTimer.Stop();
        _statusTimer.Start();
        if (!_shown)
            SetShown(true, animate: true);
    }

    private void HideStatus()
    {
        _statusTimer?.Stop();
        _status.Visibility = Visibility.Collapsed;
        _undo = null;
    }

    private bool? _binFull;

    /// <summary>Redraws the Recycle Bin's icon when it fills or empties (read every 5 seconds and after the dock's own drops).</summary>
    internal void CheckBin()
    {
        var full = DockController.RecycleBinFull();
        if (full is null || full == _binFull)
            return;
        bool first = _binFull is null;
        _binFull = full;
        if (!first && _tiles.FirstOrDefault(t => t.IsBin) is { } bin)
            bin.ReloadIcon();
    }

    /// <summary>
    /// Follows Windows' Transparency effects switch while the dock runs (read every 5 seconds): the blur comes and goes
    /// with it, and the shelf's tint with the blur.
    /// </summary>
    private void FollowTransparency()
    {
        bool wanted = DockBackdrop.TransparencyOn();
        if (wanted == _transparency)
            return; // acts on the switch changing, so a blur Windows refused isn't asked for again every time
        _transparency = wanted;
        if (wanted == (_backdrop is not null))
            return;
        if (wanted)
            _backdrop = DockBackdrop.Create(ThemeManager.IsLight);
        else
        {
            _backdrop?.Dispose();
            _backdrop = null;
        }
        ApplyTheme();
        SyncBackdrop();
    }

    // ----- Empty Recycle Bin: the question, Cancel and Empty -----

    internal void ConfirmEmptyRecycleBin()
    {
        if (_tiles.FirstOrDefault(t => t.IsBin) is not { } bin)
            return;
        var placement = Edge switch { DockEdge.Left => PlacementMode.Right, DockEdge.Right => PlacementMode.Left, _ => PlacementMode.Top };
        BarQuestion.Ask(bin, placement, "Empty Recycle Bin?", "Empty", _dock.EmptyRecycleBin);
    }

    // ----- Clicks, menus and drags -----

    internal void Pressed(DockTile tile, MouseButtonEventArgs e)
    {
        _pressed = tile;
        _pressAt = e.GetPosition(_root);
        tile.CaptureMouse();
        tile.SetPressed(true);
        ClosePreview();
    }

    internal void Moved(DockTile tile, MouseEventArgs e)
    {
        if (_pressed != tile || e.LeftButton != MouseButtonState.Pressed)
            return;
        var at = e.GetPosition(_root);
        if (!_dragging && (at - _pressAt).Length < 4)
            return;
        if (tile.App is null || DockFinder.IsBundled(tile.Key) || DockApps.IsRecent(tile.App))
            return; // Start, Finder, Notes, recent apps, stacks and the Recycle Bin stay put
        if (!_dragging)
        {
            // The icons settle at rest for the drag, so the gaps it opens are one slot wide. The pressed icon has just
            // shrunk and moved under the pointer: it's picked up where the pointer holds it now, or by its nearest edge
            // when the pointer is no longer on it, so the icon stays under the pointer for the whole drag.
            StopFrames();
            Rest();
            _root.UpdateLayout();
            _dragging = true;
            HideLabel();
            ClosePreview();
            var art = tile.Art;
            _dragOrigin = art.TranslatePoint(new Point(art.ActualWidth / 2, art.ActualHeight / 2), _root);
            double half = DockLayout.Icon / 2 * _fit;
            var grip = at - _dragOrigin;
            _grip = new Vector(Math.Clamp(grip.X, -half, half), Math.Clamp(grip.Y, -half, half));
        }
        var delta = (at - _grip - _dragOrigin) / _fit; // in the shelf's own units, which a crowded shelf scales down
        bool away = Away(at);
        tile.Lift(Horizontal ? new Vector(delta.X, Math.Min(0, delta.Y)) : new Vector(Edge == DockEdge.Left ? Math.Max(0, delta.X) : Math.Min(0, delta.X), delta.Y), away);
        OpenGap(tile, away ? null : Landing(tile, at));
        // Far enough off to come off the dock: it says so over the icon.
        if (away && tile.App is { Pinned: true })
            ShowLabel(tile, "Remove");
        else
            HideLabel();
    }

    /// <summary>
    /// The place in the row of apps a dragged app would land in (an index for DockController.Place): any app, pinned or
    /// only running, anywhere among the apps.
    /// </summary>
    /// <remarks>
    /// Measured from the middle of the icon as it's drawn, not from the pointer, against the places the apps hold in the
    /// row, not where the drag has moved them aside to: measuring the moved tiles made the answer chase its own animation.
    /// It lands in the place its middle is over, so it gives way to a neighbor half a place in, the same both ways.
    /// </remarks>
    private int? Landing(DockTile dragged, Point at)
    {
        var apps = AppTiles();
        if (apps.Count == 0)
            return null;
        double pitch = (DockLayout.Icon + DockLayout.Gap) * _fit;
        return DockApps.SlotAt(Along(at - _grip), RestCenter(apps[0]), pitch, apps.Count);
    }

    /// <summary>The apps' tiles in the row's order: every tile between Start and the divider.</summary>
    private List<DockTile> AppTiles() => _tiles.Where(t => t.App is { } app && !DockFinder.IsBundled(t.Key) && !DockApps.IsRecent(app)).ToList();

    /// <summary>The middle of the tile's own place in the row, along the shelf: where it rests, not where a drag has shifted it.</summary>
    private double RestCenter(DockTile tile)
    {
        var offset = VisualTreeHelper.GetOffset(tile);
        return Along(_row.TranslatePoint(new Point(offset.X + tile.ActualWidth / 2, offset.Y + tile.ActualHeight / 2), _root));
    }

    private double Along(Point p) => Horizontal ? p.X : p.Y;

    /// <summary>Moves the tiles between the dragged one and where it would land by one slot, opening its place there.</summary>
    private void OpenGap(DockTile dragged, int? landing)
    {
        int from = _tiles.IndexOf(dragged);
        // Tiles' places once it lands: Start, then the pins with it at its index.
        int to = landing is { } index ? 1 + index : from;
        double slot = DockLayout.Icon + DockLayout.Gap;
        for (int i = 0; i < _tiles.Count; i++)
        {
            var tile = _tiles[i];
            if (tile == dragged)
                continue;
            double move = to > from && i > from && i <= to ? -slot : to < from && i >= to && i < from ? slot : 0;
            tile.Shift(Horizontal ? new Vector(move, 0) : new Vector(0, move));
        }
    }

    /// <summary>Dragged this far from the shelf, a pin comes off it when let go.</summary>
    private bool Away(Point at)
    {
        var shelf = new Rect(_shelf.TranslatePoint(new Point(), _root), _shelf.RenderSize);
        double distance = Edge switch
        {
            DockEdge.Left => at.X - shelf.Right,
            DockEdge.Right => shelf.Left - at.X,
            _ => shelf.Top - at.Y,
        };
        return distance > 80;
    }

    internal void Released(DockTile tile, MouseButtonEventArgs e)
    {
        if (_pressed != tile)
            return;
        _pressed = null;
        tile.ReleaseMouseCapture();
        tile.SetPressed(false);
        if (!_dragging)
        {
            tile.Click();
            return;
        }
        var at = e.GetPosition(_root);
        int? landing = Away(at) ? null : Landing(tile, at);
        _dragging = false;
        tile.Lift(default, false);
        foreach (var other in _tiles)
            other.Unshift();
        if (tile.App is { } app)
        {
            if (Away(at))
            {
                if (app.Pinned)
                    _dock.Unpin(app.Launch, offerUndo: true);
            }
            // Let go where it started, nothing changes: a nudge doesn't keep an app that's only running.
            else if (landing is { } index && index != AppTiles().IndexOf(tile))
                _dock.Place(app, index);
        }
        _dock.SettingsChanged();
    }

    /// <summary>
    /// The pressed icon lost the mouse without a release (another app came forward mid-drag): the drag is dropped where it
    /// started, so the dock isn't left waiting for a release that never comes.
    /// </summary>
    internal void CaptureLost(DockTile tile)
    {
        if (_pressed != tile)
            return;
        _pressed = null;
        if (!_dragging)
            return;
        _dragging = false;
        tile.Lift(default, false);
        foreach (var other in _tiles)
            other.Unshift();
        HideLabel();
        _dock.SettingsChanged();
    }

    /// <summary>Past the divider before the stacks: where a dropped folder becomes a stack.</summary>
    private bool RightSide(Point at) =>
        _tiles.LastOrDefault(t => t.IsDivider && t.Key == "|") is { } divider
        && Along(at) > Along(divider.TranslatePoint(new Point(divider.ActualWidth / 2, divider.ActualHeight / 2), _root));

    /// <summary>Where among the pins a program dropped from Explorer at <paramref name="at"/> goes.</summary>
    private int PinIndexAt(Point at)
    {
        var centers = _tiles.Where(t => t.App is { Pinned: true }).Select(t => Along(t.TranslatePoint(new Point(t.ActualWidth / 2, t.ActualHeight / 2), _root))).ToArray();
        return DockApps.InsertIndex(centers, -1, Along(at));
    }

    internal void OpenMenu(DockTile tile, IReadOnlyList<BarMenuItem> items)
    {
        CloseStack();
        ClosePreview();
        HideLabel();
        _previewDelay?.Stop();
        if (_menu is { IsOpen: true } replaced)
        {
            _menu = null; // replaced, not closed: the keyboard stays held for the new one
            replaced.IsOpen = false;
        }
        var placement = Edge switch { DockEdge.Left => PlacementMode.Right, DockEdge.Right => PlacementMode.Left, _ => PlacementMode.Top };
        // Above the icon as it is now, grown or not, 8 clear of it; the icons stay as they are while it's open, so it isn't
        // left hanging over a gap. (The menu's own card sits 16 inside its bottom edge, for its shadow.) The menu holds the
        // keyboard while it's open (BarMenu), so it closes on Esc or a click elsewhere.
        double above = (DockLayout.Slot - (DockLayout.Padding - DockLayout.Edge) - tile.Size - 8) * _fit + 16;
        _holdMagnify = true;
        ContextMenu? opened = null;
        void Closed()
        {
            if (opened is not null && _menu != opened)
                return;
            _menu = null;
            _holdMagnify = false;
            // The pointer may be anywhere by now: the icons rest unless it's still on the dock.
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => { if (!_root.IsMouseOver && !_dragging && !_holdMagnify) Magnify(null); });
        }
        opened = BarMenu.Open(tile, items, placement, horizontalOffset: Horizontal ? -12 : 0, verticalOffset: Horizontal ? above : -16, closed: Closed);
        if (opened.IsOpen)
            _menu = opened;
    }

    internal DockController Controller => _dock;

    // ----- Previews of an app's windows -----

    internal void Hovered(DockTile tile, bool over)
    {
        _previewDelay?.Stop();
        if (!over)
            return;
        if (tile.App is not { Windows.Count: > 1 } || _dragging || _menu is { IsOpen: true })
            return;
        _previewDelay = new DispatcherTimer(TimeSpan.FromMilliseconds(450), DispatcherPriority.Normal, (_, _) =>
        {
            _previewDelay?.Stop();
            if (tile.IsMouseOver && tile.App is { } app)
                OpenPreview(tile, app);
        }, Dispatcher);
        _previewDelay.Start();
    }

    private void OpenPreview(DockTile tile, DockApp app)
    {
        ClosePreview();
        HideLabel();
        // Hung off the icon's edge at its largest, so the previews never cover it while it's magnified.
        double grown = _dock.Settings.Magnify ? Math.Max(0, _dock.Settings.MagnifiedSize - (DockLayout.Shelf - DockLayout.Padding)) : 0;
        var anchor = tile.PointToScreen(new Point(tile.ActualWidth / 2, -grown));
        if (Edge != DockEdge.Bottom)
            anchor = tile.PointToScreen(new Point(Edge == DockEdge.Left ? tile.ActualWidth + grown : -grown, tile.ActualHeight / 2));
        var preview = new DockPreview(app, anchor, Edge, _scale, ThemeManager.IsLight, window => { ClosePreview(); _dock.Activate(window); });
        // It closes itself when the pointer leaves it: forgotten here too, or the icon keeps its name hidden and an
        // auto-hiding dock stays up.
        preview.Closed += (_, _) =>
        {
            if (_preview != preview)
                return;
            _preview = null;
            _previewTile = null;
        };
        _preview = preview;
        _previewTile = tile;
        preview.Show();
    }

    private void ClosePreview()
    {
        var preview = _preview;
        _preview = null;
        _previewTile = null;
        preview?.Close();
    }

    // ----- Stacks -----

    private StackWindow? _stack;
    private string? _stackKey, _stackClosedKey;
    private DateTime _stackClosedAt;

    private readonly StackRequest _request = new();

    /// <summary>Opens the tile's stack over it, or closes it when it's the one open (a press on its tile closes it first).</summary>
    internal async void OpenStack(DockTile tile)
    {
        if (tile.Stack is not { } stack)
            return;
        // The press that reached the tile already closed its open stack: a second press closes, it doesn't reopen.
        if (_stackClosedKey == tile.Key && DateTime.UtcNow - _stackClosedAt < TimeSpan.FromMilliseconds(400))
            return;
        bool same = _stackKey == tile.Key;
        CloseStack();
        if (same)
            return;
        ClosePreview();
        HideLabel();
        _stackKey = tile.Key;
        // The folder is read off the UI thread (a large Downloads or a slow share). Meanwhile the keyboard is held as for a
        // menu, so Esc or another app coming forward drops the read, and so does a press anywhere off the dock.
        var holder = new object();
        MenuFocus.Shared.Hold(holder, Native.Cursor(), () => Dispatcher.BeginInvoke(DismissPending));
        var watch = WatchPending();
        string key = tile.Key;
        await _request.RunAsync(
            () => Task.Run(() => DockStacks.Read(stack.Folder, stack.Sort)),
            entries => IsVisible && PresentationSource.FromVisual(tile) is not null && ShowStack(tile, stack, entries),
            cleanup: () =>
            {
                // Its own watch and hold, at once on a dismissal; the open stack then holds the keyboard itself.
                watch.Stop();
                MenuFocus.Shared.Release(holder);
                if (_stack is null && _stackKey == key)
                    _stackKey = null;
            });
    }

    private bool ShowStack(DockTile tile, DockStack stack, IReadOnlyList<DockStacks.Entry> entries)
    {
        var card = new StackCard(stack, entries, PreviewPalette.For(ThemeManager.IsLight), Controller.OpenFolderLabel,
            (entry, pixels) => Controller.Pictures.Cached(entry.Path, entry.Modified, entry.Size, pixels), _scale);
        double grown = _dock.Settings.Magnify ? Math.Max(0, _dock.Settings.MagnifiedSize - (DockLayout.Shelf - DockLayout.Padding)) : 0;
        var anchor = Edge switch
        {
            DockEdge.Left => tile.PointToScreen(new Point(tile.ActualWidth + grown, tile.ActualHeight / 2)),
            DockEdge.Right => tile.PointToScreen(new Point(-grown, tile.ActualHeight / 2)),
            _ => tile.PointToScreen(new Point(tile.ActualWidth / 2, -grown)),
        };
        string folder = stack.Folder;
        var window = new StackWindow(card, anchor, Edge, _scale, Controller.Pictures, Controller.Open, () => Controller.OpenFolder(folder));
        window.Closed += (_, _) =>
        {
            if (_stack != window)
                return;
            _stack = null;
            _stackClosedKey = _stackKey;
            _stackClosedAt = DateTime.UtcNow;
            _stackKey = null;
            tile.RefreshStack();
        };
        _stack = window;
        _stackKey = tile.Key;
        window.Show();
        return true;
    }

    private void DismissPending()
    {
        if (!_request.Pending)
            return;
        _request.Dismiss();
        _stackKey = null;
    }

    /// <summary>While a stack's folder is read, a press off the dock dismisses it, as a press off the open stack would.</summary>
    private DispatcherTimer WatchPending()
    {
        bool before = Pressing();
        var watch = new DispatcherTimer(TimeSpan.FromMilliseconds(40), DispatcherPriority.Input, (_, _) =>
        {
            bool now = Pressing();
            if (now && !before && !_root.IsMouseOver)
                DismissPending();
            before = now;
        }, Dispatcher);
        watch.Start();
        return watch;
    }

    private static bool Pressing() => (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;

    private void CloseStack()
    {
        _request.Dismiss(); // a read still under way is dropped
        var open = _stack;
        _stack = null;
        _stackKey = null;
        open?.Close();
    }

    // ----- Drops from Explorer -----

    internal static IReadOnlyList<string>? Files(DragEventArgs e) =>
        e.Data.GetDataPresent(DataFormats.FileDrop) && e.Data.GetData(DataFormats.FileDrop) is string[] { Length: > 0 } files ? files : null;

    private static bool IsProgram(string path) =>
        path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);

    /// <summary>Programs and shortcuts dropped between the icons are pinned there.</summary>
    private void OnShelfDrop(object sender, DragEventArgs e)
    {
        if (e.Handled || Files(e) is not { } files)
            return;
        // Folders dropped right of the divider become stacks.
        if (RightSide(e.GetPosition(_root)) && _dock.AddStacks(files))
        {
            e.Handled = true;
            return;
        }
        if (!files.All(IsProgram))
            return;
        e.Handled = true;
        int at = PinIndexAt(e.GetPosition(_root));
        foreach (var file in files)
            _dock.Pin(file, at++);
    }

    // ----- Hiding -----

    /// <summary>
    /// Every 100 ms: auto-hide shows the dock when the pointer reaches its edge and hides it 600 ms after it leaves; "When a
    /// window touches it" hides it while the window in front overlaps it; a fullscreen app on the main display hides it.
    /// </summary>
    private void Watch()
    {
        if (_hwnd == 0)
            return;
        if (_tick % 50 == 0)
        {
            CheckBin();
            FollowTransparency();
        }
        if (_tick % 10 == 0 && _backdrop is not null)
            _backdrop.Restack(_hwnd); // another topmost window may have come between them
        if (++_tick % 5 == 0)
        {
            nint front = Native.GetForegroundWindow();
            bool fullscreen = FullscreenCheck.IsFullscreen(front) && Native.MonitorFromWindow(front, Native.MonitorDefaultToNearest) == DockController.MainDisplay
                && !Overlay(front);
            // A fullscreen window hides the dock only once it's stayed a second, so a moment's overlay doesn't flash it away.
            _fullscreenSeen = fullscreen ? _fullscreenSeen + 1 : 0;
            if (fullscreen && !_fullscreen && _fullscreenSeen < 2)
                fullscreen = false;
            if (fullscreen != _fullscreen)
            {
                _fullscreen = fullscreen;
                Visibility = fullscreen ? Visibility.Hidden : Visibility.Visible;
                SyncBackdrop();
            }
        }
        var hide = _dock.Settings.DockHide;
        if (hide == DockHiding.AlwaysShown || _fullscreen)
            return;
        bool busy = _dragging || _menu is { IsOpen: true } || _preview is not null || BarQuestion.IsOpen || _status.IsVisible || IsMouseOver;
        if (!_shown)
        {
            // The pointer rests at the edge a moment first, so reaching for a scrollbar or a window's edge doesn't show it.
            if (!PointerAtEdge())
                _edgeSince = DateTime.MaxValue;
            else if (_edgeSince == DateTime.MaxValue)
                _edgeSince = DateTime.UtcNow;
            else if (DateTime.UtcNow - _edgeSince >= TimeSpan.FromMilliseconds(150))
            {
                _edgeSince = DateTime.MaxValue;
                SetShown(true, animate: true);
            }
            return;
        }
        if (busy)
            return;
        bool leave = hide == DockHiding.AutoHide
            ? DateTime.UtcNow - _leftAt > TimeSpan.FromMilliseconds(600) && !PointerNear()
            : FrontTouches() && !PointerNear();
        if (leave)
            SetShown(false, animate: true);
    }

    private int _fullscreenSeen;

    /// <summary>
    /// A screenshot overlay rather than a fullscreen app: Chippi's own capture, the Snipping Tool's or Windows' screen clip.
    /// It covers the screen with a picture of it, the dock included, so hiding the dock only makes it blink.
    /// </summary>
    private static bool Overlay(nint window)
    {
        Native.GetWindowThreadProcessId(window, out uint pid);
        if (pid == (uint)Environment.ProcessId)
            return true;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById((int)pid);
            return process.ProcessName is "SnippingTool" or "ScreenClippingHost" or "ScreenSketch";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    private bool PointerAtEdge()
    {
        var p = Native.Cursor();
        if (!_monitor.Contains(new Point(Math.Clamp(p.X, _monitor.Left, _monitor.Right - 1), Math.Clamp(p.Y, _monitor.Top, _monitor.Bottom - 1))) || !_monitor.Contains(p))
            return false;
        double reach = 2 * _scale;
        return Edge switch
        {
            DockEdge.Left => p.X <= _monitor.Left + reach,
            DockEdge.Right => p.X >= _monitor.Right - 1 - reach,
            _ => p.Y >= _monitor.Bottom - 1 - reach,
        };
    }

    private bool PointerNear()
    {
        if (_hwnd == 0 || PresentationSource.FromVisual(_shelf) is null)
            return false;
        var p = _shelf.PointFromScreen(Native.Cursor());
        return new Rect(-12, -40, _shelf.ActualWidth + 24, _shelf.ActualHeight + 60).Contains(p);
    }

    /// <summary>Whether the window in front overlaps the shelf's place.</summary>
    private bool FrontTouches()
    {
        nint front = Native.GetForegroundWindow();
        if (front == 0 || front == _hwnd || Native.IsIconic(front) || !Native.GetWindowRect(front, out var rect) || PresentationSource.FromVisual(_shelf) is null)
            return false;
        if (Native.ClassOf(front) is "Progman" or "WorkerW")
            return false;
        var topLeft = _shelf.PointToScreen(new Point(-_slide.X, -_slide.Y));
        var shelf = new Rect(topLeft, new Size(_shelf.ActualWidth * _scale, _shelf.ActualHeight * _scale));
        return shelf.IntersectsWith(rect.ToWpf());
    }

    private void SetShown(bool shown, bool animate)
    {
        _shown = shown;
        double away = DockLayout.Reserved + 16;
        var (x, y) = shown ? (0.0, 0.0) : Edge switch { DockEdge.Left => (-away, 0.0), DockEdge.Right => (away, 0.0), _ => (0.0, away) };
        var duration = TimeSpan.FromMilliseconds(animate && !Motion.IsReduced ? 200 : 0);
        var ease = new CubicEase { EasingMode = shown ? EasingMode.EaseOut : EasingMode.EaseIn };
        _slide.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(x, duration) { EasingFunction = ease });
        _slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(y, duration) { EasingFunction = ease });
        if (!shown)
        {
            HideLabel();
            ClosePreview();
        }
        _slideUntil = DateTime.UtcNow + duration + TimeSpan.FromMilliseconds(34);
        if (duration > TimeSpan.Zero)
            StartFrames(); // the blur follows the shelf as it slides
        else
            SyncBackdrop();
    }

    internal void PreviewLeft()
    {
        // The pointer left both the icon and the preview: it closes.
        Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            if (_preview is { IsMouseOver: false } && _previewTile is { IsMouseOver: false })
                ClosePreview();
        });
    }

    internal bool HasPreview(DockTile tile) => _previewTile == tile;
}
