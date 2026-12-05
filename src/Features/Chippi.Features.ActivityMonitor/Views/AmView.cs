// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Shell;
using Chippi.Features.ActivityMonitor.Engine;
using Chippi.UI.Controls;

namespace Chippi.Features.ActivityMonitor.Views;

/// <summary>
/// Activity Monitor's window content, from the mock: the toolbar (End, Info, the tabs, the filter, Search and Windows' caption buttons), the
/// table (sortable, resizable columns, the tree's indent, app icons, Not responding, the UAC shield in its own column), the footer (the tab's
/// totals, a 60 s graph, processes, threads and handles), and End's question and Info's card drawn over it. Draws <see cref="AmModel"/>.
/// </summary>
internal sealed class AmView : Grid
{
    public const double RowHeight = 26, ShieldWidth = 26;

    private readonly AmModel _model;
    private readonly AmPalette _p;
    private readonly Func<string, int, Task<ImageSource?>>? _icon;
    private readonly Dictionary<string, ImageSource?> _icons = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<AmColumn, double> _widths;
    private readonly TextBlock _subtitle;
    private readonly FlatButton _end, _info, _filter;
    private readonly TextBlock _filterText;
    private readonly Dictionary<AmTab, FlatButton> _tabs = [];
    private readonly TextBox _search = new();
    private readonly TextBlock _searchHint;
    private readonly Grid _header = new() { Height = 30 };
    private readonly RowList _list;
    private readonly Grid _footer = new();
    private readonly StackPanel _totals = new(), _counts = new();
    private readonly Canvas _graph = new() { ClipToBounds = true };
    private readonly TextBlock _graphTitle;
    private readonly Grid _overlay = new();
    private readonly LucideIcon _maximizeGlyph;
    private AmEndPlan? _asking;

    // Enter is down (seen going down, not yet up); and it was when the question opened, so its repeats never press a button there.
    private bool _enterDown, _enterHeld;
    private FlatButton? _cancel, _confirm;
    private AmTab _shownTab;
    private int _shownCount = -1;

