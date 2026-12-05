// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Windows;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Features.MacDesktop.ControlCenter;
using Chippi.Features.MacDesktop.Dock;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.Features.MacDesktop.Shell;
using Chippi.UI.Actions;
using Chippi.UI.Controls;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.NotificationCenter;

/// <summary>Notification Center as the bar opens and closes it: the window, or a stand-in in the tests, which never show one.</summary>
internal interface INcSurface
{
    bool IsOpen { get; }
    nint Monitor { get; }
    NcView View { get; }
    event Action? Shut;
    void Open(nint monitor);
    void Hide(bool giveBack);
    void Close();
}

/// <summary>Where the column goes, in physical pixels. Pure and tested.</summary>
public static class NcPlacement
{
    public const double Inset = 10, Drop = 8;

    /// <summary>360 wide under the right end of the bar whose display's work area is <paramref name="work"/>, 10 in from the right and the bottom.</summary>
    public static Rect Column(Rect work, double scale)
    {
        double width = NcView.Width360 * scale;
        double top = work.Top + Drop * scale;
        double height = Math.Max(1, work.Bottom - Inset * scale - top);
        return new Rect(Math.Max(work.Left, work.Right - Inset * scale - width), top, width, height);
    }

    /// <summary>The slide's offset in DIPs at <paramref name="t"/> (0 to 1) of its 260 ms: from 380 right of its place, easing out.</summary>
    public static double Slide(double t) => 380 * Math.Pow(1 - Math.Clamp(t, 0, 1), 3);

    /// <summary>
    /// The glass's shape: each card's rectangle in the view's own coordinates (before its slide), in physical pixels relative to the glass
    /// window, which the slide moves (<see cref="GlassBounds"/>). The content window doesn't move: a card slid past its right edge is cut
    /// there, so each piece is cut to what shows of it, where it shows, and no glass hangs past the panel.
    /// </summary>
    public static List<Rect> GlassPieces(IEnumerable<Rect> cards, Size viewport, double offset, double scale)
    {
        var pieces = new List<Rect>();
        var shows = new Rect(-offset, 0, viewport.Width, viewport.Height); // the content window, in the slid view's coordinates
        foreach (var card in cards)
        {
            var at = card;
            at.Intersect(shows);
            if (!at.IsEmpty && at.Width > 0 && at.Height > 0)
                pieces.Add(new Rect(at.X * scale, at.Y * scale, at.Width * scale, at.Height * scale));
        }
        return pieces;
    }

    /// <summary>The glass window: the column moved by the slide's <paramref name="offset"/> (DIPs).</summary>
    public static Rect GlassBounds(Rect column, double offset, double scale) =>
        new(column.Left + offset * scale, column.Top, column.Width, column.Height);
}

/// <summary>
/// Notification Center on a screen: the column under the right end of the pressed bar, each card on Windows' acrylic (the dock's backdrop,
/// shaped to the cards) or a solid tint. It slides in from the right over 260 ms, at once with reduced motion. It takes the keyboard, so Esc
/// and Tab work, and closes on Esc, a press outside, the clock again or another app coming forward. Shows a window, so it's checked only in
/// the Sandbox or an away session.
/// </summary>
internal sealed class NotificationCenterWindow : Window, INcSurface
{
    public const double SlideMs = 260;

    private readonly NcModel _model;
    private readonly Func<Point, bool> _keeps;
    private readonly Action<string> _openApp;
    private readonly Action _openSettings;
    private readonly uint _self = (uint)Environment.ProcessId;
    private readonly AfterFirstFrame _drawn = new();
    private readonly System.Windows.Media.TranslateTransform _slide = new();
    private DockBackdrop? _glass;
    private nint _hwnd, _before;
    private Rect _column;
    private double _scale = 1, _offset;
    private DispatcherTimer? _watch;
    private Stopwatch? _sliding;
    private bool _pressed;

    public event Action? Shut;

