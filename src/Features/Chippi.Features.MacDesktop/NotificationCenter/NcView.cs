// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using Chippi.Features.MacDesktop.ControlCenter;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.NotificationCenter;

public sealed record NcSystemReading(double Cpu, double Memory, double Disk);

public sealed record NcAgentRow(string Name, bool Waiting);

public sealed record NcBatteryReading(int Percent, bool Charging);

/// <summary>
/// What Chippi gives the widgets and the cards. Set by the shell and Chippi.App; each is null while its feature isn't there. Tests set
/// fixtures.
/// </summary>
public sealed class NcSources
{
    /// <summary>A fresh Now Playing row (the notch's), or null.</summary>
    public Func<FrameworkElement?>? NowPlaying { get; set; }

    public Func<NcSystemReading?>? System { get; set; }

    public Func<IReadOnlyList<NcAgentRow>>? Agents { get; set; }

    public Func<NcBatteryReading?>? Battery { get; set; }

    public Func<string, bool> Running { get; set; } = _ => false;

    /// <summary>An app's icon by its app id at a pixel size; Windows' through its Start entry.</summary>
    public Func<string, int, Task<ImageSource?>> Icon { get; set; } = async (app, pixels) =>
        app.Length == 0 ? null : await AppIcon.LoadFittedAsync($"shell:AppsFolder\\{app}", pixels);

    public Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.Now;

    /// <summary>The Clock widget's second time zone.</summary>
    public Func<TimeZoneInfo> ClockZone { get; set; } = () => TimeZoneInfo.Utc;

    public bool HasMedia => NowPlaying is not null;

    public bool HasBattery => Battery?.Invoke() is not null;

    public bool Available(string widget) => NcWidgets.Available(widget, Running, HasMedia, HasBattery);
}

/// <summary>
/// Notification Center's column (Designs/macos-notification-center): the notifications grouped by app, over Chippi's widgets, each card on
/// the glass. Built in code; laid out offscreen in the tests and shots.
/// </summary>
public sealed class NcView : Border
{
    public const double Width360 = 360, CardRadius = 18, Gap = 10;

    private static readonly SolidColorBrush ChipGlass = Frozen(Color.FromArgb(0x8C, 0x1E, 0x1E, 0x26));

    private static readonly Geometry Cross = Freeze(Geometry.Parse("M18,6 L6,18 M6,6 L18,18"));

    private readonly NcModel _model;
    private readonly NcSources _sources;
    private readonly StackPanel _column = new();
    private readonly ScrollViewer _scroll;
    private readonly List<FrameworkElement> _glass = [];
    private readonly Dictionary<string, Border> _live = [];
    private DateTime _day;
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private CcPalette _palette;
    private IReadOnlyList<string> _widgets;
    private IReadOnlyList<string>? _editing;
    private string? _dragging;
    private double _scale = 1;

    /// <param name="widgets">The saved widget list (null for the start).</param>
    public NcView(NcModel model, NcSources sources, CcPalette palette, IReadOnlyList<string>? widgets)
    {
        _model = model;
        _sources = sources;
        _palette = palette;
        SavedWidgets = widgets;
        _widgets = NcWidgets.Showing(widgets, sources.Available);
        Width = Width360;
        TextElement.SetFontFamily(this, new FontFamily("Segoe UI Variable Text, Segoe UI"));
        _scroll = new ScrollViewer
        {
            Content = _column,
            VerticalScrollBarVisibility = ScrollBarVisibility.Hidden,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
            CanContentScroll = false,
        };
        _scroll.ScrollChanged += (_, _) => GlassMoved?.Invoke();
        Child = _scroll;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        model.Changed += Render;
        Render();
    }

    /// <summary>A card was pressed: open or bring forward its app.</summary>
    public event Action<Note>? OpenApp;

    /// <summary>"Open settings" on Notifications off.</summary>
    public event Action? OpenSettings;

    /// <summary>"Clear all", with its chip to ask beside: the window asks first.</summary>
    public event Action<FrameworkElement>? ClearAllRequested;

    /// <summary>Edit widgets ended with this list to save.</summary>
    public event Action<IReadOnlyList<string>>? WidgetsSaved;

