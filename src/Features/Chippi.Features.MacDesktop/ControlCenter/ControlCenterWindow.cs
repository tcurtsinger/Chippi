// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Actions;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>Control Center as the bar opens and closes it: the window, or a stand-in in the tests, which never show one.</summary>
internal interface ICcSurface
{
    bool IsOpen { get; }
    nint Monitor { get; }
    CcModel Model { get; }
    event Action? Shut;
    event Action? Edit;
    Task OpenAsync(nint monitor);

    /// <summary>Builds and fills the panel without showing it, so the first press doesn't pay for it.</summary>
    Task WarmAsync();
    void Hide(bool giveBack);
    void Close();
}

/// <summary>
/// Control Center on a screen: the panel under the right end of the pressed bar, and its list beside it, on Windows'
/// acrylic (the dock's backdrop) or a solid tint. It unrolls down over 280 ms, at once with reduced motion. It takes the
/// keyboard, so Esc and the arrow keys work, and closes on Esc, a press outside or another app coming forward; the app
/// that was in front gets the keyboard back. Shows a window, so it's checked only in the Sandbox or an away session.
/// </summary>
internal sealed class ControlCenterWindow : Window, ICcSurface
{
    public const double UnrollMs = 280;

    private readonly CcModel _model;
    private readonly Func<Point, bool> _keeps;
    private readonly Canvas _canvas = new();
    private readonly ControlCenterView _panel;
    private readonly CcListView _list;
    private readonly uint _self = (uint)Environment.ProcessId;
    private DockBackdrop? _panelGlass, _listGlass;
    private nint _hwnd, _before;
    private Rect _work, _panelRect, _listRect, _windowRect;
    private double _scale = 1;
    private DispatcherTimer? _watch;
    private Stopwatch? _unroll;
    private bool _pressed;
    private readonly CcOpening _opening = new();

    /// <summary>It closed: the bar's Controls icon goes dark.</summary>
    public event Action? Shut;

    /// <summary>Edit was pressed.</summary>
    public event Action? Edit;

    /// <param name="keeps">Whether a press at a physical point is on the bar's Controls icon or the island: those presses are the bar's to answer.</param>
    public ControlCenterWindow(CcModel model, Func<Point, bool> keeps)
    {
        _model = model;
        _keeps = keeps;
        Title = "Control Center";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        var palette = Palette();
        _panel = new ControlCenterView(model, palette);
        _list = new CcListView(model, palette) { Visibility = Visibility.Collapsed };
        _canvas.Children.Add(_list);
        _canvas.Children.Add(_panel);
        Content = _canvas;
        _panel.ListRequested += id => _ = OpenListAsync(id);
        _panel.EditRequested += () =>
        {
            Hide(giveBack: false);
            Edit?.Invoke();
        };
        _panel.Done += () => Hide(giveBack: false);
        _list.Done += () => Hide(giveBack: false);
        _list.Changed += () => _ = _panel.RefreshAsync();
        SourceInitialized += (_, _) =>
        {
            _hwnd = new WindowInteropHelper(this).Handle;
            long ex = Native.GetWindowLongPtr(_hwnd, Native.GwlExStyle);
            Native.SetWindowLongPtr(_hwnd, Native.GwlExStyle, (nint)((ex | Native.WsExToolWindow) & ~Native.WsExAppWindow));
        };
        Deactivated += (_, _) =>
        {
            Native.GetWindowThreadProcessId(Native.GetForegroundWindow(), out uint owner);
            if (owner != _self)
                Hide(giveBack: false);
        };
        PreviewKeyDown += OnKey;
        ThemeManager.ThemeChanged += OnTheme;
        Closed += (_, _) =>
        {
            ThemeManager.ThemeChanged -= OnTheme;
            _panelGlass?.Dispose();
            _listGlass?.Dispose();
        };
    }

    public bool IsOpen => _opening.IsOpen;

    public CcModel Model => _model;

    /// <summary>The display it's open on (its HMONITOR), or 0.</summary>
    public nint Monitor { get; private set; }

    private static CcPalette Palette(bool blurred = true) => new(ThemeManager.IsLight, blurred);

