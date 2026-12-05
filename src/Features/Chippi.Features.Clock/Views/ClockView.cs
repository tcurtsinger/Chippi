// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Chippi.Features.Clock.Engine;
using Chippi.UI.Controls;

namespace Chippi.Features.Clock.Views;

/// <summary>
/// The Clock window's content (the mock, X:\Gathr\Designs\Chippi\macos-clock): the toolbar with + and the four tabs, World clock's cards,
/// the alarms and their sheet, the stopwatch and the timers. A view of the module's engine: closing it stops nothing.
/// </summary>
internal sealed class ClockView : Grid
{
    private readonly ClockEngine _engine;
    private readonly ClockPalette _palette;
    private readonly Func<IReadOnlyList<City>> _cities;
    private readonly Action<IReadOnlyList<City>> _saveCities;
    private readonly Border _body = new();
    private readonly Grid _overlay = new() { Visibility = Visibility.Collapsed };
    private readonly Dictionary<ClockTab, FlatButton> _tabs = [];
    private readonly List<Action> _live = [];
    private readonly DispatcherTimer _tick;
    private FlatButton _add = null!;
    private ClockTab _tab;
    private bool _picking;
    private string _typed = "";
    private TextBox? _timerLabel;

    public ClockView(ClockEngine engine, ClockPalette palette, ClockTab tab, Func<IReadOnlyList<City>> cities, Action<IReadOnlyList<City>> saveCities)
    {
        _engine = engine;
        _palette = palette;
        _cities = cities;
        _saveCities = saveCities;
        _tab = tab;
        Background = palette.Window;
        Focusable = true;
        FocusVisualStyle = null;
        System.Windows.Documents.TextElement.SetFontFamily(this, ClockParts.Font);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        RowDefinitions.Add(new RowDefinition());
        Children.Add(Toolbar());
        SetRow(_body, 1);
        Children.Add(_body);
        SetRowSpan(_overlay, 2);
        Children.Add(_overlay);
        _tick = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromSeconds(1) };
        _tick.Tick += (_, _) => Tick();
        IsVisibleChanged += (_, _) => Follow();
        _engine.Changed += OnChanged;
        Build();
    }

    public ClockTab Tab => _tab;

    public event Action<ClockTab>? TabChanged;

    public Action? Minimize { get; set; }

    public Action? Maximize { get; set; }

    public Action? Close { get; set; }

    internal FlatButton MaximizeButton { get; private set; } = null!;

    internal FlatButton AddButton => _add;

    internal Grid Overlay => _overlay;

    internal bool Picking => _picking;

    internal (int Hours, int Minutes, int Seconds) Picked { get; private set; } = (0, 10, 0);

    public void Detach()
    {
        _engine.Changed -= OnChanged;
        _tick.Stop();
    }

    public void ShowMaximized(bool maximized)
    {
        AutomationName(MaximizeButton, maximized ? "Restore" : "Maximize");
    }

    private static void AutomationName(FrameworkElement element, string name) => System.Windows.Automation.AutomationProperties.SetName(element, name);

    // ---------- Toolbar ----------

    private Grid Toolbar()
    {
        var bar = new Grid { Background = Brushes.Transparent };
        bar.Children.Add(new Border { Height = 1, Background = _palette.Line, VerticalAlignment = VerticalAlignment.Bottom });
        _add = Chrome(new FlatButton(ClockParts.Text("+", 20, _palette.Text2), "Add", 30, 28, 7, _palette.Hover, Add)
        {
            HorizontalAlignment = HorizontalAlignment.Left,
            Margin = new Thickness(16, 0, 0, 0),
        });
        bar.Children.Add(_add);
        var segment = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (tab, name) in new[] { (ClockTab.World, "World clock"), (ClockTab.Alarms, "Alarms"), (ClockTab.Stopwatch, "Stopwatch"), (ClockTab.Timers, "Timers") })
        {
            var button = Chrome(new FlatButton(ClockParts.Text(name, 13, _palette.Text2), name, double.NaN, 26, 6, ClockPalette.SegmentOn, () => ShowTab(tab))
            {
                Padding = new Thickness(16, 0, 16, 0),
            });
            _tabs[tab] = button;
            segment.Children.Add(button);
        }
        bar.Children.Add(new Border
        {
            Background = ClockPalette.Segment, CornerRadius = new CornerRadius(8), Padding = new Thickness(2),
            HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Child = segment,
        });
        var captions = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Top };
        captions.Children.Add(Chrome(new FlatButton(Icon(LucideIcons.Minus, 14), "Minimize", 46, 32, 0, _palette.Hover, () => Minimize?.Invoke())));
        MaximizeButton = Chrome(new FlatButton(Icon(LucideIcons.Square, 12), "Maximize", 46, 32, 0, _palette.Hover, () => Maximize?.Invoke()));
        captions.Children.Add(MaximizeButton);
        var closeGlyph = Icon(LucideIcons.Close, 14);
        var close = Chrome(new FlatButton(closeGlyph, "Close", 46, 32, 0, _palette.Hover, () => Close?.Invoke()) { HoverBrush = ClockPalette.CloseHover });
        close.MouseEnter += (_, _) => closeGlyph.Brush = Brushes.White;
        close.MouseLeave += (_, _) => closeGlyph.Brush = _palette.Text2;
        captions.Children.Add(close);
        bar.Children.Add(captions);
        return bar;
    }

    private LucideIcon Icon(Geometry data, double size) => new() { Data = data, Size = size, Brush = _palette.Text2, IsHitTestVisible = false };

    private static FlatButton Chrome(FlatButton button)
    {
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    public void ShowTab(ClockTab tab)
    {
        CloseSheet();
        if (tab == _tab)
            return;
        _tab = tab;
        _picking = false;
        Build();
        TabChanged?.Invoke(tab);
    }

    private void Add()
    {
        switch (_tab)
        {
            case ClockTab.World: CitySheet(); break;
            case ClockTab.Alarms: AlarmSheet(null); break;
            case ClockTab.Timers:
                _picking = true;
                Build();
                break;
        }
    }

    // ---------- Body ----------

    private void OnChanged() => Dispatcher.BeginInvoke(Build, DispatcherPriority.Normal);

    /// <summary>Builds the tab that shows from the engine's state, filled at once.</summary>
    internal void Build()
    {
        _live.Clear();
        foreach (var (tab, button) in _tabs)
        {
            button.Rest = tab == _tab ? ClockPalette.SegmentOn : Brushes.Transparent;
            button.Lit = false;
            ((TextBlock)button.Content).Foreground = tab == _tab ? _palette.Text : _palette.Text2;
        }
        _add.Visibility = _tab == ClockTab.Stopwatch ? Visibility.Hidden : Visibility.Visible;
        _body.Child = _tab switch
        {
            ClockTab.World => World(),
            ClockTab.Alarms => Alarms(),
            ClockTab.Stopwatch => Stopwatch(),
            _ => Timers(),
        };
        Tick();
        Follow();
    }

    /// <summary>Moves what's live (times, the stopwatch, the rings): every second, every 30 ms while the stopwatch runs on its tab.</summary>
    internal void Tick()
    {
        foreach (var update in _live)
            update();
    }

    private void Follow()
    {
        _tick.Interval = _tab == ClockTab.Stopwatch && _engine.StopwatchRunning ? TimeSpan.FromMilliseconds(30) : TimeSpan.FromSeconds(1);
        if (IsVisible && !_tick.IsEnabled)
            _tick.Start();
        else if (!IsVisible)
            _tick.Stop();
    }

    // ---------- World clock ----------

    /// <summary>This PC's card's name, from the engine's zone (the one its times use): "Denver" for America/Denver.</summary>
    internal static string HereName(TimeZoneInfo zone)
    {
        string id = zone.Id;
        if (!id.Contains('/') && TimeZoneInfo.TryConvertWindowsIdToIanaId(id, out var iana))
            id = iana;
        return id.Contains('/') ? id[(id.LastIndexOf('/') + 1)..].Replace('_', ' ') : zone.StandardName;
    }

    private UIElement World()
    {
        var grid = new UniformGrid { Columns = 4, VerticalAlignment = VerticalAlignment.Top };
        grid.Children.Add(Card(null, 0));
        var cities = _cities();
        for (int i = 0; i < cities.Count; i++)
            grid.Children.Add(Card(cities[i], i + 1));
        return new ScrollViewer { Content = grid, Padding = new Thickness(19, 19, 19, 19), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private Border Card(City? city, int index)
    {
        var zone = city is null ? _engine.Zone : WorldTime.Zone(city.Zone) ?? _engine.Zone;
        var face = new Face(130) { HorizontalAlignment = HorizontalAlignment.Center };
        var name = ClockParts.Text(city?.Name ?? HereName(_engine.Zone), 15, _palette.Text, FontWeights.SemiBold);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 10, 0, 0);
        var label = ClockParts.Text("", 12, _palette.Text2);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        label.Margin = new Thickness(0, 2, 0, 0);
        var time = ClockParts.Text("", 22, _palette.Text, FontWeights.Light);
        var mark = ClockParts.Text("", 13, _palette.Text, FontWeights.Light);
        mark.Margin = new Thickness(3, 4, 0, 0);
        var line = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 4, 0, 0) };
        line.Children.Add(time);
        line.Children.Add(mark);
        var stack = new StackPanel();
        stack.Children.Add(face);
        stack.Children.Add(name);
        stack.Children.Add(label);
        stack.Children.Add(line);
        var card = new Border { Background = _palette.Card, CornerRadius = new CornerRadius(12), Padding = new Thickness(18), Margin = new Thickness(9), Child = stack, Tag = city };
        _live.Add(() =>
        {
            var there = WorldTime.In(zone, _engine.Now);
            face.Show(there.DateTime, WorldTime.Night(there));
            label.Text = city is null ? "Today, this PC" : WorldTime.Label(zone, _engine.Zone, _engine.Now);
            (time.Text, mark.Text) = ClockParts.Split(there.DateTime);
        });
        if (city is null)
            return card;
        var menu = new ContextMenu();
        var remove = new MenuItem { Header = "Remove" };
        remove.Click += (_, _) => RemoveCity(index - 1);
        menu.Items.Add(remove);
        card.ContextMenu = menu;
        // Drag reorders: a card dropped on another takes its place.
        Point? down = null;
        card.MouseLeftButtonDown += (_, e) => down = e.GetPosition(card);
        card.MouseLeftButtonUp += (_, _) => down = null;
        card.MouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed)
                return;
            var at = e.GetPosition(card);
            if (Math.Abs(at.X - start.X) < SystemParameters.MinimumHorizontalDragDistance && Math.Abs(at.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            down = null;
            DragDrop.DoDragDrop(card, new DataObject(typeof(City), city), DragDropEffects.Move);
        };
        card.AllowDrop = true;
        card.Drop += (_, e) =>
        {
            if (e.Data.GetData(typeof(City)) is City dragged)
                MoveCity(dragged, index - 1);
        };
        return card;
    }

    internal void MoveCity(City city, int to)
    {
        var cities = _cities().ToList();
        int from = cities.IndexOf(city);
        if (from < 0 || to < 0 || to >= cities.Count || from == to)
            return;
        cities.RemoveAt(from);
        cities.Insert(to, city);
        _saveCities(cities);
        Build();
    }

    internal void RemoveCity(int index)
    {
        var cities = _cities().ToList();
        if (index < 0 || index >= cities.Count)
            return;
        cities.RemoveAt(index);
        _saveCities(cities);
        Build();
    }

    internal void AddCity(City city)
    {
        var cities = _cities();
        if (!cities.Contains(city))
            _saveCities([.. cities, city]);
        CloseSheet();
        Build();
    }

    // ---------- Sheets ----------

    private Border OpenSheet(string title, double width = 420)
    {
        _overlay.Children.Clear();
        var dim = new Border { Background = _palette.Dim };
        dim.MouseLeftButtonDown += (_, _) => CloseSheet();
        _overlay.Children.Add(dim);
        var stack = new StackPanel();
        stack.Children.Add(ClockParts.Text(title, 15, _palette.Text, FontWeights.SemiBold));
        ((TextBlock)stack.Children[0]).Margin = new Thickness(0, 0, 0, 12);
        var sheet = new Border
        {
            Width = width, Padding = new Thickness(20), CornerRadius = new CornerRadius(12), Background = _palette.Sheet,
            BorderBrush = _palette.SheetLine, BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Child = stack,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 10, Opacity = 0.45, Direction = 270 },
        };
        _overlay.Children.Add(sheet);
        _overlay.Visibility = Visibility.Visible;
        return sheet;
    }

    internal void CloseSheet()
    {
        _overlay.Children.Clear();
        _overlay.Visibility = Visibility.Collapsed;
        Focus();
    }

    internal bool SheetOpen => _overlay.Visibility == Visibility.Visible;

    private StackPanel SheetStack(Border sheet) => (StackPanel)sheet.Child;

    private TextBox Field(string text, double size = 13, TextAlignment align = TextAlignment.Left) => new()
    {
        Text = text, FontSize = size, Foreground = _palette.Text, CaretBrush = _palette.Text, Background = Brushes.Transparent,
        BorderThickness = new Thickness(0), TextAlignment = align, VerticalContentAlignment = VerticalAlignment.Center, FontFamily = ClockParts.Font,
    };

    private Grid SheetRow(string name, UIElement value)
    {
        var row = new Grid { Height = 36 };
        row.Children.Add(new Border { Height = 1, Background = _palette.SheetLine, VerticalAlignment = VerticalAlignment.Bottom });
        row.Children.Add(ClockParts.Text(name, 13, _palette.Text));
        if (value is FrameworkElement element)
        {
            element.HorizontalAlignment = HorizontalAlignment.Right;
            element.VerticalAlignment = VerticalAlignment.Center;
        }
        row.Children.Add(value);
        return row;
    }

    private FlatButton SheetButton(string text, bool go, Action click)
    {
        var accent = TryFindResource("AccentBrush") as Brush ?? ClockPalette.Orange;
        var button = new FlatButton(ClockParts.Text(text, 13, go ? Brushes.White : _palette.Text), text, double.NaN, 28, 7, go ? accent : _palette.Hover, click)
        {
            Padding = new Thickness(16, 0, 16, 0),
            Margin = new Thickness(8, 0, 0, 0),
            Rest = go ? accent : ClockPalette.Segment,
        };
        button.Lit = false;
        return button;
    }

    private StackPanel Buttons(params FlatButton[] buttons)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0) };
        foreach (var button in buttons)
            row.Children.Add(button);
        return row;
    }

    private void CitySheet()
    {
        var sheet = OpenSheet("Add city");
        var stack = SheetStack(sheet);
        var field = Field("", 14);
        field.Height = 32;
        field.Padding = new Thickness(8, 0, 8, 0);
        var box = new Border { Background = ClockPalette.Segment, CornerRadius = new CornerRadius(7), Child = field };
        stack.Children.Add(box);
        var results = new StackPanel { Margin = new Thickness(0, 8, 0, 0) };
        stack.Children.Add(new ScrollViewer { Content = results, MaxHeight = 360, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        void Fill()
        {
            results.Children.Clear();
            foreach (var city in Cities.BuiltIn.Search(field.Text, 12))
            {
                var line = new DockPanel();
                var country = ClockParts.Text(city.Country, 12, _palette.Text2);
                DockPanel.SetDock(country, Dock.Right);
                line.Children.Add(country);
                line.Children.Add(ClockParts.Text(city.Name, 13, _palette.Text));
                results.Children.Add(new FlatButton(line, city.Name, double.NaN, 30, 6, _palette.Hover, () => AddCity(city))
                {
                    Padding = new Thickness(8, 0, 8, 0), HorizontalContentAlignment = HorizontalAlignment.Stretch, Tag = city,
                });
            }
        }
        field.TextChanged += (_, _) => Fill();
        field.KeyDown += (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter && results.Children.OfType<FlatButton>().FirstOrDefault() is { Tag: City first })
                AddCity(first);
        };
        stack.Children.Add(Buttons(SheetButton("Cancel", false, CloseSheet)));
        CityField = field;
        CityResults = results;
        Dispatcher.BeginInvoke(() => field.Focus(), DispatcherPriority.Input);
    }

    internal TextBox? CityField { get; private set; }

    internal StackPanel? CityResults { get; private set; }

    // ---------- Alarms ----------

    private UIElement Alarms()
    {
        var list = new StackPanel();
        foreach (var alarm in _engine.State.Alarms)
            list.Children.Add(AlarmRow(alarm));
        if (list.Children.Count == 0)
        {
            var none = ClockParts.Text("No alarms", 15, _palette.Text2);
            none.HorizontalAlignment = HorizontalAlignment.Center;
            none.Margin = new Thickness(0, 120, 0, 0);
            list.Children.Add(none);
        }
        return new ScrollViewer { Content = list, Padding = new Thickness(28, 12, 28, 12), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private Border AlarmRow(Alarm alarm)
    {
        var dim = alarm.On ? _palette.Text : _palette.Text2;
        var (time, markText) = ClockParts.Split(DateTime.Today.AddHours(alarm.Hour).AddMinutes(alarm.Minute));
        var big = ClockParts.Text(time, 44, dim, FontWeights.ExtraLight, ClockParts.Display);
        var mark = ClockParts.Text(markText, 20, dim, FontWeights.ExtraLight, ClockParts.Display);
        mark.Margin = new Thickness(4, 10, 0, 0);
        var label = new StackPanel { Margin = new Thickness(20, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        label.Children.Add(ClockParts.Text(alarm.Label, 14, dim, FontWeights.Medium));
        label.Children.Add(ClockParts.Text(_engine.RepeatText(alarm), 13, _palette.Text2));
        var left = new StackPanel { Orientation = Orientation.Horizontal };
        left.Children.Add(big);
        left.Children.Add(mark);
        left.Children.Add(label);
        var toggle = new Switch(alarm.On, on => _engine.Toggle(alarm.Id, on)) { HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Grid();
        grid.Children.Add(left);
        grid.Children.Add(toggle);
        var row = new Border { Padding = new Thickness(8, 16, 8, 16), BorderBrush = _palette.Line, BorderThickness = new Thickness(0, 0, 0, 1), Background = Brushes.Transparent, Child = grid, Tag = alarm };
        row.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject source && IsInside(source, toggle))
                return;
            AlarmSheet(alarm);
        };
        var menu = new ContextMenu();
        var delete = new MenuItem { Header = "Delete" };
        delete.Click += (_, _) => _engine.DeleteAlarm(alarm.Id);
        menu.Items.Add(delete);
        row.ContextMenu = menu;
        return row;
    }

    private static bool IsInside(DependencyObject source, DependencyObject container)
    {
        for (var node = source; node is not null; node = VisualTreeHelper.GetParent(node) ?? LogicalTreeHelper.GetParent(node))
            if (node == container)
                return true;
        return false;
    }

    /// <summary>+ or a press on a row: the alarm's time, Label, Repeat, Sound and Snooze, then Cancel or Save.</summary>
    internal void AlarmSheet(Alarm? editing)
    {
        var alarm = editing ?? new Alarm(Guid.NewGuid(), 6, 30) { Label = "Alarm", Days = AlarmDays.Weekdays };
        var sheet = OpenSheet(editing is null ? "New alarm" : "Edit alarm");
        var stack = SheetStack(sheet);
        var time = Field(DateTime.Today.AddHours(alarm.Hour).AddMinutes(alarm.Minute).ToString("t", CultureInfo.CurrentCulture), 52, TextAlignment.Center);
        time.FontWeight = FontWeights.ExtraLight;
        time.FontFamily = ClockParts.Display;
        time.Margin = new Thickness(0, 4, 0, 10);
        stack.Children.Add(time);
        var label = Field(alarm.Label, 13, TextAlignment.Right);
        label.Width = 220;
        label.Foreground = _palette.Text2;
        stack.Children.Add(SheetRow("Label", label));
        var days = alarm.Days;
        var dayRow = new StackPanel { Orientation = Orientation.Horizontal };
        var accent = TryFindResource("AccentBrush") as Brush ?? ClockPalette.Orange;
        DayOfWeek[] order = [DayOfWeek.Sunday, DayOfWeek.Monday, DayOfWeek.Tuesday, DayOfWeek.Wednesday, DayOfWeek.Thursday, DayOfWeek.Friday, DayOfWeek.Saturday];
        foreach (var day in order)
        {
            var flag = ClockEngine.DayFlag(day);
            string letter = CultureInfo.CurrentCulture.DateTimeFormat.GetShortestDayName(day)[..1];
            var text = ClockParts.Text(letter, 11, _palette.Text);
            FlatButton? button = null;
            button = new FlatButton(text, day.ToString(), 26, 26, 13, _palette.Hover, () =>
            {
                days ^= flag;
                Paint();
            })
            { Margin = new Thickness(4, 0, 0, 0) };
            void Paint()
            {
                bool on = (days & flag) != 0;
                button!.Rest = on ? accent : ClockPalette.Segment;
                text.Foreground = on ? Brushes.White : _palette.Text;
                button.Lit = false;
            }
            Paint();
            dayRow.Children.Add(button);
        }
        stack.Children.Add(SheetRow("Repeat", dayRow));
        string sound = alarm.Sound;
        var soundText = ClockParts.Text(ClockSounds.Name(sound) + " ▾", 13, _palette.Text2);
        FlatButton? soundButton = null;
        soundButton = new FlatButton(soundText, "Sound", double.NaN, 26, 6, _palette.Hover, () =>
        {
            var menu = new ContextMenu { PlacementTarget = soundButton, Placement = PlacementMode.Bottom };
            foreach (var name in ClockSounds.All)
            {
                var item = new MenuItem { Header = ClockSounds.Name(name), IsCheckable = true, IsChecked = name == sound };
                item.Click += (_, _) =>
                {
                    sound = name;
                    soundText.Text = ClockSounds.Name(name) + " ▾";
                };
                menu.Items.Add(item);
            }
            menu.IsOpen = true;
        })
        { Padding = new Thickness(8, 0, 4, 0) };
        stack.Children.Add(SheetRow("Sound", soundButton));
        var snooze = new Switch(alarm.Snooze, _ => { });
        stack.Children.Add(SheetRow("Snooze", snooze));
        void Save()
        {
            if (!DateTime.TryParse(time.Text, CultureInfo.CurrentCulture, DateTimeStyles.NoCurrentDateDefault, out var at))
            {
                time.Foreground = ClockPalette.Red;
                return;
            }
            _engine.SaveAlarm(alarm with
            {
                Hour = at.Hour, Minute = at.Minute, Label = string.IsNullOrWhiteSpace(label.Text) ? "Alarm" : label.Text.Trim(),
                Days = days, Sound = sound, Snooze = snooze.On, On = true,
            });
            CloseSheet();
        }
        time.TextChanged += (_, _) => time.Foreground = _palette.Text;
        stack.Children.Add(Buttons(SheetButton("Cancel", false, CloseSheet), SheetButton("Save", true, Save)));
        SaveAlarm = Save;
        AlarmTime = time;
        AlarmLabel = label;
    }

    internal Action? SaveAlarm { get; private set; }

    internal TextBox? AlarmTime { get; private set; }

    internal TextBox? AlarmLabel { get; private set; }

    // ---------- Stopwatch ----------

    private UIElement Stopwatch()
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var big = ClockParts.Digits("00:00.00", 96, _palette.Text);
        big.HorizontalAlignment = HorizontalAlignment.Center;
        big.Margin = new Thickness(0, 24, 0, 18);
        stack.Children.Add(big);
        bool running = _engine.StopwatchRunning;
        bool any = _engine.Elapsed > TimeSpan.Zero;
        var left = new RoundButton(running || !any ? "Lap" : "Reset", running || any ? _palette.Text : _palette.Text2, 84, _palette.Window, () => _engine.LapReset());
        left.IsEnabled = running || any;
        var right = new RoundButton(running ? "Stop" : "Start", running ? ClockPalette.Red : ClockPalette.Green, 84, _palette.Window, () => _engine.StartStop());
        var buttons = new Grid { Width = 84 + 200 + 84 + 20, Margin = new Thickness(0, 0, 0, 18) };
        left.HorizontalAlignment = HorizontalAlignment.Left;
        right.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Children.Add(left);
        buttons.Children.Add(right);
        stack.Children.Add(buttons);
        LapButton = left;
        StartButton = right;
        var laps = new StackPanel { Width = 520 };
        var done = _engine.State.Stopwatch.Laps;
        TimeSpan? best = done.Count >= 2 ? done.Min() : null, worst = done.Count >= 2 ? done.Max() : null;
        TextBlock? current = null;
        if (any)
            laps.Children.Add(LapRow($"Lap {done.Count + 1}", _engine.CurrentLap, _palette.Text, out current));
        for (int i = done.Count - 1; i >= 0; i--)
        {
            var color = done[i] == best ? ClockPalette.Green : done[i] == worst ? ClockPalette.Red : _palette.Text;
            laps.Children.Add(LapRow($"Lap {i + 1}", done[i], color, out _));
        }
        stack.Children.Add(laps);
        _live.Add(() =>
        {
            big.Text = ClockParts.Span(_engine.Elapsed, hundredths: true);
            if (current is not null)
                current.Text = ClockParts.Span(_engine.CurrentLap, hundredths: true);
        });
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    internal RoundButton? LapButton { get; private set; }

    internal RoundButton? StartButton { get; private set; }

    private Border LapRow(string name, TimeSpan time, Brush color, out TextBlock value)
    {
        var grid = new Grid();
        grid.Children.Add(ClockParts.Text(name, 15, color));
        value = ClockParts.Digits(ClockParts.Span(time, hundredths: true), 15, color);
        value.FontWeight = FontWeights.Normal;
        value.FontFamily = ClockParts.Font;
        value.HorizontalAlignment = HorizontalAlignment.Right;
        grid.Children.Add(value);
        return new Border { Padding = new Thickness(4, 9, 4, 9), BorderBrush = _palette.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = grid };
    }

    // ---------- Timers ----------

    private UIElement Timers() => _picking || _engine.State.Timers.Count == 0 ? Picker() : Running();

    private UIElement Picker()
    {
        var stack = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center };
        var columns = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 30, 0, 20) };
        columns.Children.Add(Column("hours", 24, () => Picked.Hours, v => Picked = Picked with { Hours = v }));
        columns.Children.Add(Column("min", 60, () => Picked.Minutes, v => Picked = Picked with { Minutes = v }));
        columns.Children.Add(Column("sec", 60, () => Picked.Seconds, v => Picked = Picked with { Seconds = v }));
        stack.Children.Add(columns);
        _timerLabel = Field("", 13, TextAlignment.Center);
        _timerLabel.Width = 200;
        _timerLabel.Height = 28;
        var hint = ClockParts.Text("Label", 13, _palette.Text2);
        hint.HorizontalAlignment = HorizontalAlignment.Center;
        hint.IsHitTestVisible = false;
        var labelBox = new Grid { Width = 200, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 16) };
        labelBox.Children.Add(new Border { Background = ClockPalette.Segment, CornerRadius = new CornerRadius(7) });
        labelBox.Children.Add(hint);
        labelBox.Children.Add(_timerLabel);
        _timerLabel.TextChanged += (_, _) => hint.Visibility = _timerLabel.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _timerLabel.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) StartPicked(); };
        stack.Children.Add(labelBox);
        var start = new RoundButton("Start", ClockPalette.Green, 84, _palette.Window, StartPicked) { HorizontalAlignment = HorizontalAlignment.Center };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        if (_engine.State.Timers.Count > 0)
            buttons.Children.Add(new RoundButton("Cancel", _palette.Text, 84, _palette.Window, () => { _picking = false; Build(); }) { Margin = new Thickness(0, 0, 80, 0) });
        buttons.Children.Add(start);
        stack.Children.Add(buttons);
        PickStart = start;
        if (_engine.State.Recent.Count > 0)
        {
            var recentTitle = ClockParts.Text("Recent", 12, _palette.Text2);
            recentTitle.HorizontalAlignment = HorizontalAlignment.Center;
            recentTitle.Margin = new Thickness(0, 8, 0, 8);
            stack.Children.Add(recentTitle);
            var recent = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, MaxWidth = 720 };
            foreach (var r in _engine.State.Recent)
            {
                var chip = new FlatButton(ClockParts.Text($"{r.Label} · {ClockParts.Short(r.Duration)}", 13, _palette.Text), r.Label, double.NaN, 34, 17, _palette.Hover, () =>
                {
                    _picking = false;
                    _engine.StartTimer(r.Duration, r.Label);
                })
                { Rest = _palette.Card, Padding = new Thickness(16, 0, 16, 0), Margin = new Thickness(5) };
                chip.Lit = false;
                recent.Children.Add(chip);
            }
            stack.Children.Add(recent);
        }
        return new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    internal RoundButton? PickStart { get; private set; }

    private StackPanel Column(string caption, int count, Func<int> get, Action<int> set)
    {
        var before = ClockParts.Digits("", 30, _palette.Text);
        var value = ClockParts.Digits("", 52, _palette.Text);
        var after = ClockParts.Digits("", 30, _palette.Text);
        foreach (var t in new[] { before, value, after })
            t.HorizontalAlignment = HorizontalAlignment.Center;
        before.Opacity = after.Opacity = 0.25;
        var column = new StackPanel { Margin = new Thickness(20, 0, 20, 0), Background = Brushes.Transparent, Width = 90 };
        column.Children.Add(before);
        column.Children.Add(value);
        column.Children.Add(after);
        var small = ClockParts.Text(caption, 12, _palette.Text2);
        small.HorizontalAlignment = HorizontalAlignment.Center;
        column.Children.Add(small);
        void Paint()
        {
            int v = get();
            before.Text = ((v - 1 + count) % count).ToString("00", CultureInfo.InvariantCulture);
            value.Text = v.ToString("00", CultureInfo.InvariantCulture);
            after.Text = ((v + 1) % count).ToString("00", CultureInfo.InvariantCulture);
        }
        column.MouseWheel += (_, e) =>
        {
            set(((get() + (e.Delta < 0 ? 1 : -1)) % count + count) % count);
            _typed = "";
            Paint();
            e.Handled = true;
        };
        _live.Add(Paint);
        return column;
    }

    /// <summary>A digit typed on the picker: digits fill from the right, as hhmmss (typing 1, 0, 0, 0 is 10 min).</summary>
    internal void TypeDigit(char digit)
    {
        if (_typed.Length >= 6)
            return;
        _typed = (_typed + digit).TrimStart('0');
        Picked = FromTyped(_typed);
        Tick();
    }

    internal void BackspaceDigit()
    {
        if (_typed.Length == 0)
            return;
        _typed = _typed[..^1];
        Picked = FromTyped(_typed);
        Tick();
    }

    private static (int, int, int) FromTyped(string typed)
    {
        string padded = typed.PadLeft(6, '0');
        int h = int.Parse(padded[..2], CultureInfo.InvariantCulture), m = int.Parse(padded[2..4], CultureInfo.InvariantCulture), s = int.Parse(padded[4..], CultureInfo.InvariantCulture);
        return (Math.Min(h, 23), Math.Min(m, 59), Math.Min(s, 59));
    }

    internal void StartPicked()
    {
        var duration = new TimeSpan(Picked.Hours, Picked.Minutes, Picked.Seconds);
        if (duration <= TimeSpan.Zero)
            return;
        _picking = false;
        _typed = "";
        _engine.StartTimer(duration, _timerLabel?.Text);
    }

    private UIElement Running()
    {
        var wrap = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center };
        bool first = true;
        foreach (var timer in _engine.State.Timers.OrderBy(t => _engine.Left(t)))
        {
            wrap.Children.Add(TimerCard(timer, first));
            first = false;
        }
        return new ScrollViewer { Content = wrap, Padding = new Thickness(0, 6, 0, 0), VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
    }

    private StackPanel TimerCard(ClockTimer timer, bool big)
    {
        double size = big ? 300 : 200;
        var ring = new Ring(size, big ? 8 : 10 * 200 / 300.0);
        var label = ClockParts.Text(timer.Label, 14, _palette.Text2);
        var left = ClockParts.Digits("", big ? 60 : 38, _palette.Text);
        var ends = ClockParts.Text("", 13, _palette.Text2);
        ends.Margin = new Thickness(0, 6, 0, 0);
        var middle = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        foreach (var t in new FrameworkElement[] { label, left, ends })
        {
            t.HorizontalAlignment = HorizontalAlignment.Center;
            middle.Children.Add(t);
        }
        var face = new Grid { Width = size, Height = size, Margin = new Thickness(0, 6, 0, 22) };
        face.Children.Add(ring);
        face.Children.Add(middle);
        double button = big ? 84 : 60, font = big ? 16 : 13;
        var cancel = new RoundButton("Cancel", _palette.Text, button, _palette.Window, () => _engine.Cancel(timer.Id), font);
        var pause = timer.Running
            ? new RoundButton("Pause", ClockPalette.Orange, button, _palette.Window, () => _engine.Pause(timer.Id), font)
            : new RoundButton("Resume", ClockPalette.Green, button, _palette.Window, () => _engine.Resume(timer.Id), font);
        var buttons = new Grid { Width = big ? 84 * 2 + 80 + 20 : 60 * 2 + 30 + 20, HorizontalAlignment = HorizontalAlignment.Center };
        cancel.HorizontalAlignment = HorizontalAlignment.Left;
        pause.HorizontalAlignment = HorizontalAlignment.Right;
        buttons.Children.Add(cancel);
        buttons.Children.Add(pause);
        var card = new StackPanel { Margin = new Thickness(30, 0, 30, 20), Tag = timer };
        card.Children.Add(face);
        card.Children.Add(buttons);
        _live.Add(() =>
        {
            if (_engine.State.Timers.FirstOrDefault(t => t.Id == timer.Id) is not { } now)
                return;
            var remaining = _engine.Left(now);
            left.Text = ClockParts.Span(remaining);
            ring.Fraction = remaining.TotalMilliseconds / now.Duration.TotalMilliseconds;
            ends.Text = now.EndsAt is { } end ? "Ends " + _engine.Time(end) : "Paused";
        });
        return card;
    }

    // ---------- Keys ----------

    /// <summary>The window's keys: Ctrl+1–4; Space and L on Stopwatch; digits, Backspace and Enter on the timer picker; Esc closes a sheet.</summary>
    public bool Key(Key key, ModifierKeys modifiers)
    {
        if (key == System.Windows.Input.Key.Escape && SheetOpen)
        {
            CloseSheet();
            return true;
        }
        if (modifiers == ModifierKeys.Control && key is >= System.Windows.Input.Key.D1 and <= System.Windows.Input.Key.D4)
        {
            ShowTab((ClockTab)(key - System.Windows.Input.Key.D1));
            return true;
        }
        if (modifiers != ModifierKeys.None || SheetOpen || Keyboard.FocusedElement is TextBox)
            return false;
        if (_tab == ClockTab.Stopwatch)
        {
            if (key == System.Windows.Input.Key.Space) { _engine.StartStop(); return true; }
            if (key == System.Windows.Input.Key.L && _engine.StopwatchRunning) { _engine.LapReset(); return true; }
        }
        if (_tab == ClockTab.Timers && (_picking || _engine.State.Timers.Count == 0))
        {
            if (key is >= System.Windows.Input.Key.D0 and <= System.Windows.Input.Key.D9) { TypeDigit((char)('0' + (key - System.Windows.Input.Key.D0))); return true; }
            if (key is >= System.Windows.Input.Key.NumPad0 and <= System.Windows.Input.Key.NumPad9) { TypeDigit((char)('0' + (key - System.Windows.Input.Key.NumPad0))); return true; }
            if (key == System.Windows.Input.Key.Back) { BackspaceDigit(); return true; }
            if (key == System.Windows.Input.Key.Enter) { StartPicked(); return true; }
        }
        return false;
    }

    protected override void OnPreviewKeyDown(KeyEventArgs e)
    {
        base.OnPreviewKeyDown(e);
        if (Key(e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers))
            e.Handled = true;
    }
}