    /// <param name="keeps">Whether a press at a physical point is on the bar's clock: those presses are the bar's to answer.</param>
    public NotificationCenterWindow(NcModel model, NcSources sources, IReadOnlyList<string>? widgets, Action<IReadOnlyList<string>> saveWidgets,
        Func<Point, bool> keeps, Action<string> openApp, Action openSettings)
    {
        _model = model;
        _keeps = keeps;
        _openApp = openApp;
        _openSettings = openSettings;
        Title = "Notification Center";
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ResizeMode = ResizeMode.NoResize;
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        View = new NcView(model, sources, new CcPalette(ThemeManager.IsLight, blurred: true), widgets) { RenderTransform = _slide };
        Content = View;
        View.GlassMoved += PlaceGlass;
        View.WidgetsSaved += list => saveWidgets(list);
        View.OpenApp += note =>
        {
            Hide(giveBack: false);
            _openApp(note.AppId);
        };
        View.OpenSettings += () =>
        {
            Hide(giveBack: false);
            _openSettings();
        };
        View.ClearAllRequested += chip => BarQuestion.Ask(chip, PlacementMode.Bottom, "Clear all notifications?", "Clear", () => _model.ClearAll());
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
            _glass?.Dispose();
        };
    }

    public NcView View { get; }

    public bool IsOpen { get; private set; }

    public nint Monitor { get; private set; }

    private void OnTheme(object? sender, EventArgs e) => Dispatcher.BeginInvoke(() =>
    {
        bool blurred = _glass?.SetTint(ThemeManager.IsLight) ?? false;
        View.SetPalette(new CcPalette(ThemeManager.IsLight, blurred));
    });

    /// <summary>Opens on <paramref name="monitor"/>'s display, already filled with what the last read found; reads again behind it.</summary>
    public void Open(nint monitor)
    {
        var timer = Stopwatch.StartNew();
        if (IsOpen || Native.Area(monitor) is not { } area)
            return;
        Monitor = monitor;
        _scale = area.Scale;
        _column = NcPlacement.Column(area.Work, _scale);
        _before = Native.GetForegroundWindow();
        _glass ??= DockBackdrop.Create(ThemeManager.IsLight);
        View.SetScale(_scale);
        View.SetPalette(new CcPalette(ThemeManager.IsLight, _glass is not null));
        IsOpen = true;
        _model.MarkSeen();

        // Everything the first frame shows is set while hidden: the place, the slide's start, the column laid out; the window's first drawn
        // frame stays invisible and the column and its glass show together (Lux's recordings, #403).
        Left = _column.Left / _scale;
        Top = _column.Top / _scale;
        Width = _column.Width / _scale;
        Height = _column.Height / _scale;
        View.Height = Height;
        View.Measure(new Size(Width, Height));
        View.Arrange(new Rect(0, 0, Width, Height));
        View.UpdateLayout();
        SetOffset(Motion.IsReduced ? 0 : NcPlacement.Slide(0), showGlass: false);
        new WindowInteropHelper(this).EnsureHandle();
        Opacity = 0;
        Show();
        Launchpad.LaunchpadWindow.RevealTogether(_drawn, () => IsOpen, () =>
        {
            Opacity = 1;
            StartSlide();
        }, () => { PlaceGlass(); _glass?.Reveal(); });
        if (_hwnd != 0 && ForegroundRight.Take(_hwnd))
            Activate();
        Keyboard.Focus(View);
        StartWatch();
        Log.Info($"Notification Center: opened with {_model.Notes.Count} in {timer.Elapsed.TotalMilliseconds:0} ms");
    }

    private void StartSlide()
    {
        if (Motion.IsReduced)
        {
            SetOffset(0);
            return;
        }
        _sliding = Stopwatch.StartNew();
        CompositionTarget.Rendering -= OnFrame;
        CompositionTarget.Rendering += OnFrame;
    }

    private void OnFrame(object? sender, EventArgs e)
    {
        double t = Math.Min(1, (_sliding?.Elapsed.TotalMilliseconds ?? SlideMs) / SlideMs);
        SetOffset(NcPlacement.Slide(t));
        if (t >= 1)
            CompositionTarget.Rendering -= OnFrame;
    }

    private void SetOffset(double offset, bool showGlass = true)
    {
        _offset = offset;
        _slide.X = offset;
        PlaceGlass(showGlass);
    }

    private void PlaceGlass() => PlaceGlass(show: false);

    /// <summary>The glass shaped to the cards that show in the column now, moved with the slide. Never shows it: it shows with the column.</summary>
    private void PlaceGlass(bool show)
    {
        if (_glass is null || !IsOpen || _hwnd == 0)
            return;
        var cards = new List<Rect>();
        foreach (var piece in View.GlassPieces)
        {
            if (piece.ActualWidth <= 0 || piece.Visibility != Visibility.Visible || !View.IsAncestorOf(piece))
                continue;
            // In the view's own coordinates: TransformToAncestor leaves out the view's RenderTransform, which is the slide.
            try { cards.Add(piece.TransformToAncestor(View).TransformBounds(new Rect(piece.RenderSize))); }
            catch (InvalidOperationException) { }
        }
        var pieces = NcPlacement.GlassPieces(cards, new Size(View.ActualWidth, View.ActualHeight), _offset, _scale);
        _glass.PlacePieces(_hwnd, NcPlacement.GlassBounds(_column, _offset, _scale), pieces, NcView.CardRadius * _scale, show && IsVisible);
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Escape)
            return;
        e.Handled = true;
        if (BarQuestion.IsOpen)
            BarQuestion.Close();
        else if (!View.EndEdit())
            Hide(giveBack: true);
    }

    /// <summary>A press outside (the desktop, another app, the dock) closes it; the bar's clock is the bar's.</summary>
    private void StartWatch()
    {
        _pressed = Pressing();
        _watch?.Stop();
        _watch = new DispatcherTimer(TimeSpan.FromMilliseconds(50), DispatcherPriority.Input, (_, _) =>
        {
            bool pressing = Pressing();
            if (pressing && !_pressed && IsOpen && !BarQuestion.IsOpen)
            {
                var at = Native.Cursor();
                if (!_column.Contains(at) && !_keeps(at))
                    Hide(giveBack: false);
            }
            _pressed = pressing;
        }, Dispatcher);
        _watch.Start();
    }

    private static bool Pressing() => (Native.GetAsyncKeyState(0x01) & 0x8000) != 0 || (Native.GetAsyncKeyState(0x02) & 0x8000) != 0;

    /// <summary>Closes. With <paramref name="giveBack"/> (Esc, the clock), the app that was in front gets the keyboard back.</summary>
    public void Hide(bool giveBack)
    {
        if (!IsOpen)
            return;
        IsOpen = false;
        _drawn.Cancel();
        _watch?.Stop();
        CompositionTarget.Rendering -= OnFrame;
        BarQuestion.Close();
        View.EndEdit();
        _glass?.Hide();
        nint before = _before;
        _before = 0;
        if (giveBack && before != 0 && before != _hwnd && Native.IsWindow(before) && Native.IsWindowVisible(before) && !Native.IsIconic(before)
            && Native.GetForegroundWindow() == _hwnd)
            ForegroundRight.Take(before);
        base.Hide();
        RetainedFrame.Clear(_hwnd);
        Shut?.Invoke();
    }
}