    /// <summary>The cards or the scroll moved: the glass under them follows.</summary>
    public event Action? GlassMoved;

    public IReadOnlyList<string>? SavedWidgets { get; private set; }

    /// <summary>The widgets that show now, in order (tests).</summary>
    public IReadOnlyList<string> Widgets => _editing ?? _widgets;

    public bool Editing => _editing is not null;

    /// <summary>The elements the glass sits under: each card, plate, widget and chip (the window turns them into its shape).</summary>
    public IReadOnlyList<FrameworkElement> GlassPieces => _glass;

    public ScrollViewer Scroller => _scroll;

    public StackPanel Column => _column;

    public void SetPalette(CcPalette palette)
    {
        _palette = palette;
        Render();
    }

    /// <summary>The display's scale, for the icons' pixel size.</summary>
    public void SetScale(double scale) => _scale = scale;

    /// <summary>A feature came or went, or the saved list changed: the widgets that show again.</summary>
    public void RefreshWidgets(IReadOnlyList<string>? saved)
    {
        SavedWidgets = saved;
        if (_editing is null)
            _widgets = NcWidgets.Showing(saved, _sources.Available);
        Render();
    }

    /// <summary>Starts Edit widgets (its chip, or tests).</summary>
    public void StartEdit()
    {
        _editing = _widgets;
        Render();
    }

    /// <summary>Edit's × on a widget (its button, or tests).</summary>
    public void RemoveWidget(string id)
    {
        if (_editing is null)
            return;
        _editing = [.. _editing.Where(w => w != id)];
        Render();
    }

    /// <summary>Edit's add row (its chip, or tests).</summary>
    public void AddWidget(string id)
    {
        if (_editing is null || _editing.Contains(id) || !_sources.Available(id))
            return;
        _editing = [.. _editing, id];
        Render();
    }

    /// <summary>A drag in Edit (the pointer, or tests).</summary>
    public void MoveWidget(string id, int index)
    {
        if (_editing is null)
            return;
        _editing = NcWidgets.Move(_editing, id, index);
        Render();
    }

    /// <summary>Done or Esc ends the edit, keeping it; true when it did.</summary>
    public bool EndEdit()
    {
        if (_editing is null)
            return false;
        var before = NcWidgets.Showing(SavedWidgets, _sources.Available);
        var save = NcWidgets.Save(SavedWidgets, before, _editing);
        _widgets = _editing;
        _editing = null;
        SavedWidgets = save;
        WidgetsSaved?.Invoke(save);
        Render();
        return true;
    }

    /// <summary>
    /// The widgets' readings again (the time, the load, the battery, the agents), each widget's content swapped in its own card, so nothing
    /// that can hold the keyboard is rebuilt and focus stays where it is. The calendar redraws only when the day changes.
    /// </summary>
    public void Tick()
    {
        var day = _sources.Now().LocalDateTime.Date;
        bool newDay = day != _day;
        _day = day;
        foreach (var (id, inner) in _live)
        {
            if (id == NcWidgets.Calendar && !newDay)
                continue;
            FrameworkElement? content = id switch
            {
                NcWidgets.Calendar => CalendarWidget(),
                NcWidgets.System => SystemWidget(),
                NcWidgets.Agents => AgentsWidget(),
                NcWidgets.Battery => BatteryWidget(),
                NcWidgets.Clock => ClockWidget(),
                _ => null,
            };
            if (content is not null)
                inner.Child = content;
        }
        GlassMoved?.Invoke();
    }

    // ----- Drawing -----

    public void Render()
    {
        _glass.Clear();
        _live.Clear();
        _day = _sources.Now().LocalDateTime.Date;
        _column.Children.Clear();
        RenderNotifications();
        RenderWidgets();
        GlassMoved?.Invoke();
    }