    private void OnTheme(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        bool blurred = _panelGlass?.SetTint(ThemeManager.IsLight) == true;
        _listGlass?.SetTint(ThemeManager.IsLight);
        var palette = Palette(blurred);
        _panel.SetPalette(palette);
        _list.SetPalette(palette);
    });

    public async Task WarmAsync()
    {
        var timer = Stopwatch.StartNew();
        new WindowInteropHelper(this).EnsureHandle(); // the window's handle too, hidden
        await _panel.RefreshAsync();
        _panel.Measure(new Size(CcPlacement.Width, double.PositiveInfinity));
        _panel.Arrange(new Rect(_panel.DesiredSize));
        Log.Info($"Control Center: built in {timer.Elapsed.TotalMilliseconds:0} ms");
    }

    /// <summary>Opens on <paramref name="monitor"/>'s display, already filled; the time it took to fill and lay out is logged.</summary>
    public async Task OpenAsync(nint monitor)
    {
        var timer = Stopwatch.StartNew();
        if (Native.Area(monitor) is not { } area)
            return;
        (Monitor, _work, _scale) = (monitor, area.Work, area.Scale);
        // The warmed panel shows at once and Windows is read again behind it; a dismissal meanwhile ends this open.
        await _opening.OpenAsync(_panel.Tiles.Count > 0, _panel.RefreshAsync, () =>
        {
            ShowNow();
            Log.Info($"Control Center: opened in {timer.Elapsed.TotalMilliseconds:0} ms");
        }, Relayout);
    }

    private void ShowNow()
    {
        _before = Native.GetForegroundWindow();
        _panelGlass ??= DockBackdrop.Create(ThemeManager.IsLight);
        _listGlass ??= _panelGlass is null ? null : DockBackdrop.Create(ThemeManager.IsLight);
        var palette = Palette(_panelGlass is not null);
        _panel.SetPalette(palette);
        _list.SetPalette(palette);
        // The first frame is the unroll's (rolled up, or whole with reduced motion), set while hidden, with the glass placed but hidden and
        // shown with the window (Travis, 2026-12-04: it flashed whole before it unrolled).
        new WindowInteropHelper(this).EnsureHandle();
        PrepareFirstFrame();
        Show();
        _panelGlass?.Reveal();
        if (_hwnd != 0 && ForegroundRight.Take(_hwnd))
            Activate();
        Keyboard.Focus(_panel);
        StartWatch();
        Unroll();
    }

    /// <summary>
    /// The first frame, before the window shows: the panel measured and placed with its list closed, rolled up (whole with reduced motion), its glass
    /// placed but hidden.
    /// </summary>
    internal void PrepareFirstFrame(bool? reduced = null)
    {
        _list.Visibility = Visibility.Collapsed;
        MeasurePanel();
        Place();
        Reveal(reduced ?? Motion.IsReduced ? 1 : 0, showGlass: false);
    }

    /// <summary>The display's work area (physical pixels) and scale the next open lays out for (tests; an open sets them from its display).</summary>
    internal void UseArea(Rect work, double scale) => (_work, _scale) = (work, scale);

    /// <summary>The panel's clip now (tests: the first frame before it shows); null when the whole panel shows.</summary>
    internal Geometry? PanelClip => _panel.Clip;

    private void MeasurePanel()
    {
        _panel.Measure(new Size(CcPlacement.Width, double.PositiveInfinity));
        _panelRect = CcPlacement.Panel(_work, _scale, _panel.DesiredSize.Height);
        _listRect = CcPlacement.List(_panelRect, _work, _scale, _work.Height / _scale);
    }

    /// <summary>The read behind the open came in: the panel may have changed height (a tile came or went).</summary>
    private void Relayout()
    {
        double before = _panelRect.Height;
        MeasurePanel();
        if (Math.Abs(_panelRect.Height - before) < 0.5)
            return;
        Place();
        if (_unroll is null || _unroll.Elapsed.TotalMilliseconds >= UnrollMs || Motion.IsReduced)
            Reveal(1);
    }

    /// <summary>The window covers the panel and the room for its list; each sits on the canvas at its place.</summary>
    private void Place()
    {
        _windowRect = Rect.Union(_panelRect, _listRect);
        Left = _windowRect.Left / _scale;
        Top = _windowRect.Top / _scale;
        Width = _windowRect.Width / _scale;
        Height = _windowRect.Height / _scale;
        Canvas.SetLeft(_panel, (_panelRect.Left - _windowRect.Left) / _scale);
        Canvas.SetTop(_panel, 0);
        Canvas.SetLeft(_list, (_listRect.Left - _windowRect.Left) / _scale);
        Canvas.SetTop(_list, 0);
        _list.MaxHeight = _listRect.Height / _scale;
    }

    /// <summary>Unrolls down: the panel's clip and its glass grow together each frame; at once with reduced motion.</summary>
    private void Unroll()
    {
        if (Motion.IsReduced)
        {
            Reveal(1);
            return;
        }
        Reveal(0);
        _unroll = Stopwatch.StartNew();
        CompositionTarget.Rendering -= OnFrame;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        double t = Math.Min(1, (_unroll?.Elapsed.TotalMilliseconds ?? UnrollMs) / UnrollMs);
        Reveal(1 - Math.Pow(1 - t, 3));
        if (t >= 1)
            CompositionTarget.Rendering -= OnFrame;
    }

    private void Reveal(double shown, bool showGlass = true)
    {
        double height = _panelRect.Height / _scale;
        _panel.Clip = shown >= 1 ? null : new RectangleGeometry(new Rect(0, 0, CcPlacement.Width, Math.Max(0.5, height * shown)), 20, 20);
        _panelGlass?.Place(_hwnd, new Rect(_panelRect.Left, _panelRect.Top, _panelRect.Width, Math.Max(2, _panelRect.Height * shown)), 20 * _scale, showGlass);
    }

    private async Task OpenListAsync(string id)
    {
        if (_list.Visibility == Visibility.Visible && _list.Showing == id)
        {
            CloseList();
            return;
        }
        var timer = Stopwatch.StartNew();
        _list.Visibility = Visibility.Visible;
        var filling = _list.ShowAsync(id);
        await Task.WhenAny(filling, Task.Delay(1)); // the first fill (what Windows knows now) is synchronous for the fakes and fast for Windows
        PlaceList();
        _list.FocusFirst();
        Log.Info($"Control Center: {id} list in {timer.Elapsed.TotalMilliseconds:0} ms");
        _list.SizeChanged -= OnListSize;
        _list.SizeChanged += OnListSize;
        await filling;
    }

    private void OnListSize(object sender, SizeChangedEventArgs e) => PlaceList();

    private void PlaceList()
    {
        if (_list.Visibility != Visibility.Visible || !IsOpen)
            return;
        _list.UpdateLayout();
        double height = Math.Min(_list.ActualHeight * _scale, _listRect.Height);
        _listGlass?.Place(_hwnd, new Rect(_listRect.Left, _listRect.Top, _listRect.Width, height), 16 * _scale);
    }

    private void CloseList()
    {
        _list.Visibility = Visibility.Collapsed;
        _listGlass?.Hide();
        _panel.Focus();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (_list.Visibility == Visibility.Visible)
                CloseList();
            else
                Hide(giveBack: true);
            e.Handled = true;
            return;
        }
        if (!_list.IsKeyboardFocusWithin)
            _panel.OnKey(sender, e);
    }

    /// <summary>A press outside (the desktop, another app, the dock) closes it; the bar's Controls icon and the island are the bar's.</summary>
    private void StartWatch()
    {
        _pressed = Pressing();
        _watch?.Stop();
        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, (_, _) =>
        {
            bool pressing = Pressing();
            if (pressing && !_pressed && IsOpen)
            {
                var at = Native.Cursor();
                bool inside = Contains(_panelRect, at) || (_list.Visibility == Visibility.Visible && Contains(_listRect with { Height = _list.ActualHeight * _scale }, at));
                if (!inside && !_keeps(at))
                    Hide(giveBack: false);
            }
            _pressed = pressing;
        }, Dispatcher);
        _watch.Start();
    }

    private static bool Contains(Rect rect, Point at) => rect.Contains(at);

    private static bool Pressing() => (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;

    /// <summary>
    /// Closes. With <paramref name="giveBack"/> (Esc, the Controls icon), the app that was in front gets the keyboard back while
    /// this still holds it; not after a press elsewhere, which has given it to what was pressed.
    /// </summary>
    public void Hide(bool giveBack)
    {
        if (!_opening.Close())
            return;
        _watch?.Stop();
        CompositionTarget.Rendering -= OnFrame;
        _list.Visibility = Visibility.Collapsed;
        _panelGlass?.Hide();
        _listGlass?.Hide();
        nint before = _before;
        _before = 0;
        if (giveBack && before != 0 && before != _hwnd && Native.IsWindow(before) && Native.IsWindowVisible(before) && !Native.IsIconic(before)
            && Native.GetForegroundWindow() == _hwnd)
            ForegroundRight.Take(before);
        base.Hide();
        // The hidden window keeps its last frame and Windows would show it again on the next open: cleared.
        Chippi.UI.Controls.RetainedFrame.Clear(_hwnd);
        Shut?.Invoke();
    }
}