    public AmView(AmModel model, AmPalette palette, IReadOnlyDictionary<AmColumn, double>? widths = null, Func<string, int, Task<ImageSource?>>? icon = null)
    {
        _model = model;
        _p = palette;
        _icon = icon;
        _widths = new(widths ?? new Dictionary<AmColumn, double>());
        _shownTab = model.Tab;
        Focusable = true;
        FocusVisualStyle = null;
        Background = palette.Window;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(150) });

        // ----- Toolbar -----
        var toolbar = new Grid { Margin = new Thickness(14, 0, 0, 0) };
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        var title = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
        title.Children.Add(Parts.Text("Activity Monitor", 14, palette.Text, FontWeights.SemiBold));
        _subtitle = Parts.Text("", 11, palette.Text2);
        _subtitle.Visibility = Visibility.Collapsed; // only a failure shows here: the filter names itself
        title.Children.Add(_subtitle);
        toolbar.Children.Add(title);
        _end = Chrome(Parts.Button(Parts.Icon(Parts.End, 16, palette.Text2), "End", 32, 28, 7, palette.Hover, () => AskEnd(Shift)));
        _end.ToolTip = "End";
        SetColumn(_end, 1);
        toolbar.Children.Add(_end);
        _info = Chrome(Parts.Button(Parts.Icon(LucideIcons.Info, 16, palette.Text2), "Info", 32, 28, 7, palette.Hover, ShowInfo));
        _info.Margin = new Thickness(10, 0, 0, 0);
        SetColumn(_info, 2);
        toolbar.Children.Add(_info);

        var seg = new Border { Background = palette.Field, CornerRadius = new CornerRadius(8), Padding = new Thickness(2), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var segRow = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var tab in Enum.GetValues<AmTab>())
        {
            var text = Parts.Text(TabName(tab), 12, palette.Text2);
            text.Margin = new Thickness(14, 0, 14, 0); // the flat button's template draws no padding
            var button = Chrome(Parts.Button(text, TabName(tab), double.NaN, 24, 6, palette.Hover, () => _model.SetTab(tab)));
            button.OnBrush = palette.Window;
            button.ToolTip = $"{TabName(tab)} (Ctrl+{(int)tab + 1})";
            _tabs[tab] = button;
            segRow.Children.Add(button);
        }
        seg.Child = segRow;
        SetColumn(seg, 3);
        toolbar.Children.Add(seg);

        _filterText = Parts.Text("", 12, palette.Text);
        var filterContent = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 0) };
        filterContent.Children.Add(_filterText);
        filterContent.Children.Add(new LucideIcon { Data = LucideIcons.ChevronDown, Size = 12, Brush = palette.Text2, Margin = new Thickness(6, 0, 0, 0), IsHitTestVisible = false });
        _filter = Chrome(Parts.Button(filterContent, "Filter", double.NaN, 28, 7, palette.Hover, OpenFilter));
        _filter.Background = palette.Field;
        _filter.HoverBrush = palette.Field;
        _filter.OnBrush = palette.Field;
        _filter.On = true;
        _filter.Margin = new Thickness(0, 0, 10, 0);
        SetColumn(_filter, 4);
        toolbar.Children.Add(_filter);

        var searchRow = new Grid();
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        searchRow.Children.Add(new LucideIcon { Data = LucideIcons.Search, Size = 13, Brush = palette.Text2, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        _searchHint = Parts.Text("Search", 12, palette.Text2);
        _searchHint.IsHitTestVisible = false;
        SetColumn(_searchHint, 1);
        _search.Background = Brushes.Transparent;
        _search.BorderThickness = new Thickness(0);
        _search.Foreground = palette.Text;
        _search.CaretBrush = palette.Text;
        _search.FontFamily = Parts.Font;
        _search.FontSize = 12;
        _search.Padding = new Thickness(0);
        _search.VerticalContentAlignment = VerticalAlignment.Center;
        _search.Template = SearchTemplate();
        AutomationProperties.SetName(_search, "Search");
        _search.TextChanged += (_, _) =>
        {
            _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            _model.SetSearch(_search.Text);
        };
        _search.PreviewKeyDown += OnSearchKey;
        SetColumn(_search, 1);
        searchRow.Children.Add(_searchHint);
        searchRow.Children.Add(_search);
        var searchBox = new Border { Width = 180, Height = 28, CornerRadius = new CornerRadius(7), Background = palette.Field, Padding = new Thickness(8, 0, 8, 0), Child = searchRow, VerticalAlignment = VerticalAlignment.Center };
        WindowChrome.SetIsHitTestVisibleInChrome(searchBox, true);
        WindowChrome.SetIsHitTestVisibleInChrome(_search, true);
        SetColumn(searchBox, 5);
        toolbar.Children.Add(searchBox);

        var captions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
        MinimizeButton = Chrome(Parts.Button(Parts.Icon(LucideIcons.Minus, 14, palette.Text2), "Minimize", 46, 32, 0, palette.Hover, () => Minimize?.Invoke()));
        _maximizeGlyph = Parts.Icon(LucideIcons.Square, 12, palette.Text2);
        MaximizeButton = Chrome(Parts.Button(_maximizeGlyph, "Maximize", 46, 32, 0, palette.Hover, () => Maximize?.Invoke()));
        var closeGlyph = Parts.Icon(LucideIcons.Close, 14, palette.Text2);
        CloseButton = Chrome(Parts.Button(closeGlyph, "Close", 46, 32, 0, palette.Hover, () => Close?.Invoke()));
        CloseButton.HoverBrush = palette.Danger;
        CloseButton.MouseEnter += (_, _) => closeGlyph.Brush = Brushes.White;
        CloseButton.MouseLeave += (_, _) => closeGlyph.Brush = palette.Text2;
        captions.Children.Add(MinimizeButton);
        captions.Children.Add(MaximizeButton);
        captions.Children.Add(CloseButton);
        SetColumn(captions, 6);
        toolbar.Children.Add(captions);
        Children.Add(toolbar);
        Children.Add(Line(0));

        // ----- Table -----
        SetRow(_header, 1);
        Children.Add(_header);
        _list = new RowList(() => new AmRowView(this), Orientation.Vertical, new Thickness(0)) { Background = palette.Window };
        SetRow(_list, 2);
        Children.Add(_list);

        // ----- Footer -----
        _footer.Margin = new Thickness(20, 14, 20, 14);
        _footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        _footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        _footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        _footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(20) });
        _footer.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(260) });
        _footer.Children.Add(_totals);
        _graphTitle = Parts.Text("", 11, palette.Text2, FontWeights.SemiBold);
        _graphTitle.VerticalAlignment = VerticalAlignment.Top;
        _graphTitle.Margin = new Thickness(8, 6, 0, 0);
        var graphBox = new Border { CornerRadius = new CornerRadius(6), Background = palette.GraphBack, ClipToBounds = true, Child = new Grid { Children = { _graph, _graphTitle } } };
        _graph.SizeChanged += (_, _) => DrawGraph();
        SetColumn(graphBox, 2);
        _footer.Children.Add(graphBox);
        SetColumn(_counts, 4);
        _footer.Children.Add(_counts);
        var footerRow = new Grid { Children = { _footer } };
        SetRow(footerRow, 3);
        Children.Add(footerRow);
        var footerLine = Line(3);
        footerLine.VerticalAlignment = VerticalAlignment.Top;
        Children.Add(footerLine);

        SetRow(_overlay, 0);
        SetRowSpan(_overlay, 4);
        Children.Add(_overlay);

        _model.Changed += Redraw;
        FocusManager.SetIsFocusScope(this, true);
        PreviewKeyDown += OnKey;
        PreviewKeyUp += (_, e) =>
        {
            if (e.Key == Key.Enter)
                _enterDown = _enterHeld = false;
        };
        BuildHeader();
        Redraw();
    }

    /// <summary>Stops drawing the model: the window closed, or a theme change built a new view.</summary>
    public void Detach() => _model.Changed -= Redraw;

    public Action? Minimize { get; set; }
    public Action? Maximize { get; set; }
    public Action? Close { get; set; }

    /// <summary>Info's Show in Finder (Explorer while Finder is off).</summary>
    public Action<string>? ShowInFinder { get; set; }

    /// <summary>Reads a process's command line when Info opens.</summary>
    public Func<AmProcess, string?>? CommandLine { get; set; }

    /// <summary>A column was resized: the window saves the widths.</summary>
    public Action<IReadOnlyDictionary<AmColumn, double>>? WidthsChanged { get; set; }

    public FlatButton MinimizeButton { get; }
    public FlatButton MaximizeButton { get; }
    public FlatButton CloseButton { get; }

    internal AmModel Model => _model;

    internal AmPalette Palette => _p;

    /// <summary>The question showing now (tests), or null.</summary>
    internal AmEndPlan? Asking => _asking;

    /// <summary>Info's card shows (tests).</summary>
    internal bool InfoShown { get; private set; }

    internal RowList List => _list;

    internal TextBox SearchBox => _search;

    /// <summary>Bumped when the columns change: a recycled row lays itself out again.</summary>
    internal int LayoutVersion { get; private set; }

    public static string TabName(AmTab tab) => tab switch
    {
        AmTab.Cpu => "CPU",
        AmTab.Memory => "Memory",
        AmTab.Io => "I/O",
        AmTab.Network => "Network",
        _ => "GPU",
    };

    public static string FilterName(AmFilter filter) => filter switch
    {
        AmFilter.Mine => "My processes",
        AmFilter.Apps => "Apps",
        AmFilter.NotResponding => "Not responding",
        _ => "All processes",
    };

    public static string ColumnName(AmColumn column) => column switch
    {
        AmColumn.Name => "Process",
        AmColumn.Cpu => "% CPU",
        AmColumn.CpuTime => "CPU time",
        AmColumn.Threads => "Threads",
        AmColumn.Memory => "Memory",
        AmColumn.Handles => "Handles",
        AmColumn.Reads => "Read",
        AmColumn.Writes => "Written",
        AmColumn.ReadRate => "Read/s",
        AmColumn.WriteRate => "Written/s",
        AmColumn.Connections => "Connections",
        AmColumn.Gpu => "% GPU",
        AmColumn.GpuMemory => "GPU memory",
        AmColumn.Pid => "PID",
        AmColumn.Private => "Private",
        AmColumn.GpuEngine => "Engine",
        AmColumn.Protocol => "Protocol",
        AmColumn.Local => "Local",
        AmColumn.Remote => "Remote",
        AmColumn.State => "State",
        _ => "User",
    };

    public static double DefaultWidth(AmColumn column) => column switch
    {
        AmColumn.Cpu or AmColumn.Gpu or AmColumn.Threads or AmColumn.Pid => 80,
        AmColumn.User => 150,
        AmColumn.GpuMemory => 130,
        AmColumn.GpuEngine => 110,
        AmColumn.Protocol => 90,
        AmColumn.Local => 190,
        AmColumn.Remote => 210,
        AmColumn.State => 120,
        AmColumn.Connections => 110,
        _ => 100,
    };

    /// <summary>A column's width now: as resized, else its default.</summary>
    public double ColumnWidth(AmColumn column) => _widths.TryGetValue(column, out double w) ? w : DefaultWidth(column);

    /// <summary>The columns the table shows: the process, then the tab's.</summary>
    public IReadOnlyList<AmColumn> Columns => [AmColumn.Name, .. AmRules.Columns(_model.Tab)];

    /// <summary>The cell's text, as the table shows it.</summary>
    public static string Cell(AmRow row, AmColumn column) => column switch
    {
        AmColumn.Private => AmRules.Bytes(row.Process.Private),
        AmColumn.GpuEngine => row.Process.GpuEngine ?? "—",
        AmColumn.Protocol or AmColumn.Local or AmColumn.Remote or AmColumn.State => AmRules.Text(row, column) ?? "—",
        _ => Cell(row.Process, column),
    };

    public static string Cell(AmProcess p, AmColumn column) => column switch
    {
        AmColumn.Name => p.Exe,
        AmColumn.Cpu => AmRules.Percent(p.Cpu),
        AmColumn.CpuTime => AmRules.Time(p.CpuTime),
        AmColumn.Threads => p.Threads.ToString("N0", CultureInfo.CurrentCulture),
        AmColumn.Memory => AmRules.Bytes(p.Memory),
        AmColumn.Handles => p.Handles.ToString("N0", CultureInfo.CurrentCulture),
        AmColumn.Reads => AmRules.Bytes(p.Reads),
        AmColumn.Writes => AmRules.Bytes(p.Writes),
        AmColumn.ReadRate => AmRules.Rate(p.ReadRate),
        AmColumn.WriteRate => AmRules.Rate(p.WriteRate),
        AmColumn.Connections => p.Connections.ToString("N0", CultureInfo.CurrentCulture),
        AmColumn.Gpu => AmRules.Percent(p.Gpu),
        AmColumn.GpuMemory => AmRules.Bytes(p.GpuMemory),
        AmColumn.Pid => p.Pid.ToString(CultureInfo.InvariantCulture),
        _ => p.User ?? "—",
    };

    // ----- Drawing -----

    private void Redraw()
    {
        if (_model.Tab != _shownTab)
        {
            _shownTab = _model.Tab;
            BuildHeader();
        }
        else
            MarkSort();
        bool selected = _model.Selected is not null;
        _end.IsEnabled = _model.CanEnd;
        _info.IsEnabled = selected;
        foreach (var (tab, button) in _tabs)
        {
            button.On = tab == _model.Tab;
            if (button.Content is TextBlock text)
            {
                text.Foreground = tab == _model.Tab ? _p.Text : _p.Text2;
                text.FontWeight = tab == _model.Tab ? FontWeights.SemiBold : FontWeights.Normal;
            }
        }
        _filterText.Text = FilterName(_model.Filter);
        _subtitle.Text = _model.Status;
        _subtitle.Foreground = _p.Hung;
        _subtitle.Visibility = _model.Status.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_model.Rows.Count != _shownCount)
        {
            _shownCount = _model.Rows.Count;
            _list.Show(_shownCount);
        }
        foreach (var row in _list.Live)
            row.Refresh();
        DrawFooter();
    }

    private void BuildHeader()
    {
        LayoutVersion++;
        _header.Children.Clear();
        _header.ColumnDefinitions.Clear();
        var columns = Columns;
        for (int i = 0; i < columns.Count; i++)
        {
            var column = columns[i];
            _header.ColumnDefinitions.Add(new ColumnDefinition { Width = column == AmColumn.Name ? new GridLength(1, GridUnitType.Star) : new GridLength(ColumnWidth(column)), MinWidth = column == AmColumn.Name ? 120 : 0 });
            var text = Parts.Text(ColumnName(column), 12, _p.Text2, FontWeights.SemiBold);
            text.HorizontalAlignment = column == AmColumn.Name ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            text.Tag = column;
            var cell = new Border { Background = Brushes.Transparent, Padding = new Thickness(14, 0, 14, 0), Child = text, Cursor = Cursors.Hand, Tag = column };
            AutomationProperties.SetName(cell, ColumnName(column));
            cell.MouseLeftButtonUp += (_, e) =>
            {
                _model.Sort(column);
                e.Handled = true;
            };
            SetColumn(cell, i);
            _header.Children.Add(cell);
            if (column != AmColumn.Name)
                _header.Children.Add(Grip(column, i));
        }
        _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ShieldWidth) });
        _header.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(SystemParameters.VerticalScrollBarWidth) });
        var line = Line(0);
        SetColumnSpan(line, columns.Count + 2);
        _header.Children.Add(line);
        MarkSort();
        _shownCount = -1;
    }

    // A column's left edge drags its width: the numbers sit on the right, so the edge to their left is the one to pull.
    private Thumb Grip(AmColumn column, int index)
    {
        var face = new FrameworkElementFactory(typeof(Border));
        face.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        var grip = new Thumb
        {
            Width = 6, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(-3, 0, 0, 0), Cursor = Cursors.SizeWE,
            Template = new ControlTemplate(typeof(Thumb)) { VisualTree = face },
        };
        AutomationProperties.SetName(grip, $"Resize {ColumnName(column)}");
        grip.DragDelta += (_, e) => Resize(column, ColumnWidth(column) - e.HorizontalChange);
        grip.DragCompleted += (_, _) => WidthsChanged?.Invoke(_widths);
        SetColumn(grip, index);
        return grip;
    }

    /// <summary>Sets a column's width (a drag on its edge), within its limits.</summary>
    internal void Resize(AmColumn column, double width)
    {
        _widths[column] = Math.Clamp(width, ActivityMonitorSettings.MinColumn, ActivityMonitorSettings.MaxColumn);
        int index = ((List<AmColumn>)[.. Columns]).IndexOf(column);
        if (index >= 0)
            _header.ColumnDefinitions[index].Width = new GridLength(_widths[column]);
        LayoutVersion++;
        foreach (var row in _list.Live)
            row.Refresh();
    }

    private void MarkSort()
    {
        foreach (var child in _header.Children)
        {
            if (child is not Border { Child: TextBlock text, Tag: AmColumn column })
                continue;
            bool sorted = column == _model.SortBy;
            text.Foreground = sorted ? _p.Text : _p.Text2;
            text.Text = ColumnName(column) + (sorted ? (_model.Ascending ? " ▴" : " ▾") : "");
        }
    }

    internal ImageSource? IconFor(AmProcess p, Action<ImageSource> loaded)
    {
        if (!p.IsApp || p.Path is not { } path || _icon is null)
            return null;
        if (_icons.TryGetValue(path, out var known))
            return known;
        _icons[path] = null;
        _ = Load();
        return _icons[path]; // an icon already read comes back at once

        async Task Load()
        {
            try
            {
                int pixels = (int)Math.Round(16 * VisualTreeHelper.GetDpi(this).DpiScaleX);
                if (await _icon(path, pixels) is { } icon)
                {
                    _icons[path] = icon;
                    loaded(icon);
                }
            }
            catch (Exception) { /* no icon: the name alone */ }
        }
    }

    private void DrawFooter()
    {
        var t = _model.Last.Totals;
        var all = _model.Last.Processes;
        _totals.Children.Clear();
        static string Pct(double? v) => v is { } x ? AmRules.Percent(x) + "%" : "—";
        switch (_model.Tab)
        {
            case AmTab.Cpu:
                Pair(_totals, "System", Pct(t.CpuSystem));
                Pair(_totals, "User", Pct(t.CpuUser));
                Pair(_totals, "Idle", t.CpuUser is { } u ? Pct(Math.Max(0, 100 - u - (t.CpuSystem ?? 0))) : "—");
                break;
            case AmTab.Memory:
                Pair(_totals, "Used", AmRules.Bytes(t.MemoryUsed));
                Pair(_totals, "Cached", AmRules.Bytes(t.MemoryCached));
                Pair(_totals, "Available", t.MemoryTotal > 0 ? AmRules.Bytes(t.MemoryTotal - Math.Min(t.MemoryUsed, t.MemoryTotal)) : "—");
                break;
            case AmTab.Io:
                Pair(_totals, "Disk read/s", AmRules.Rate(t.DiskRead));
                Pair(_totals, "Disk written/s", AmRules.Rate(t.DiskWrite));
                Pair(_totals, "Busiest", t.BusiestDisk ?? "—");
                break;
            case AmTab.Network:
                Pair(_totals, "All adapters", "");
                Pair(_totals, "Received/s", AmRules.Rate(t.NetReceive));
                Pair(_totals, "Sent/s", AmRules.Rate(t.NetSend));
                Pair(_totals, "Connections", all.Sum(p => p.Connections).ToString("N0", CultureInfo.CurrentCulture));
                break;
            default:
                Pair(_totals, "GPU", Pct(t.GpuLoad));
                Pair(_totals, "Memory", t.GpuMemoryUsed is { } used
                    ? t.GpuMemoryTotal is { } total ? $"{AmRules.Bytes(used)} / {AmRules.Bytes(total)}" : AmRules.Bytes(used)
                    : "—");
                break;
        }
        _counts.Children.Clear();
        Pair(_counts, "Processes", all.Count.ToString("N0", CultureInfo.CurrentCulture));
        Pair(_counts, "Threads", all.Sum(p => (long)p.Threads).ToString("N0", CultureInfo.CurrentCulture));
        Pair(_counts, "Handles", all.Sum(p => (long)p.Handles).ToString("N0", CultureInfo.CurrentCulture));
        _graphTitle.Text = $"{TabName(_model.Tab)} · 60 s";
        DrawGraph();
    }

    private void Pair(StackPanel panel, string label, string value)
    {
        var row = new Grid { Margin = new Thickness(0, 0, 0, 5) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        row.Children.Add(Parts.Text(label, 12, _p.Text2));
        var v = Parts.Text(value, 12, _p.Text);
        v.HorizontalAlignment = HorizontalAlignment.Right;
        SetColumn(v, 1);
        row.Children.Add(v);
        panel.Children.Add(row);
    }

    private void DrawGraph()
    {
        _graph.Children.Clear();
        double w = _graph.ActualWidth, h = _graph.ActualHeight;
        if (w <= 0 || h <= 0)
            return;
        var first = _model.Graph;
        var second = _model.Graph2;
        bool percent = _model.Tab is AmTab.Cpu or AmTab.Memory or AmTab.Gpu;
        double top = percent ? 100 : Math.Max(1024, first.Concat(second).Max(v => v ?? 0) * 1.15);
        if (Series(second, _p.Graph2) is { } b)
            _graph.Children.Add(b);
        if (Series(first, _p.Graph1) is { } a)
            _graph.Children.Add(a);

        Polyline? Series(IReadOnlyList<double?> values, Brush brush)
        {
            if (!values.Any(v => v is not null))
                return null;
            var line = new Polyline { Stroke = brush, StrokeThickness = 1.5, StrokeLineJoin = PenLineJoin.Round };
            double step = w / (AmRules.GraphPoints - 1);
            // The newest point sits at the right edge; older ones step left.
            int offset = AmRules.GraphPoints - values.Count;
            for (int i = 0; i < values.Count; i++)
                if (values[i] is { } v)
                    line.Points.Add(new Point((offset + i) * step, h - 4 - Math.Clamp(v / top, 0, 1) * (h - 26)));
            return line;
        }
    }

    // ----- Input -----

    private static bool Shift => (Keyboard.Modifiers & ModifierKeys.Shift) != 0;

    private void OnKey(object sender, KeyEventArgs e)
    {
        var mods = Keyboard.Modifiers;
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_overlay.Children.Count > 0)
        {
            if (key == Key.Escape)
            {
                HideOverlay();
                e.Handled = true;
            }
            else if (key == Key.Enter && (e.IsRepeat || _enterHeld))
                e.Handled = true; // a held Enter never presses Cancel or End; a fresh one presses the button that has the keyboard (Cancel first)
            else if (key == Key.Enter)
                _enterDown = true;
            return;
        }
        if (key == Key.Enter)
            _enterDown = true;
        if ((mods & ModifierKeys.Control) != 0 && key is >= Key.D1 and <= Key.D5)
        {
            _model.SetTab((AmTab)(key - Key.D1));
            e.Handled = true;
        }
        else if ((mods & ModifierKeys.Control) != 0 && key == Key.F)
        {
            _search.Focus();
            _search.SelectAll();
            e.Handled = true;
        }
        else if ((mods & ModifierKeys.Control) != 0 && key == Key.I && _model.Selected is not null)
        {
            ShowInfo();
            e.Handled = true;
        }
        else if (key == Key.Delete && !_search.IsKeyboardFocusWithin && _model.CanEnd)
        {
            AskEnd((mods & ModifierKeys.Shift) != 0);
            e.Handled = true;
        }
        else if (key is Key.Up or Key.Down && !_search.IsKeyboardFocusWithin)
        {
            Step(key == Key.Down ? 1 : -1);
            e.Handled = true;
        }
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _search.Text.Length > 0)
        {
            _search.Clear();
            e.Handled = true;
        }
        else if (e.Key == Key.Down)
        {
            Focus();
            Step(1);
            e.Handled = true;
        }
    }

    private void Step(int by)
    {
        var rows = _model.Rows;
        if (rows.Count == 0)
            return;
        int at = _model.Selected is { } s ? IndexOf(s) : -1;
        int next = Math.Clamp(at < 0 ? (by > 0 ? 0 : rows.Count - 1) : at + by, 0, rows.Count - 1);
        _model.Select(rows[next].Process);
        _list.Reveal(next * RowHeight, (next + 1) * RowHeight);
    }

    internal int IndexOf(AmProcess p)
    {
        var rows = _model.Rows;
        for (int i = 0; i < rows.Count; i++)
            if (rows[i].Process.Pid == p.Pid && rows[i].Process.StartTime == p.StartTime)
                return i;
        return -1;
    }

    private void OpenFilter()
    {
        var menu = new ContextMenu { PlacementTarget = _filter, Placement = PlacementMode.Bottom };
        foreach (var filter in Enum.GetValues<AmFilter>())
        {
            var item = new MenuItem { Header = FilterName(filter), IsCheckable = true, IsChecked = filter == _model.Filter };
            item.Click += (_, _) => _model.SetFilter(filter);
            menu.Items.Add(item);
        }
        menu.Items.Add(new Separator());
        var tree = new MenuItem { Header = "Process tree", IsCheckable = true, IsChecked = _model.TreeView };
        tree.Click += (_, _) => _model.SetTree(!_model.TreeView);
        menu.Items.Add(tree);
        menu.IsOpen = true;
    }

    // ----- End and Info -----

    /// <summary>End (or Shift+End): the question, with exactly what it would end counted now.</summary>
    internal void AskEnd(bool tree)
    {
        if (_model.PlanEnd(tree) is not { } plan)
            return;
        _asking = plan;
        var card = Card(320);
        var body = (StackPanel)card.Child;
        var question = Parts.Text(plan.Question, 14, _p.AskText, FontWeights.SemiBold);
        question.HorizontalAlignment = HorizontalAlignment.Center;
        question.Margin = new Thickness(0, 0, 0, 14);
        body.Children.Add(question);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var cancel = _cancel = AskButton("Cancel", _p.AskButton, _p.AskText, HideOverlay);
        buttons.Children.Add(cancel);
        var end = _confirm = AskButton("End", _p.Danger, _p.OnDanger, Confirm);
        end.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(end);
        body.Children.Add(buttons);
        _enterHeld = _enterDown;
        ShowOverlay(card);
        // Cancel holds the keyboard, so a stray Enter or Space never ends a process.
        FocusManager.SetFocusedElement(this, cancel);
        cancel.Focus();
    }

    /// <summary>The question's buttons (tests).</summary>
    internal FlatButton? CancelButton => _asking is null ? null : _cancel;

    internal FlatButton? EndButton => _asking is null ? null : _confirm;

    private void Confirm()
    {
        if (_asking is not { } plan)
            return;
        HideOverlay();
        _ = _model.EndAsync(plan);
    }

    /// <summary>Info: path, command line, user, start time, parent, memory and handles, with Show in Finder.</summary>
    internal void ShowInfo()
    {
        if (_model.Selected is not { } p)
            return;
        InfoShown = true;
        var card = Card(460);
        var body = (StackPanel)card.Child;
        var title = Parts.Text(p.Exe, 14, _p.AskText, FontWeights.SemiBold);
        title.Margin = new Thickness(0, 0, 0, 12);
        body.Children.Add(title);
        var parent = _model.Last.Processes.FirstOrDefault(x => AmRules.IsChild(p, x));
        string started = p.StartTime > 0 ? DateTime.FromFileTimeUtc(p.StartTime).ToLocalTime().ToString("g", CultureInfo.CurrentCulture) : "—";
        foreach (var (label, value) in new[]
        {
            ("Path", p.Path ?? "—"),
            ("Command line", CommandLine?.Invoke(p) ?? p.CommandLine ?? "—"),
            ("User", p.User ?? "—"),
            ("Started", started),
            ("Parent", parent is null ? p.ParentPid.ToString(CultureInfo.InvariantCulture) : $"{parent.Exe} ({parent.Pid})"),
            ("Memory", AmRules.Bytes(p.Memory)),
            ("Handles", p.Handles.ToString("N0", CultureInfo.CurrentCulture)),
        })
        {
            var row = new Grid { Margin = new Thickness(0, 0, 0, 6) };
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(110) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            var l = Parts.Text(label, 12, _p.Text2);
            l.VerticalAlignment = VerticalAlignment.Top;
            row.Children.Add(l);
            var v = new TextBox
            {
                Text = value, IsReadOnly = true, BorderThickness = new Thickness(0), Background = Brushes.Transparent, Foreground = _p.AskText,
                FontFamily = Parts.Font, FontSize = 12, TextWrapping = TextWrapping.Wrap, MaxHeight = 64, Padding = new Thickness(0), Template = SearchTemplate(),
            };
            AutomationProperties.SetName(v, label);
            SetColumn(v, 1);
            row.Children.Add(v);
            body.Children.Add(row);
        }
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 8, 0, 0) };
        if (p.Path is { } path)
            buttons.Children.Add(AskButton("Show in Finder", _p.AskButton, _p.AskText, () => { HideOverlay(); ShowInFinder?.Invoke(path); }));
        var close = AskButton("Close", _p.AskButton, _p.AskText, HideOverlay);
        close.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(close);
        body.Children.Add(buttons);
        ShowOverlay(card);
    }

    private Border Card(double width) => new()
    {
        Width = width,
        Padding = new Thickness(18),
        CornerRadius = new CornerRadius(12),
        Background = _p.Ask,
        BorderBrush = _p.AskEdge,
        BorderThickness = new Thickness(1),
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Center,
        Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 12, Direction = 270, Opacity = 0.4 },
        Child = new StackPanel(),
    };

    private FlatButton AskButton(string text, Brush back, Brush ink, Action click)
    {
        var label = Parts.Text(text, 13, ink);
        label.Margin = new Thickness(16, 0, 16, 0);
        var button = Parts.Button(label, text, double.NaN, 28, 7, back, click);
        button.OnBrush = back;
        button.On = true;
        button.Focusable = true;
        button.FocusVisualStyle = FocusRing;
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    private static readonly Style FocusRing = MakeFocusRing();

    private static Style MakeFocusRing()
    {
        var ring = new FrameworkElementFactory(typeof(Rectangle));
        ring.SetValue(Shape.StrokeProperty, new SolidColorBrush(Color.FromRgb(0x7C, 0x5C, 0xFF)));
        ring.SetValue(Shape.StrokeThicknessProperty, 2.0);
        ring.SetValue(Rectangle.RadiusXProperty, 8.0);
        ring.SetValue(Rectangle.RadiusYProperty, 8.0);
        ring.SetValue(MarginProperty, new Thickness(-2));
        var style = new Style(typeof(Control));
        style.Setters.Add(new Setter(Control.TemplateProperty, new ControlTemplate(typeof(Control)) { VisualTree = ring }));
        style.Seal();
        return style;
    }

    private void ShowOverlay(Border card)
    {
        _overlay.Children.Clear();
        var dim = new Border { Background = _p.Dim };
        dim.MouseLeftButtonDown += (_, e) => { HideOverlay(); e.Handled = true; };
        WindowChrome.SetIsHitTestVisibleInChrome(dim, true);
        _overlay.Children.Add(dim);
        _overlay.Children.Add(card);
        Focus();
    }

    internal void HideOverlay()
    {
        _overlay.Children.Clear();
        _asking = null;
        InfoShown = false;
        Focus();
    }

    // ----- Helpers -----

    public void ShowMaximized(bool maximized)
    {
        _maximizeGlyph.Data = maximized ? Parts.Restore : LucideIcons.Square;
        string name = maximized ? "Restore" : "Maximize";
        AutomationProperties.SetName(MaximizeButton, name);
        MaximizeButton.ToolTip = name;
    }

    private Border Line(int row)
    {
        var line = new Border { Height = 1, Background = _p.Line, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        SetRow(line, row);
        return line;
    }

    private static FlatButton Chrome(FlatButton button)
    {
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    // A bare text box: its text and caret, nothing around them.
    private static ControlTemplate SearchTemplate()
    {
        var host = new FrameworkElementFactory(typeof(ScrollViewer), "PART_ContentHost");
        host.SetValue(ScrollViewer.HorizontalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(ScrollViewer.VerticalScrollBarVisibilityProperty, ScrollBarVisibility.Hidden);
        host.SetValue(VerticalAlignmentProperty, VerticalAlignment.Center);
        return new ControlTemplate(typeof(TextBox)) { VisualTree = host };
    }
}

/// <summary>One table row, recycled as the table scrolls: the process's cells in the tab's columns.</summary>
internal sealed class AmRowView : Grid, IRow
{
    private readonly AmView _view;
    private readonly List<TextBlock> _cells = [];
    private readonly Border _indent = new();
    private readonly Image _image = new() { Width = 16, Height = 16, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hung;
    private readonly UacShield _shield = new(13) { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private int _index = -1, _layout = -1;
    private IReadOnlyList<AmColumn> _columns = [];

    public AmRowView(AmView view)
    {
        _view = view;
        Height = AmView.RowHeight;
        _hung = Parts.Text("Not responding", 11, view.Palette.Hung, FontWeights.SemiBold);
        _hung.Margin = new Thickness(6, 0, 0, 0);
        RenderOptions.SetBitmapScalingMode(_image, BitmapScalingMode.HighQuality);
        MouseLeftButtonDown += OnDown;
    }

    public void Bind(int index)
    {
        _index = index;
        Refresh();
    }

    public void Refresh()
    {
        if (_layout != _view.LayoutVersion)
            LayOut();
        var rows = _view.Model.Rows;
        if (_index < 0 || _index >= rows.Count)
            return;
        var row = rows[_index];
        var p = row.Process;
        var palette = _view.Palette;
        bool selected = _view.Model.Selected is { } s && s.Pid == p.Pid && s.StartTime == p.StartTime;
        Background = selected ? palette.Sel : _index % 2 == 1 ? palette.Stripe : Brushes.Transparent;
        _indent.Width = row.Depth * 16;
        for (int i = 0; i < _columns.Count; i++)
            _cells[i].Text = AmView.Cell(row, _columns[i]);
        _cells[0].ToolTip = p.Name != p.Exe ? p.Name : null;
        _hung.Visibility = p.Hung ? Visibility.Visible : Visibility.Collapsed;
        _shield.Visibility = p.Admin && !p.Protected ? Visibility.Visible : Visibility.Hidden;
        int pid = p.Pid;
        _image.Source = _view.IconFor(p, icon =>
        {
            if (_index >= 0 && _index < _view.Model.Rows.Count && _view.Model.Rows[_index].Process.Pid == pid)
            {
                _image.Source = icon;
                _image.Visibility = Visibility.Visible;
            }
        });
        _image.Visibility = _image.Source is null ? Visibility.Collapsed : Visibility.Visible;
        AutomationProperties.SetName(this, p.Exe);
    }

    private void LayOut()
    {
        _layout = _view.LayoutVersion;
        Children.Clear();
        ColumnDefinitions.Clear();
        _cells.Clear();
        _columns = _view.Columns;
        for (int i = 0; i < _columns.Count; i++)
        {
            var column = _columns[i];
            ColumnDefinitions.Add(new ColumnDefinition { Width = column == AmColumn.Name ? new GridLength(1, GridUnitType.Star) : new GridLength(_view.ColumnWidth(column)), MinWidth = column == AmColumn.Name ? 120 : 0 });
            var text = Parts.Text("", 13, _view.Palette.Text);
            text.Margin = new Thickness(14, 0, 14, 0);
            _cells.Add(text);
            if (column == AmColumn.Name)
            {
                text.Margin = new Thickness(0);
                text.TextTrimming = TextTrimming.CharacterEllipsis;
                var name = new DockPanel { Margin = new Thickness(14, 0, 14, 0), LastChildFill = false };
                DockPanel.SetDock(_indent, Dock.Left);
                DockPanel.SetDock(_image, Dock.Left);
                DockPanel.SetDock(text, Dock.Left);
                DockPanel.SetDock(_hung, Dock.Left);
                (_indent.Parent as Panel)?.Children.Clear();
                name.Children.Add(_indent);
                name.Children.Add(_image);
                name.Children.Add(text);
                name.Children.Add(_hung);
                Children.Add(name);
            }
            else
            {
                text.HorizontalAlignment = HorizontalAlignment.Right;
                text.TextAlignment = TextAlignment.Right;
                SetColumn(text, i);
                Children.Add(text);
            }
        }
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(AmView.ShieldWidth) });
        SetColumn(_shield, _columns.Count);
        Children.Add(_shield);
    }

    private void OnDown(object sender, MouseButtonEventArgs e)
    {
        var rows = _view.Model.Rows;
        if (_index < 0 || _index >= rows.Count)
            return;
        _view.Model.Select(rows[_index].Process);
        _view.Focus();
        if (e.ClickCount == 2)
            _view.ShowInfo();
        e.Handled = true;
    }
}