    private void RenderNotifications()
    {
        if (_model.Access is NcAccess.Denied or NcAccess.Unavailable)
        {
            var off = new DockPanel { Margin = new Thickness(16, 14, 16, 14) };
            var settings = Chip("Open settings", () => OpenSettings?.Invoke(), onCard: true);
            DockPanel.SetDock(settings, System.Windows.Controls.Dock.Right);
            off.Children.Add(settings);
            off.Children.Add(Text("Notifications off", 13, _palette.Ink, FontWeights.Normal, VerticalAlignment.Center));
            Add(Card(off));
            return;
        }
        if (_model.Access is null)
            return;
        if (_model.Groups.Count == 0)
        {
            var empty = Text("No notifications", 13, _palette.Ink2, FontWeights.Normal);
            empty.HorizontalAlignment = HorizontalAlignment.Center;
            empty.Margin = new Thickness(18);
            Add(Card(empty));
            return;
        }
        if (_model.Groups.Count > 1 || _model.Groups[0].IsStack)
        {
            var head = new DockPanel { Margin = new Thickness(6, 0, 6, 0), LastChildFill = false };
            Button? all = null;
            all = Chip("Clear all", () => ClearAllRequested?.Invoke(all!));
            DockPanel.SetDock(all, System.Windows.Controls.Dock.Right);
            head.Children.Add(all);
            Add(head);
        }
        foreach (var group in _model.Groups)
        {
            if (!group.IsStack)
            {
                Add(NoteCard(group.Notes[0], more: 0));
                continue;
            }
            if (_model.IsExpanded(group.AppId))
            {
                var head = new DockPanel { Margin = new Thickness(6, 0, 6, 0) };
                var chips = new StackPanel { Orientation = Orientation.Horizontal };
                chips.Children.Add(Chip("Show less", () => _model.Toggle(group.AppId)));
                var clear = Chip("Clear", () => _model.ClearGroup(group.AppId));
                clear.Margin = new Thickness(6, 0, 0, 0);
                chips.Children.Add(clear);
                DockPanel.SetDock(chips, System.Windows.Controls.Dock.Right);
                head.Children.Add(chips);
                var name = Text(group.AppName, 13, Brushes.White, FontWeights.SemiBold, VerticalAlignment.Center);
                name.Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 2, ShadowDepth = 1, Opacity = 0.4 };
                head.Children.Add(name);
                Add(head);
                foreach (var note in group.Notes)
                    Add(NoteCard(note, more: 0));
                continue;
            }
            Add(Stack(group));
        }
    }

    /// <summary>A stack: the newest card with "N more", two plates under it; a press expands it.</summary>
    private FrameworkElement Stack(NoteGroup group)
    {
        var grid = new Grid { Margin = new Thickness(0, 0, 0, 12) };
        grid.Children.Add(Plate(20, -13, 0.6));
        grid.Children.Add(Plate(10, -7, 1));
        grid.Children.Add(NoteCard(group.Notes[0], more: group.Notes.Count - 1, expand: () => _model.Toggle(group.AppId)));
        return grid;

        Border Plate(double inset, double below, double opacity)
        {
            var plate = new Border
            {
                Height = 20,
                VerticalAlignment = VerticalAlignment.Bottom,
                Margin = new Thickness(inset, 0, inset, below),
                CornerRadius = new CornerRadius(0, 0, 16, 16),
                Background = _palette.Glass,
                BorderBrush = _palette.Edge,
                BorderThickness = new Thickness(1),
                Opacity = opacity,
            };
            // Only what hangs below the card shows: the card's glass is clear enough to show a plate behind it.
            plate.SizeChanged += (_, _) => plate.Clip = new RectangleGeometry(new Rect(0, plate.ActualHeight + below, plate.ActualWidth, -below));
            return plate;
        }
    }

    private FrameworkElement NoteCard(Note note, int more, Action? expand = null)
    {
        var grid = new Grid { Margin = new Thickness(12, 10, 12, 10) };
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(30) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(10) });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        for (int i = 0; i < 4; i++)
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

        var icon = Icon(note);
        Grid.SetRowSpan(icon, 4);
        icon.VerticalAlignment = VerticalAlignment.Top;
        grid.Children.Add(icon);

        var app = Text(note.AppName, 11, _palette.Ink, FontWeights.Normal);
        app.Opacity = 0.6;
        app.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(app, 2);
        grid.Children.Add(app);
        var time = Text(NcRules.Time(note.Created, _sources.Now()), 11, _palette.Ink, FontWeights.Normal);
        time.Opacity = 0.5;
        time.Margin = new Thickness(8, 0, 0, 0);
        Grid.SetColumn(time, 3);
        grid.Children.Add(time);

        if (note.Title.Length > 0)
        {
            var title = Text(note.Title, 13, _palette.Ink, FontWeights.SemiBold);
            title.TextTrimming = TextTrimming.CharacterEllipsis;
            Grid.SetColumn(title, 2);
            Grid.SetColumnSpan(title, 2);
            Grid.SetRow(title, 1);
            grid.Children.Add(title);
        }
        if (note.Body.Length > 0)
        {
            var body = Text(note.Body, 13, _palette.Ink, FontWeights.Normal);
            body.Opacity = 0.85;
            body.TextWrapping = TextWrapping.Wrap;
            body.TextTrimming = TextTrimming.CharacterEllipsis;
            body.LineHeight = 17;
            body.LineStackingStrategy = LineStackingStrategy.BlockLineHeight;
            body.MaxHeight = 34; // two lines
            Grid.SetColumn(body, 2);
            Grid.SetColumnSpan(body, 2);
            Grid.SetRow(body, 2);
            grid.Children.Add(body);
        }
        if (more > 0)
        {
            var count = Text($"{more} more", 11, _palette.Ink, FontWeights.Normal);
            count.Opacity = 0.55;
            count.Margin = new Thickness(0, 2, 0, 0);
            Grid.SetColumn(count, 2);
            Grid.SetColumnSpan(count, 2);
            Grid.SetRow(count, 3);
            grid.Children.Add(count);
        }

        var card = Card(grid);
        card.Focusable = true;
        card.Cursor = Cursors.Hand;
        card.FocusVisualStyle = null;
        AutomationProperties.SetName(card, note.Title.Length > 0 ? $"{note.AppName}, {note.Title}" : note.AppName);
        void Press()
        {
            if (expand is not null)
                expand();
            else
                OpenApp?.Invoke(note);
        }
        card.MouseLeftButtonUp += (_, e) =>
        {
            e.Handled = true;
            Press();
        };
        card.KeyDown += (_, e) =>
        {
            if (e.Key is Key.Enter or Key.Space)
            {
                e.Handled = true;
                Press();
            }
            else if (e.Key == Key.Delete)
            {
                e.Handled = true;
                _model.Clear(note);
            }
        };

        // × on hover or keyboard focus, over the card's top-left corner.
        var x = SmallRound("Clear notification", () => _model.Clear(note));
        x.Opacity = 0;
        var holder = new Grid { Children = { card, x } };
        void Show() => x.Opacity = holder.IsMouseOver || holder.IsKeyboardFocusWithin ? 1 : 0;
        holder.MouseEnter += (_, _) => Show();
        holder.MouseLeave += (_, _) => Show();
        holder.IsKeyboardFocusWithinChanged += (_, _) => Show();
        return holder;
    }

    /// <summary>The small round × over a card's or widget's corner.</summary>
    private Button SmallRound(string name, Action press)
    {
        var button = new Button
        {
            Width = 20,
            Height = 20,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(-6, -6, 0, 0),
            Template = RoundTemplate(),
            Background = Frozen(Color.FromArgb(0xF2, 0x3C, 0x3C, 0x42)),
            BorderBrush = Frozen(Color.FromArgb(0x33, 0xFF, 0xFF, 0xFF)),
            Content = new LucideIcon { Data = Cross, Size = 10, Brush = Brushes.White },
            Cursor = Cursors.Hand,
        };
        AutomationProperties.SetName(button, name);
        button.Click += (_, _) => press();
        return button;
    }

    private FrameworkElement Icon(Note note)
    {
        var letter = Text(note.AppName.Length > 0 ? note.AppName[..1].ToUpper(CultureInfo.CurrentCulture) : "?", 14, _palette.Ink, FontWeights.SemiBold);
        letter.HorizontalAlignment = HorizontalAlignment.Center;
        letter.VerticalAlignment = VerticalAlignment.Center;
        var tile = new Border { Width = 30, Height = 30, CornerRadius = new CornerRadius(7), Background = _palette.Tile, Child = letter };
        var image = new Image { Width = 30, Height = 30 };
        var box = new Grid { Width = 30, Height = 30, Children = { tile, image } };
        if (_icons.TryGetValue(note.AppId, out var known))
        {
            if (known is not null)
            {
                image.Source = known;
                tile.Visibility = Visibility.Collapsed;
            }
            return box;
        }
        _ = Load();
        return box;

        async Task Load()
        {
            ImageSource? source = null;
            try { source = await _sources.Icon(note.AppId, (int)Math.Round(30 * _scale)); }
            catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException or ArgumentException or System.IO.IOException)
            {
                Chippi.Core.Diagnostics.Log.Warn("Notification Center: reading an app's icon failed", ex);
            }
            _icons[note.AppId] = source;
            if (source is null)
                return;
            image.Source = source;
            tile.Visibility = Visibility.Collapsed;
        }
    }

    // ----- Widgets -----

    private void RenderWidgets()
    {
        var shown = _editing ?? _widgets;
        var pending = new List<FrameworkElement>();
        foreach (var id in shown)
        {
            if (Widget(id) is not { } widget)
                continue;
            if (NcWidgets.Find(id)?.Wide == true)
            {
                Flush();
                Add(widget);
            }
            else
            {
                pending.Add(widget);
                if (pending.Count == 2)
                    Flush();
            }
        }
        Flush();

        if (_editing is not null)
        {
            var addable = NcWidgets.Addable(_editing, _sources.Available);
            if (addable.Count > 0)
            {
                var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
                foreach (var info in addable)
                {
                    var chip = Chip(info.Name, () => AddWidget(info.Id), plus: true);
                    chip.Margin = new Thickness(4, 0, 4, 0);
                    row.Children.Add(chip);
                }
                Add(row);
            }
        }
        var edit = _editing is null ? Chip("Edit widgets", StartEdit) : Chip("Done", () => EndEdit());
        edit.HorizontalAlignment = HorizontalAlignment.Center;
        Add(edit);

        void Flush()
        {
            if (pending.Count == 0)
                return;
            var row = new Grid();
            row.ColumnDefinitions.Add(new ColumnDefinition());
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(Gap) });
            row.ColumnDefinitions.Add(new ColumnDefinition());
            for (int i = 0; i < pending.Count; i++)
            {
                Grid.SetColumn(pending[i], i * 2);
                row.Children.Add(pending[i]);
            }
            pending.Clear();
            Add(row);
        }
    }

    private FrameworkElement? Widget(string id)
    {
        FrameworkElement? content = id switch
        {
            NcWidgets.Calendar => CalendarWidget(),
            NcWidgets.System => SystemWidget(),
            NcWidgets.NowPlaying => _sources.NowPlaying?.Invoke(),
            NcWidgets.Agents => AgentsWidget(),
            NcWidgets.Battery => BatteryWidget(),
            NcWidgets.Clock => ClockWidget(),
            _ => null,
        };
        if (content is null || NcWidgets.Find(id) is not { } info)
            return null;
        var inner = new Border { Padding = new Thickness(12), Child = content, MinHeight = info.Wide ? 0 : 150 };
        if (id != NcWidgets.NowPlaying) // Now Playing's row keeps itself current
            _live[id] = inner;
        var card = Card(inner);
        AutomationProperties.SetName(card, info.Name);
        if (_editing is null)
            return card;

        card.BorderBrush = Frozen(Color.FromArgb(0x80, 0xFF, 0xFF, 0xFF));
        card.BorderThickness = new Thickness(2);
        var remove = SmallRound($"Remove {info.Name}", () => RemoveWidget(id));
        var holder = new Grid { Children = { card, remove }, Cursor = Cursors.SizeAll, Tag = id };
        holder.MouseLeftButtonDown += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && Ancestor<Button>(source) is not null)
                return;
            _dragging = id;
            holder.CaptureMouse();
            e.Handled = true;
        };
        holder.MouseMove += (_, e) =>
        {
            if (_dragging != id || e.LeftButton != MouseButtonState.Pressed || _editing is null)
                return;
            int index = DropIndex(e.GetPosition(_column));
            if (index >= 0 && index != _editing.ToList().IndexOf(id))
            {
                holder.ReleaseMouseCapture();
                MoveWidget(id, index);
                _dragging = id; // keeps following the pointer on the rebuilt widget
                FindWidget(id)?.CaptureMouse();
            }
        };
        holder.MouseLeftButtonUp += (_, _) =>
        {
            _dragging = null;
            holder.ReleaseMouseCapture();
        };
        return holder;
    }

    private static T? Ancestor<T>(DependencyObject? at) where T : DependencyObject
    {
        while (at is not null)
        {
            if (at is T found)
                return found;
            at = at is Visual ? VisualTreeHelper.GetParent(at) : LogicalTreeHelper.GetParent(at);
        }
        return null;
    }

    /// <summary>The edited widget nearest the pointer (column coordinates), as its index; -1 when there's none.</summary>
    private int DropIndex(Point at)
    {
        int best = -1;
        double nearest = double.MaxValue;
        foreach (var holder in Holders())
        {
            var centre = holder.TranslatePoint(new Point(holder.ActualWidth / 2, holder.ActualHeight / 2), _column);
            double d = (centre - at).Length;
            if (d < nearest)
            {
                nearest = d;
                best = _editing!.ToList().IndexOf((string)holder.Tag);
            }
        }
        return best;
    }

    private Grid? FindWidget(string id) => Holders().FirstOrDefault(h => (string)h.Tag == id);

    private IEnumerable<Grid> Holders()
    {
        foreach (var child in _column.Children.OfType<Grid>())
        {
            if (child.Tag is string)
                yield return child;
            else
                foreach (var cell in child.Children.OfType<Grid>().Where(c => c.Tag is string))
                    yield return cell;
        }
    }

    private FrameworkElement CalendarWidget()
    {
        var today = _sources.Now().LocalDateTime.Date;
        var culture = CultureInfo.CurrentCulture;
        var red = Frozen(Color.FromRgb(0xFF, 0x6B, 0x6B));
        var left = new StackPanel { Width = 116 };
        left.Children.Add(Text(today.ToString("dddd", culture).ToUpper(culture), 12, red, FontWeights.Bold));
        var number = Text(today.Day.ToString(culture), 46, _palette.Ink, FontWeights.Light);
        number.FontFamily = new FontFamily("Segoe UI Variable Display, Segoe UI");
        left.Children.Add(number);
        var month = Text(today.ToString("MMMM", culture), 12, _palette.Ink, FontWeights.Normal);
        month.Opacity = 0.6;
        left.Children.Add(month);

        var grid = new System.Windows.Controls.Primitives.UniformGrid { Columns = 7, VerticalAlignment = VerticalAlignment.Top };
        var format = culture.DateTimeFormat;
        int start = (int)format.FirstDayOfWeek;
        for (int i = 0; i < 7; i++)
        {
            var head = Text(format.GetShortestDayName((DayOfWeek)((start + i) % 7)), 10, _palette.Ink, FontWeights.SemiBold);
            head.Opacity = 0.5;
            grid.Children.Add(Cell(head, false));
        }
        var first = new DateTime(today.Year, today.Month, 1);
        int lead = ((int)first.DayOfWeek - start + 7) % 7;
        for (int i = 0; i < lead; i++)
            grid.Children.Add(new FrameworkElement());
        for (int d = 1; d <= DateTime.DaysInMonth(today.Year, today.Month); d++)
        {
            bool on = d == today.Day;
            grid.Children.Add(Cell(Text(d.ToString(culture), 10, on ? Brushes.White : _palette.Ink, on ? FontWeights.Bold : FontWeights.Normal), on));
        }
        var panel = new DockPanel();
        DockPanel.SetDock(left, System.Windows.Controls.Dock.Left);
        panel.Children.Add(left);
        panel.Children.Add(grid);
        return panel;

        UIElement Cell(TextBlock text, bool on)
        {
            text.HorizontalAlignment = HorizontalAlignment.Center;
            text.Margin = new Thickness(0, 2, 0, 2);
            return on ? new Border { CornerRadius = new CornerRadius(8), Background = red, Child = text } : text;
        }
    }

    private FrameworkElement SystemWidget()
    {
        var reading = _sources.System?.Invoke();
        var panel = new StackPanel();
        panel.Children.Add(Heading("System"));
        foreach (var (name, value) in new[] { ("CPU", reading?.Cpu), ("Memory", reading?.Memory), ("Disk", reading?.Disk) })
        {
            var row = new DockPanel { Margin = new Thickness(0, 6, 0, 3) };
            var percent = Text(value is { } v ? $"{v * 100:0}%" : "–", 12, _palette.Ink, FontWeights.Normal);
            DockPanel.SetDock(percent, System.Windows.Controls.Dock.Right);
            row.Children.Add(percent);
            row.Children.Add(Text(name, 12, _palette.Ink, FontWeights.Normal));
            panel.Children.Add(row);
            panel.Children.Add(Bar(value ?? 0));
        }
        return panel;
    }

    private FrameworkElement Bar(double value)
    {
        var track = new Grid { Height = 6 };
        track.Children.Add(new Border { CornerRadius = new CornerRadius(3), Background = _palette.Track });
        var fill = new Border { CornerRadius = new CornerRadius(3), Background = _palette.Accent, HorizontalAlignment = HorizontalAlignment.Left };
        track.SizeChanged += (_, _) => fill.Width = Math.Clamp(value, 0, 1) * track.ActualWidth;
        track.Children.Add(fill);
        return track;
    }

    private FrameworkElement AgentsWidget()
    {
        var rows = _sources.Agents?.Invoke() ?? [];
        var panel = new StackPanel();
        panel.Children.Add(Heading("Agents"));
        if (rows.Count == 0)
        {
            var none = Text("None", 12, _palette.Ink2, FontWeights.Normal);
            none.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(none);
        }
        foreach (var row in rows.Take(4))
        {
            var line = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
            var dot = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = row.Waiting ? Frozen(Color.FromRgb(0xE8, 0x87, 0x5B)) : _palette.Accent,
                Margin = new Thickness(0, 0, 8, 0),
                VerticalAlignment = VerticalAlignment.Center,
            };
            DockPanel.SetDock(dot, System.Windows.Controls.Dock.Left);
            line.Children.Add(dot);
            var state = Text(row.Waiting ? "Waiting" : "Working", 12, _palette.Ink2, FontWeights.Normal);
            DockPanel.SetDock(state, System.Windows.Controls.Dock.Right);
            line.Children.Add(state);
            var name = Text(row.Name, 12, _palette.Ink, FontWeights.Normal);
            name.TextTrimming = TextTrimming.CharacterEllipsis;
            line.Children.Add(name);
            panel.Children.Add(line);
        }
        return panel;
    }

    private FrameworkElement BatteryWidget()
    {
        var reading = _sources.Battery?.Invoke();
        var panel = new StackPanel();
        panel.Children.Add(Heading("Battery"));
        var value = Text(reading is { } r ? $"{r.Percent}%" : "–", 28, _palette.Ink, FontWeights.Light);
        value.Margin = new Thickness(0, 8, 0, 6);
        panel.Children.Add(value);
        panel.Children.Add(Bar((reading?.Percent ?? 0) / 100.0));
        if (reading?.Charging == true)
        {
            var charging = Text("Charging", 12, _palette.Ink2, FontWeights.Normal);
            charging.Margin = new Thickness(0, 6, 0, 0);
            panel.Children.Add(charging);
        }
        return panel;
    }

    private FrameworkElement ClockWidget()
    {
        var zone = _sources.ClockZone();
        var now = _sources.Now();
        var there = TimeZoneInfo.ConvertTime(now, zone);
        var panel = new StackPanel();
        panel.Children.Add(Heading("Clock"));
        var time = Text(there.ToString("t", CultureInfo.CurrentCulture), 28, _palette.Ink, FontWeights.Light);
        time.Margin = new Thickness(0, 8, 0, 2);
        panel.Children.Add(time);
        var city = Text(ZoneName(zone), 12, _palette.Ink, FontWeights.Normal);
        city.TextTrimming = TextTrimming.CharacterEllipsis;
        panel.Children.Add(city);
        double hours = (there.Offset - now.ToLocalTime().Offset).TotalHours;
        panel.Children.Add(Text(hours == 0 ? "Same time" : $"{(hours > 0 ? "+" : "−")}{Math.Abs(hours):0.#}h", 12, _palette.Ink2, FontWeights.Normal));
        return panel;
    }

    /// <summary>A zone's short name: its standard name without "Standard Time".</summary>
    internal static string ZoneName(TimeZoneInfo zone) =>
        zone == TimeZoneInfo.Utc ? "UTC" : zone.StandardName.Replace(" Standard Time", "", StringComparison.OrdinalIgnoreCase);

    // ----- Parts -----

    private void Add(FrameworkElement element)
    {
        if (_column.Children.Count > 0)
            element.Margin = new Thickness(element.Margin.Left, element.Margin.Top + Gap, element.Margin.Right, element.Margin.Bottom);
        _column.Children.Add(element);
    }

    private Border Card(UIElement child)
    {
        var card = new Border
        {
            CornerRadius = new CornerRadius(CardRadius),
            Background = _palette.Glass,
            BorderBrush = _palette.Edge,
            BorderThickness = new Thickness(1),
            Child = child,
        };
        _glass.Add(card);
        return card;
    }

    private TextBlock Heading(string text)
    {
        var heading = Text(text.ToUpper(CultureInfo.CurrentCulture), 11, _palette.Ink, FontWeights.SemiBold);
        heading.Opacity = 0.6;
        return heading;
    }

    /// <summary>A small pill: Clear all, Show less, Clear, Edit widgets, Done, Open settings, a widget to add.</summary>
    private Button Chip(string label, Action press, bool onCard = false, bool plus = false)
    {
        var ink = onCard ? _palette.Ink : Brushes.White;
        var content = new StackPanel { Orientation = Orientation.Horizontal };
        if (plus)
            content.Children.Add(new LucideIcon { Data = LucideIcons.Plus, Size = 11, Brush = ink, Margin = new Thickness(0, 0, 4, 0), VerticalAlignment = VerticalAlignment.Center });
        content.Children.Add(Text(label, 12, ink, FontWeights.SemiBold, VerticalAlignment.Center));
        var chip = new Button
        {
            Content = content,
            Padding = new Thickness(10, 3, 10, 3),
            Template = PillTemplate(),
            Background = onCard ? _palette.Row : ChipGlass, // over the wallpaper, dark in both themes as the mock draws it
            Cursor = Cursors.Hand,
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center,
        };
        AutomationProperties.SetName(chip, label);
        chip.Click += (_, _) => press();
        if (!onCard)
            _glass.Add(chip);
        return chip;
    }

    private static TextBlock Text(string text, double size, Brush ink, FontWeight weight, VerticalAlignment align = VerticalAlignment.Top) =>
        new() { Text = text, FontSize = size, Foreground = ink, FontWeight = weight, VerticalAlignment = align };

    // Shared and sealed when made, so any thread's view can use them.
    private static readonly ControlTemplate Pill = Seal(Template(10, border: false)), Round = Seal(Template(10, border: true));

    private static ControlTemplate PillTemplate() => Pill;

    private static ControlTemplate RoundTemplate() => Round;

    private static ControlTemplate Template(double radius, bool border)
    {
        var template = new ControlTemplate(typeof(Button));
        var box = new FrameworkElementFactory(typeof(Border));
        box.SetValue(Border.CornerRadiusProperty, new CornerRadius(radius));
        box.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        box.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding(nameof(Padding)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        if (border)
        {
            box.SetBinding(Border.BorderBrushProperty, new System.Windows.Data.Binding(nameof(BorderBrush)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
            box.SetValue(Border.BorderThicknessProperty, new Thickness(1));
        }
        var presenter = new FrameworkElementFactory(typeof(ContentPresenter));
        presenter.SetValue(HorizontalAlignmentProperty, HorizontalAlignment.Center);
        presenter.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        box.AppendChild(presenter);
        template.VisualTree = box;
        return template;
    }

    private static ControlTemplate Seal(ControlTemplate template)
    {
        template.Seal();
        return template;
    }

    private static Geometry Freeze(Geometry geometry)
    {
        geometry.Freeze();
        return geometry;
    }

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
