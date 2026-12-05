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
using System.Windows.Threading;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.UI.Controls;
using Chippi.UI.Themes;

namespace Chippi.Features.MacDesktop.Launchpad;

/// <summary>
/// Launchpad's content, the size of the display (Shared/spotlight-launchpad-brief.md): the search field at the top, a page of
/// 7 × 5 apps at 96, the page dots, and in Arrange every icon outlined, wiggling unless Windows' animations are off, with
/// Done at the top right. Pages change with the wheel, the arrows, a swipe or the dots. Built without a window, so the tests
/// and the shots lay it out offscreen.
/// </summary>
internal sealed class LaunchpadView : UserControl
{
    public const double IconSize = 96, MaxGridWidth = 1400, GridTop = 130, SlideMs = 260, HoldMs = 500;

    private readonly LaunchpadModel _model;
    private readonly Func<LaunchpadApp, int, Task<ImageSource?>> _icon;
    private readonly Grid _root = new();
    private readonly Border _search = new() { Width = 280, Height = 30, CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 56, 0, 0) };
    private readonly TextBox _field = new() { Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = Brushes.White, CaretBrush = Brushes.White, FontSize = 13, VerticalContentAlignment = VerticalAlignment.Center, Padding = new Thickness(0), FocusVisualStyle = null };
    private readonly StackPanel _placeholder = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, IsHitTestVisible = false };
    private readonly UniformGrid _grid = new() { Columns = LaunchpadLayout.Columns, Rows = LaunchpadLayout.Rows, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly StackPanel _dots = new() { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 44) };
    private readonly Button _done = new() { Content = "Done", HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 52, 56, 0), Padding = new Thickness(16, 6, 16, 6), FontSize = 13, Visibility = Visibility.Collapsed, Cursor = Cursors.Hand };
    private readonly TextBlock _status = new() { Foreground = Brushes.White, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 80), Opacity = 0.85 };
    private readonly TextBlock _none = new() { Text = "No results", Foreground = Brushes.White, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 200, 0, 0), Opacity = 0.7, Visibility = Visibility.Collapsed };
    private readonly List<(LaunchpadApp App, FrameworkElement Cell, Border Mark)> _cells = [];
    private readonly DispatcherTimer _hold;
    private Point? _down;
    private int _downCell = -1;
    private bool _dragging, _swiping;
    private long _lastWheel;
    private bool _blurred;

    public LaunchpadView(LaunchpadModel model, Func<LaunchpadApp, int, Task<ImageSource?>> icon, bool blurred)
    {
        _model = model;
        _icon = icon;
        _hold = new DispatcherTimer(TimeSpan.FromMilliseconds(HoldMs), DispatcherPriority.Input, (_, _) => Held(), Dispatcher) { IsEnabled = false };
        Focusable = true;
        AutomationProperties.SetName(_field, "Search");
        _placeholder.Children.Add(new LucideIcon { Data = LucideIcons.Search, Size = 14, Brush = Brushes.White, Opacity = 0.7, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center });
        _placeholder.Children.Add(new TextBlock { Text = "Search", Foreground = Brushes.White, Opacity = 0.7, FontSize = 13, VerticalAlignment = VerticalAlignment.Center });
        _search.Child = new Grid { Margin = new Thickness(10, 0, 10, 0), Children = { _placeholder, _field } };
        _search.Background = new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF));
        _search.BorderBrush = new SolidColorBrush(Color.FromArgb(0x29, 0xFF, 0xFF, 0xFF));
        _field.TextChanged += (_, _) => _model.Type(_field.Text);
        _done.Template = Pill();
        _done.Click += (_, _) => _model.Arrange(false);
        AutomationProperties.SetName(_grid, "Apps");
        _root.Children.Add(_grid);
        _root.Children.Add(_none);
        _root.Children.Add(_search);
        _root.Children.Add(_dots);
        _root.Children.Add(_status);
        _root.Children.Add(_done);
        Content = _root;
        SetBlurred(blurred);
        _model.Changed += slid => Render(slid);
        PreviewKeyDown += OnKey;
        PreviewMouseWheel += OnWheel;
        MouseMove += OnMove;
        MouseLeftButtonUp += OnUp;
    }

    /// <summary>A press on empty space or Esc: the window closes.</summary>
    public event Action? Dismissed;

    public TextBox Field => _field;

    /// <summary>A right-click menu shows: it holds the keyboard, and Launchpad stays open under it.</summary>
    public bool MenuOpen { get; private set; }

    /// <summary>The apps drawn on the page now (tests).</summary>
    internal IReadOnlyList<LaunchpadApp> Drawn => [.. _cells.Select(c => c.App)];

    /// <summary>Whether the cells wiggle in Arrange (tests: false with reduced motion).</summary>
    internal bool Wiggling => _cells.Any(c => c.Cell.RenderTransform is RotateTransform { HasAnimatedProperties: true });

    /// <summary>The menu a right-click on an app opens (tests read it without opening it).</summary>
    internal IReadOnlyList<BarMenuItem> MenuOf(LaunchpadApp app)
    {
        var items = new List<BarMenuItem> { new("Open") { Run = () => _model.Open(app) } };
        if (app.Command is not null)
        {
            // A Chippi app: it opens, and that's all; it's part of Chippi.
            items.Add(BarMenuItem.Separator);
            items.Add(new BarMenuItem("Edit") { Run = () => _model.Arrange(true) });
            return items;
        }
        if (!app.IsStore)
            items.Add(new BarMenuItem("Run as admin") { Run = () => _model.RunAsAdmin(app) });
        items.Add(new BarMenuItem("Keep in Dock") { Run = () => _model.KeepInDock(app) });
        if (_model.CanReveal(app))
            items.Add(new BarMenuItem("Show in Finder") { Run = () => _model.Reveal(app) });
        items.Add(new BarMenuItem("Uninstall") { Run = () => _model.Uninstall(app) });
        items.Add(BarMenuItem.Separator);
        items.Add(new BarMenuItem("Edit") { Run = () => _model.Arrange(true) });
        return items;
    }

    /// <summary>Over Windows' acrylic, a light tint; without it (transparency effects off) a dense one.</summary>
    public void SetBlurred(bool blurred)
    {
        _blurred = blurred;
        _root.Background = new SolidColorBrush(blurred ? Color.FromArgb(0x59, 0x0A, 0x0A, 0x10) : Color.FromArgb(0xEE, 0x16, 0x16, 0x1E));
    }

    public bool Blurred => _blurred;

    /// <summary>Opened: empty search on the first page, the field holding the keyboard.</summary>
    public void Opened()
    {
        if (_field.Text.Length > 0)
            _field.Text = "";
        _model.Reset();
        Render(false);
    }

    protected override Size MeasureOverride(Size constraint)
    {
        double width = double.IsInfinity(constraint.Width) ? 1920 : constraint.Width;
        double height = double.IsInfinity(constraint.Height) ? 1080 : constraint.Height;
        _grid.Width = Math.Min(MaxGridWidth, Math.Max(LaunchpadLayout.Columns * 120, width - 160));
        _grid.Height = Math.Max(LaunchpadLayout.Rows * 140, height - GridTop - 130);
        _grid.Margin = new Thickness(0, GridTop, 0, 0);
        return base.MeasureOverride(new Size(width, height));
    }

    // ----- Drawing -----

    private void Render(bool slid)
    {
        bool searching = _model.Query.Trim().Length > 0;
        _placeholder.Visibility = _field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        int start = _model.Page * LaunchpadLayout.PerPage;
        var page = _model.OnPage;
        bool same = _cells.Count == page.Count && _cells.Select(c => c.App).SequenceEqual(page);
        if (!same)
        {
            _grid.Children.Clear();
            _cells.Clear();
            for (int i = 0; i < page.Count; i++)
            {
                var (cell, mark) = Cell(page[i]);
                _cells.Add((page[i], cell, mark));
                _grid.Children.Add(cell);
            }
            ReadAhead();
        }
        for (int i = 0; i < _cells.Count; i++)
        {
            var (_, cell, mark) = _cells[i];
            bool selected = start + i == _model.Selected;
            mark.Background = selected ? new SolidColorBrush(Color.FromArgb(0x2E, 0xFF, 0xFF, 0xFF)) : Brushes.Transparent;
            if (mark.Tag is Rectangle outline)
                outline.Visibility = _model.Arranging ? Visibility.Visible : Visibility.Collapsed;
            AutomationProperties.SetItemStatus(cell, selected ? "Selected" : "");
            Wiggle(cell, i, _model.Arranging && !Motion.IsReduced);
        }
        _none.Visibility = searching && _model.Shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        _done.Visibility = _model.Arranging ? Visibility.Visible : Visibility.Collapsed;
        _status.Text = _model.Status ?? "";
        RenderDots();
        if (slid && !same)
            Slide();
    }

    private void RenderDots()
    {
        _dots.Children.Clear();
        _dots.Visibility = _model.Pages > 1 ? Visibility.Visible : Visibility.Collapsed;
        for (int i = 0; i < _model.Pages; i++)
        {
            int page = i;
            var dot = new Ellipse { Width = 8, Height = 8, Fill = Brushes.White, Opacity = i == _model.Page ? 0.95 : 0.35 };
            var hit = new Border { Background = Brushes.Transparent, Padding = new Thickness(5), Child = dot, Cursor = Cursors.Hand };
            AutomationProperties.SetName(hit, $"Page {i + 1} of {_model.Pages}");
            hit.MouseLeftButtonUp += (_, e) => { _model.GoTo(page); e.Handled = true; };
            _dots.Children.Add(hit);
        }
    }

    private (FrameworkElement Cell, Border Mark) Cell(LaunchpadApp app)
    {
        var letters = Letters(app.Name);
        var image = new Image { Width = IconSize, Height = IconSize };
        AppIcon.Configure(image);
        var art = new Grid { Width = IconSize, Height = IconSize, Children = { letters, image }, Effect = new DropShadowEffect { BlurRadius = 10, ShadowDepth = 6, Direction = 270, Opacity = 0.3 } };
        var name = new TextBlock
        {
            Text = app.Name, Foreground = Brushes.White, FontSize = 13, TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 150,
            HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 10, 0, 0),
            Effect = new DropShadowEffect { BlurRadius = 3, ShadowDepth = 1, Direction = 270, Opacity = 0.5 },
        };
        // Arrange's dashed outline: a Border can't dash its edge, so a rectangle sits over it.
        var outline = new Rectangle
        {
            RadiusX = 16, RadiusY = 16, StrokeThickness = 1.5, StrokeDashArray = [4, 3], IsHitTestVisible = false,
            Stroke = new SolidColorBrush(Color.FromArgb(0xB3, 0xFF, 0xFF, 0xFF)), Visibility = Visibility.Collapsed,
        };
        var mark = new Border
        {
            Padding = new Thickness(10, 8, 10, 8), CornerRadius = new CornerRadius(16), Background = Brushes.Transparent,
            Child = new Grid { Children = { new StackPanel { Children = { art, name } } } }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top,
            Tag = outline,
        };
        var withOutline = new Grid { Children = { mark, outline }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top };
        var cell = new Grid { Background = Brushes.Transparent, Children = { withOutline }, RenderTransformOrigin = new Point(0.5, 0.35) };
        AutomationProperties.SetName(cell, app.Name);
        ToolTipService.SetInitialShowDelay(cell, 800);
        cell.MouseRightButtonUp += (_, e) =>
        {
            MenuOpen = true;
            BarMenu.Open(mark, MenuOf(app), PlacementMode.Bottom, horizontalOffset: 0, verticalOffset: 0, closed: () => MenuOpen = false);
            e.Handled = true;
        };
        _ = Load();
        return (cell, mark);

        async Task Load()
        {
            try
            {
                int pixels = (int)Math.Round(IconSize * VisualTreeHelper.GetDpi(this).DpiScaleX);
                if (await _icon(app, pixels) is { } icon)
                {
                    image.Source = icon;
                    letters.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception) { /* its letters stay */ }
        }
    }

    /// <summary>The next page's icons are read while this one shows, so turning the page finds them ready.</summary>
    private void ReadAhead()
    {
        int pixels = (int)Math.Round(IconSize * VisualTreeHelper.GetDpi(this).DpiScaleX);
        foreach (var app in LaunchpadLayout.Page(_model.Shown, _model.Page + 1))
            _ = _icon(app, pixels);
    }

    private static Border Letters(string name)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => new string([.. w.Where(char.IsLetterOrDigit)])).Where(w => w.Length > 0).ToList();
        string letters = words.Count switch
        {
            0 => "?",
            1 => words[0][..Math.Min(2, words[0].Length)],
            _ => string.Concat(words.Take(2).Select(w => char.ToUpper(w[0], System.Globalization.CultureInfo.CurrentCulture))),
        };
        return new Border
        {
            Width = IconSize, Height = IconSize, CornerRadius = new CornerRadius(IconSize * 0.225),
            Background = new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            Child = new TextBlock { Text = letters, Foreground = Brushes.White, FontSize = 34, FontWeight = FontWeights.SemiBold, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
    }

    private static void Wiggle(FrameworkElement cell, int index, bool on)
    {
        if (!on)
        {
            if (cell.RenderTransform is RotateTransform still)
                still.BeginAnimation(RotateTransform.AngleProperty, null);
            cell.RenderTransform = Transform.Identity;
            return;
        }
        if (cell.RenderTransform is RotateTransform { HasAnimatedProperties: true })
            return;
        var rotate = new RotateTransform();
        cell.RenderTransform = rotate;
        double angle = index % 2 == 0 ? 1.6 : -1.6;
        rotate.BeginAnimation(RotateTransform.AngleProperty, new DoubleAnimation(-angle, angle, TimeSpan.FromMilliseconds(130 + index % 3 * 10))
        { AutoReverse = true, RepeatBehavior = RepeatBehavior.Forever });
    }

    private void Slide()
    {
        if (Motion.IsReduced)
            return;
        var move = new TranslateTransform();
        _grid.RenderTransform = move;
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        move.BeginAnimation(TranslateTransform.XProperty, new DoubleAnimation(_lastDirection * 120, 0, TimeSpan.FromMilliseconds(SlideMs)) { EasingFunction = ease });
        _grid.BeginAnimation(OpacityProperty, new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(SlideMs)) { EasingFunction = ease });
    }

    private int _lastDirection = 1;

    private bool Turn(int by)
    {
        _lastDirection = by > 0 ? 1 : -1;
        return by > 0 ? _model.Next() : _model.Previous();
    }

    private static ControlTemplate Pill()
    {
        var border = new FrameworkElementFactory(typeof(Border));
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(14));
        border.SetValue(Border.BackgroundProperty, new SolidColorBrush(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)));
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding(nameof(Padding)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        content.SetValue(TextElement.ForegroundProperty, Brushes.White);
        border.AppendChild(content);
        return new ControlTemplate(typeof(Button)) { VisualTree = border };
    }

    // ----- Input -----

    private void OnKey(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                if (_model.Arranging)
                    _model.Arrange(false);
                else
                    Dismissed?.Invoke();
                e.Handled = true;
                break;
            case Key.Left:
                _lastDirection = -1;
                _model.Move(-1, 0);
                e.Handled = true;
                break;
            case Key.Right:
                _lastDirection = 1;
                _model.Move(1, 0);
                e.Handled = true;
                break;
            case Key.Up:
                _model.Move(0, -1);
                e.Handled = true;
                break;
            case Key.Down:
                _model.Move(0, 1);
                e.Handled = true;
                break;
            case Key.PageDown:
                Turn(1);
                e.Handled = true;
                break;
            case Key.PageUp:
                Turn(-1);
                e.Handled = true;
                break;
            case Key.Enter:
                _model.OpenSelected();
                e.Handled = true;
                break;
        }
    }

    /// <summary>One page per wheel turn, no faster than one every 300 ms (a free-spinning wheel would race through them).</summary>
    private void OnWheel(object sender, MouseWheelEventArgs e)
    {
        long now = Environment.TickCount64;
        if (now - _lastWheel > 300 && e.Delta != 0)
        {
            Turn(e.Delta < 0 ? 1 : -1);
            _lastWheel = now;
        }
        e.Handled = true;
    }

    private int CellIndexAt(Point at)
    {
        var origin = _grid.TranslatePoint(new Point(0, 0), this);
        var size = new Size(_grid.ActualWidth / LaunchpadLayout.Columns, _grid.ActualHeight / LaunchpadLayout.Rows);
        if (size.Width <= 0 || size.Height <= 0)
            return -1;
        int index = LaunchpadLayout.CellAt(at, origin, size, _cells.Count);
        if (index < 0)
            return -1;
        // Only the icon and its name take a press; the room around them is empty space.
        var mark = _cells[index].Mark;
        var box = new Rect(mark.TranslatePoint(new Point(0, 0), this), new Size(mark.ActualWidth, mark.ActualHeight));
        return box.Contains(at) || _dragging ? index : -1;
    }

    protected override void OnPreviewMouseLeftButtonDown(MouseButtonEventArgs e)
    {
        base.OnPreviewMouseLeftButtonDown(e);
        if (_done.IsMouseOver || _search.IsMouseOver || _dots.IsMouseOver)
            return;
        var at = e.GetPosition(this);
        _down = at;
        _downCell = CellIndexAt(at);
        _dragging = false;
        _swiping = false;
        if (_downCell >= 0 && !_model.Arranging)
            _hold.Start();
        CaptureMouse();
    }

    private void Held()
    {
        _hold.Stop();
        if (_down is not null && _downCell >= 0)
            _model.Arrange(true);
    }

    private void OnMove(object sender, MouseEventArgs e)
    {
        if (_down is not { } down || e.LeftButton != MouseButtonState.Pressed)
            return;
        var at = e.GetPosition(this);
        var delta = at - down;
        if (delta.Length > 6)
            _hold.Stop();
        if (_downCell >= 0 && _model.Arranging && delta.Length > 6)
        {
            _dragging = true;
            var cell = _cells[_downCell].Cell;
            cell.RenderTransform = new TranslateTransform(delta.X, delta.Y);
            Panel.SetZIndex(cell, 10);
        }
        else if (_downCell < 0 && Math.Abs(delta.X) > 80 && Math.Abs(delta.X) > Math.Abs(delta.Y) * 2 && !_swiping)
        {
            _swiping = true;
            Turn(delta.X < 0 ? 1 : -1);
        }
    }

    private void OnUp(object sender, MouseButtonEventArgs e)
    {
        _hold.Stop();
        ReleaseMouseCapture();
        if (_down is not { } down)
            return;
        var at = e.GetPosition(this);
        int from = _downCell;
        _down = null;
        _downCell = -1;
        if (_dragging)
        {
            _dragging = false;
            int to = CellIndexAt(at) is >= 0 and var index ? index : from;
            int start = _model.Page * LaunchpadLayout.PerPage;
            if (!_model.Reorder(start + from, start + to))
                Render(false); // back to its place
            return;
        }
        if (_swiping)
            return;
        if ((at - down).Length > 6)
            return;
        if (from >= 0)
        {
            if (!_model.Arranging)
                _model.Open(_cells[from].App);
        }
        else if (_model.Arranging)
            _model.Arrange(false);
        else
            Dismissed?.Invoke();
    }
}
