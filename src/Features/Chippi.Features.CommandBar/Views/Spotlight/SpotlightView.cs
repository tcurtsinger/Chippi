// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Automation.Peers;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using Chippi.Core.Diagnostics;
using Chippi.Features.CommandBar.Search;
using Chippi.UI.Controls;

namespace Chippi.Features.CommandBar.Views.Spotlight;

/// <summary>Spotlight's modes: a temporary filter over Search's kinds (Ctrl+1 to Ctrl+4).</summary>
internal enum SpotlightMode { All, Apps, Files, Actions, Clipboard }

/// <summary>One of the preview's buttons: the selection's own verb first, then Run as admin and Show in Finder.</summary>
internal sealed record SpotlightAction(string Name, Func<Task> Run, bool Primary = false, bool Reveals = false);

/// <summary>
/// Spotlight's content (Shared/spotlight-launchpad-brief.md): the 52-tall field, the mode chips, the results under small
/// headings on the left (a grid of apps in the Apps mode) and the selection's preview on the right, then the keys. It
/// runs Search's own engine. Built without a window, so the tests and the shots lay it out offscreen.
/// </summary>
internal sealed class SpotlightView : UserControl
{
    public const double Width680 = 680, AppsWidth = 760, ListWidth = 300, RowHeight = 34, Radius = 26;
    private const int GridColumns = 7;
    private const int FileCount = 8;

    private readonly CommandBarModule _module;
    private SpotlightPalette _palette;
    private readonly Border _frame = new() { CornerRadius = new CornerRadius(Radius), BorderThickness = new Thickness(1), ClipToBounds = true };
    private readonly TextBox _field = new();
    private readonly TextBlock _placeholder = new() { FontSize = 22, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.45 };
    private readonly LucideIcon _fieldGlyph = new() { Size = 22, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.75 };
    private readonly StackPanel _chips = new() { Orientation = Orientation.Horizontal, Margin = new Thickness(14, 0, 14, 10) };
    private readonly Border _body = new() { BorderThickness = new Thickness(0, 1, 0, 0) };
    private readonly Grid _bodyGrid = new();
    private readonly StackPanel _list = new() { Margin = new Thickness(6) };
    private readonly ScrollViewer _listScroll = new() { VerticalScrollBarVisibility = ScrollBarVisibility.Hidden, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, MaxHeight = 420, Focusable = false };
    private readonly Border _listEdge = new() { BorderThickness = new Thickness(0, 0, 1, 0) };
    private readonly StackPanel _preview = new() { Margin = new Thickness(24, 28, 24, 24), HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly Border _foot = new() { BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(16, 8, 16, 8) };
    private readonly StackPanel _keys = new() { Orientation = Orientation.Horizontal };
    private readonly TextBlock _status = new() { FontSize = 11, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _empty = new() { FontSize = 13, Margin = new Thickness(18, 14, 18, 16), Visibility = Visibility.Collapsed };
    private readonly DispatcherTimer _filesTimer;
    private readonly List<(Result Result, FrameworkElement Element)> _rows = [];
    private readonly List<Button> _actionButtons = [];
    private IReadOnlyList<ResultGroup> _groups = [];
    private IReadOnlyList<OpenWindow> _windows = [];
    private IReadOnlyList<FoundFile> _files = [];
    private IReadOnlyList<SpotlightAction> _actions = [];
    private string _filesFor = "";
    private CancellationTokenSource? _finding;
    private CancellationTokenSource? _previewing;
    private Action? _appsChanged;
    private IPc? _subscribed;
    private int _selected;
    private bool _deliberate;
    private bool _searchingFiles, _filesUnavailable;
    private long _query;
    private string? _running;
    private long _run; // the running action's own number: a new query doesn't release it, its end does
    private string? _failure;
    private Point? _pointer;
    private bool _changing;

    public SpotlightView(CommandBarModule module, SpotlightPalette palette)
    {
        _module = module;
        _palette = palette;
        _filesTimer = new DispatcherTimer(CommandBarPage.FilesAfter, DispatcherPriority.Input, (_, _) => FindFiles(), Dispatcher) { IsEnabled = false };

        _field.FontSize = 22;
        _field.BorderThickness = new Thickness(0);
        _field.Background = Brushes.Transparent;
        _field.VerticalContentAlignment = VerticalAlignment.Center;
        _field.Padding = new Thickness(0);
        _field.FocusVisualStyle = null;
        AutomationProperties.SetName(_field, "Spotlight Search");
        _field.TextChanged += (_, _) => Typed();

        var fieldText = new Grid { Children = { _placeholder, _field } };
        var field = new Grid { Height = 52, Margin = new Thickness(18, 0, 18, 0) };
        field.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        field.ColumnDefinitions.Add(new ColumnDefinition());
        _fieldGlyph.Margin = new Thickness(0, 0, 12, 0);
        field.Children.Add(_fieldGlyph);
        Grid.SetColumn(fieldText, 1);
        field.Children.Add(fieldText);

        _listScroll.Content = _list;
        _listEdge.Child = _listScroll;
        _bodyGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(ListWidth) });
        _bodyGrid.ColumnDefinitions.Add(new ColumnDefinition());
        _bodyGrid.Children.Add(_listEdge);
        Grid.SetColumn(_preview, 1);
        _bodyGrid.Children.Add(_preview);
        _body.Child = new StackPanel { Children = { _bodyGrid, _empty } };

        var foot = new Grid();
        foot.ColumnDefinitions.Add(new ColumnDefinition());
        foot.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        foot.Children.Add(_keys);
        Grid.SetColumn(_status, 1);
        foot.Children.Add(_status);
        _foot.Child = foot;
        AutomationProperties.SetLiveSetting(_status, AutomationLiveSetting.Polite);

        _frame.Child = new StackPanel { Children = { field, _chips, _body, _foot } };
        Content = _frame;
        HorizontalAlignment = HorizontalAlignment.Center;
        VerticalAlignment = VerticalAlignment.Top;
        PreviewKeyDown += OnKey;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);
        SetPalette(palette);
    }

    /// <summary>A row ran, or Esc: the window hides. True when the app that was in front should get the keyboard back.</summary>
    public event Action<bool>? Done;

    public TextBox Field => _field;

    public SpotlightMode Mode { get; private set; }

    public bool IsActive { get; private set; }

    /// <summary>The rows showing, top first, as their headings group them (tests).</summary>
    internal IReadOnlyList<ResultGroup> Groups => _groups;

    internal IReadOnlyList<Result> Shown => [.. _rows.Select(r => r.Result)];

    internal Result? Selected => _selected < _rows.Count ? _rows[_selected].Result : null;

    internal IReadOnlyList<SpotlightAction> Actions => _actions;

    internal string StatusText => _status.Text;

    /// <summary>The preview's text, top to bottom (tests).</summary>
    internal IEnumerable<string> PreviewTexts => _preview.Children.OfType<FrameworkElement>().SelectMany(Texts);

    /// <summary>The modifier keys down; tests stand in for the real keyboard.</summary>
    internal Func<ModifierKeys> Modifiers { get; set; } = () => Keyboard.Modifiers;

    /// <summary>The clock the preview's dates read ("Today 09:12"); tests hold it.</summary>
    internal Func<DateTime> Now { get; set; } = () => DateTime.Now;

    /// <summary>The width it lays out at: 760 in the Apps mode, else 680.</summary>
    public double FrameWidth => Mode == SpotlightMode.Apps ? AppsWidth : Width680;

    public void SetPalette(SpotlightPalette palette)
    {
        _palette = palette;
        _frame.Background = palette.Glass;
        _frame.BorderBrush = palette.Edge;
        _field.Foreground = palette.Ink;
        _field.CaretBrush = palette.Caret;
        _field.SelectionBrush = palette.Caret;
        _placeholder.Foreground = palette.Ink;
        _fieldGlyph.Brush = palette.Ink;
        _body.BorderBrush = palette.Line;
        _listEdge.BorderBrush = palette.Line;
        _foot.BorderBrush = palette.Line;
        _status.Foreground = palette.Ink2;
        _empty.Foreground = palette.Ink2;
        if (IsActive)
            Render();
    }

    /// <summary>Each open starts in All on the empty field (or <paramref name="text"/>), with the windows open now.</summary>
    public void Open(string? text = null)
    {
        Close();
        IsActive = true;
        _changing = true;
        Mode = SpotlightMode.All;
        _changing = false;
        _failure = null;
        _files = [];
        _filesFor = "";
        _filesUnavailable = false;
        _pointer = null;
        try { _windows = _module.Pc?.Windows() ?? []; }
        catch (Exception ex)
        {
            Log.Warn("Spotlight: listing the windows failed", ex);
            _windows = [];
        }
        if (_module.Pc is { } pc)
        {
            pc.RefreshApps();
            _subscribed = pc;
            _appsChanged = () => Dispatcher.BeginInvoke(() => { if (IsActive) Refresh(); });
            pc.AppsChanged += _appsChanged;
        }
        string start = text ?? "";
        if (_field.Text != start)
        {
            _field.Text = start; // refreshes
            _field.CaretIndex = start.Length;
        }
        else
            Typed();
    }

    /// <summary>The window hid: work from this visit stops.</summary>
    public void Close()
    {
        IsActive = false;
        _query++;
        _running = null;
        CancelFiles();
        _previewing?.Cancel();
        _previewing = null;
        if (_subscribed is { } pc && _appsChanged is { } changed)
            pc.AppsChanged -= changed;
        _subscribed = null;
        _appsChanged = null;
    }

    /// <summary>Puts <paramref name="text"/> in the field, as if typed (Find port, from Search).</summary>
    public void Type(string text)
    {
        _field.Text = text;
        _field.CaretIndex = text.Length;
    }

    public void SetMode(SpotlightMode mode)
    {
        if (!_module.Settings.SpotlightModes && mode != SpotlightMode.All)
            return;
        if (Mode == mode)
            return;
        Mode = mode;
        _deliberate = false;
        _files = [];
        _filesFor = "";
        Typed();
    }

    private static IReadOnlySet<ResultSwitch>? Kinds(SpotlightMode mode) => mode switch
    {
        SpotlightMode.Apps => new HashSet<ResultSwitch> { ResultSwitch.Apps },
        SpotlightMode.Files => new HashSet<ResultSwitch> { ResultSwitch.Files },
        SpotlightMode.Actions => new HashSet<ResultSwitch> { ResultSwitch.Chippi, ResultSwitch.Settings },
        SpotlightMode.Clipboard => new HashSet<ResultSwitch> { ResultSwitch.Clipboard },
        _ => null,
    };

    private bool FilesWanted => Mode is SpotlightMode.All or SpotlightMode.Files
        && !_module.Settings.Off.Contains(ResultSwitch.Files) && _field.Text.Trim().Length >= 2;

    private void Typed()
    {
        if (!IsActive || _changing)
            return;
        _query++;
        _failure = null;
        _filesUnavailable = false;
        CancelFiles();
        _searchingFiles = FilesWanted;
        Refresh(keepSelection: false);
        if (_searchingFiles)
            _filesTimer.Start();
    }

    private void CancelFiles()
    {
        _filesTimer.Stop();
        var finding = Interlocked.Exchange(ref _finding, null);
        try { finding?.Cancel(); }
        catch (ObjectDisposedException) { }
    }

    /// <summary>Asks Windows Search, as the page does, once typing pauses.</summary>
    internal async void FindFiles()
    {
        CancelFiles();
        if (!IsActive || _module.Pc is not { } pc || !FilesWanted)
            return;
        string text = _field.Text.Trim();
        long query = _query;
        using var finding = new CancellationTokenSource();
        _finding = finding;
        _searchingFiles = true;
        RenderStatus();
        try
        {
            var files = await pc.FindFilesAsync(text, FileCount, finding.Token);
            if (finding.IsCancellationRequested || query != _query)
                return;
            _files = files;
            _filesFor = text;
            _searchingFiles = false;
            Refresh();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !finding.IsCancellationRequested)
        {
            if (finding.IsCancellationRequested || query != _query)
                return;
            Log.Warn("Spotlight: finding files failed", ex);
            _searchingFiles = false;
            _filesUnavailable = true;
            Render();
        }
        catch (OperationCanceledException) { }
        finally
        {
            if (ReferenceEquals(_finding, finding))
                _finding = null;
        }
    }

    /// <summary>Reads the groups again; a row picked with the keys or the pointer stays picked.</summary>
    internal void Refresh(bool keepSelection = true)
    {
        if (_module.Search is not { } search)
            return;
        if (!keepSelection)
            _deliberate = false;
        string? selected = _deliberate ? Selected?.Key : null;
        string text = _field.Text.Trim();
        _groups = search.Groups(text, _windows, _filesFor == text ? _files : [], Kinds(Mode));
        var flat = _groups.SelectMany(g => g.Rows).ToList();
        int at = selected is null ? -1 : flat.FindIndex(r => r.Key == selected);
        _selected = at >= 0 ? at : 0;
        Render();
    }

    // ----- Drawing -----

    private void Render()
    {
        bool apps = Mode == SpotlightMode.Apps;
        bool preview = _module.Settings.SpotlightPreview && !apps;
        _placeholder.Text = apps ? "Applications" : "Spotlight Search";
        _placeholder.Visibility = _field.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        _fieldGlyph.Data = LucideIcons.Get(apps ? nameof(LucideIcons.LayoutGrid) : nameof(LucideIcons.Search));
        Width = FrameWidth;
        RenderChips();

        _rows.Clear();
        _list.Children.Clear();
        if (apps)
            RenderGrid();
        else
        {
            foreach (var group in _groups)
            {
                _list.Children.Add(Heading(group.Title));
                foreach (var result in group.Rows)
                {
                    var row = Row(result, group.Title, _rows.Count);
                    _rows.Add((result, row));
                    _list.Children.Add(row);
                }
            }
        }
        _bodyGrid.ColumnDefinitions[0].Width = preview ? new GridLength(ListWidth) : new GridLength(1, GridUnitType.Star);
        _bodyGrid.ColumnDefinitions[1].Width = preview ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        _listEdge.BorderThickness = new Thickness(0, 0, preview ? 1 : 0, 0);
        _preview.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
        _bodyGrid.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        _empty.Text = _field.Text.Trim().Length > 0 && !_searchingFiles ? "No results" : "";
        _empty.Visibility = _rows.Count == 0 && _empty.Text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        _body.Visibility = _rows.Count > 0 || _empty.Visibility == Visibility.Visible ? Visibility.Visible : Visibility.Collapsed;
        _foot.Visibility = _rows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateSelection();
    }

    private void RenderChips()
    {
        _chips.Children.Clear();
        _chips.Visibility = _module.Settings.SpotlightModes ? Visibility.Visible : Visibility.Collapsed;
        if (!_module.Settings.SpotlightModes)
            return;
        foreach (var mode in Enum.GetValues<SpotlightMode>())
        {
            bool on = mode == Mode;
            var line = new StackPanel { Orientation = Orientation.Horizontal };
            line.Children.Add(Text(mode.ToString(), 12, on ? _palette.OnAccent : _palette.Ink, on ? FontWeights.SemiBold : FontWeights.Normal));
            if (mode != SpotlightMode.All)
            {
                var key = Keycap($"Ctrl {(int)mode}", on ? _palette.OnAccent : _palette.Ink2);
                key.Margin = new Thickness(6, 0, 0, 0);
                line.Children.Add(key);
            }
            var chip = new Border
            {
                Child = line, CornerRadius = new CornerRadius(10), Padding = new Thickness(10, 3, 10, 3), Margin = new Thickness(0, 0, 6, 0),
                Background = on ? _palette.Accent : _palette.Chip, Cursor = Cursors.Hand,
            };
            AutomationProperties.SetName(chip, mode.ToString());
            AutomationProperties.SetItemStatus(chip, on ? "Selected" : "");
            var chosen = mode;
            chip.MouseLeftButtonUp += (_, e) =>
            {
                SetMode(chosen);
                _field.Focus();
                e.Handled = true;
            };
            _chips.Children.Add(chip);
        }
    }

    private TextBlock Heading(string title)
    {
        var heading = Text(title, 11, _palette.Ink, FontWeights.SemiBold);
        heading.Opacity = 0.55;
        heading.Margin = new Thickness(10, 8, 10, 4);
        return heading;
    }

    /// <summary>What a row says at its right: what tells it apart, never its kind again under that kind's heading.</summary>
    internal static string Detail(Result result, string heading) => result.Kind switch
    {
        ResultKind.App => heading == "Apps" || heading == "Applications" ? "" : "App",
        ResultKind.Settings => SettingsPages.SectionOf(result.Key["settings:".Length..]),
        ResultKind.Clipboard => result.Detail.StartsWith("Copied ", StringComparison.Ordinal) ? Capital(result.Detail["Copied ".Length..]) : result.Detail,
        ResultKind.Emoji => "",
        ResultKind.Chippi or ResultKind.Value when result.Detail == "Chippi" => heading == "Chippi" ? "" : "Chippi",
        _ => result.Detail,
    };

    private static string Capital(string text) => text.Length == 0 ? text : char.ToUpper(text[0], System.Globalization.CultureInfo.CurrentCulture) + text[1..];

    private FrameworkElement Row(Result result, string heading, int index)
    {
        var line = new Grid();
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        line.ColumnDefinitions.Add(new ColumnDefinition());
        line.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var lead = Lead(result, 22);
        lead.Margin = new Thickness(0, 0, 10, 0);
        line.Children.Add(lead);
        var name = Text(result.Name, 13, _palette.Ink);
        Grid.SetColumn(name, 1);
        line.Children.Add(name);
        string detail = Detail(result, heading);
        var small = Text(detail, 11, _palette.Ink);
        small.Opacity = 0.5;
        small.Margin = new Thickness(8, 0, 0, 0);
        small.MaxWidth = 120;
        if (detail.Length == 0)
            small.Visibility = Visibility.Collapsed;
        Grid.SetColumn(small, 2);
        line.Children.Add(small);
        var row = new Border { Height = RowHeight, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(8), Child = line, Background = Brushes.Transparent, Tag = (name, small) };
        row.ToolTip = result.FullPath;
        AutomationProperties.SetName(row, $"{result.Name}{(detail.Length > 0 ? ", " + detail : "")}");
        Hook(row, index);
        return row;
    }

    private void RenderGrid()
    {
        var grid = new UniformGrid { Columns = GridColumns, Margin = new Thickness(10, 6, 10, 10) };
        foreach (var result in _groups.SelectMany(g => g.Rows))
        {
            var icon = Lead(result, 52);
            icon.HorizontalAlignment = HorizontalAlignment.Center;
            var name = Text(result.Name, 11.5, _palette.Ink);
            name.HorizontalAlignment = HorizontalAlignment.Center;
            name.MaxWidth = 88;
            name.Margin = new Thickness(0, 5, 0, 0);
            var cell = new Border
            {
                Child = new StackPanel { Children = { icon, name } }, Padding = new Thickness(2, 8, 2, 8), CornerRadius = new CornerRadius(12),
                Margin = new Thickness(2, 4, 2, 4), Background = Brushes.Transparent, ToolTip = result.Name,
            };
            AutomationProperties.SetName(cell, result.Name);
            Hook(cell, _rows.Count);
            _rows.Add((result, cell));
            grid.Children.Add(cell);
        }
        _list.Children.Add(grid);
    }

    private void Hook(Border element, int index)
    {
        element.MouseMove += (_, e) =>
        {
            // Only a pointer that moved selects: results changing under a still pointer leave the selection alone.
            var at = e.GetPosition(this);
            if (_pointer == at)
                return;
            _pointer = at;
            Select(index);
        };
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (index < _rows.Count)
                _ = RunAsync(PrimaryOf(_rows[index].Result), _rows[index].Result);
            e.Handled = true;
        };
    }

    private void Select(int index)
    {
        if (_running is not null || index < 0 || index >= _rows.Count)
            return;
        _deliberate = true;
        if (index == _selected)
            return;
        _selected = index;
        _failure = null;
        UpdateSelection();
    }

    private void UpdateSelection()
    {
        bool grid = Mode == SpotlightMode.Apps;
        for (int i = 0; i < _rows.Count; i++)
        {
            var element = (Border)_rows[i].Element;
            bool on = i == _selected;
            element.Background = on ? (grid ? _palette.Button : _palette.Accent) : Brushes.Transparent;
            if (!grid && element.Tag is (TextBlock name, TextBlock small))
            {
                name.Foreground = on ? _palette.OnAccent : _palette.Ink;
                small.Foreground = on ? _palette.OnAccent : _palette.Ink;
                small.Opacity = on ? 0.75 : 0.5;
            }
            AutomationProperties.SetItemStatus(element, on ? "Selected" : "");
        }
        if (_selected < _rows.Count)
            _rows[_selected].Element.BringIntoView();
        RenderPreview();
        RenderKeys();
        RenderStatus();
        Announce();
    }

    private void Announce()
    {
        string help = Selected is { } result ? $"{result.Name}, {_selected + 1} of {_rows.Count}" : _status.Text;
        if (AutomationProperties.GetHelpText(_field) == help)
            return;
        AutomationProperties.SetHelpText(_field, help);
        UIElementAutomationPeer.FromElement(_field)?.RaiseNotificationEvent(AutomationNotificationKind.Other, AutomationNotificationProcessing.MostRecent, help, "Spotlight selection");
    }

    // ----- The preview -----

    /// <summary>The selection's buttons: its verb, then Run as admin (never for a Store app) and Show in Finder.</summary>
    internal IReadOnlyList<SpotlightAction> ActionsOf(Result result)
    {
        var actions = new List<SpotlightAction>();
        if (!result.TextOnly)
            actions.Add(PrimaryOf(result));
        if (result.App is { } parsing && _module.Pc is { } pc)
        {
            var app = new StartApp(result.Name, parsing);
            if (!app.IsStore)
                actions.Add(new SpotlightAction("Run as admin", () => { pc.RunAsAdmin(app); return Task.CompletedTask; }));
            if (pc.AppFile(app) is { } file)
                actions.Add(new SpotlightAction("Show in Finder", () => _module.Reveal(file), Reveals: true));
        }
        else if (result.Kind == ResultKind.File && result.FullPath is { } path)
            actions.Add(new SpotlightAction("Show in Finder", () => _module.Reveal(path), Reveals: true));
        return actions;
    }

    private static SpotlightAction PrimaryOf(Result result) => new(result.Verb, result.Run, Primary: true);

    private void RenderPreview()
    {
        _previewing?.Cancel();
        _previewing = null;
        _preview.Children.Clear();
        _actionButtons.Clear();
        _actions = Selected is { } chosen ? ActionsOf(chosen) : [];
        if (Selected is not { } result || _preview.Visibility != Visibility.Visible)
            return;
        var previewing = _previewing = new CancellationTokenSource();
        var big = PreviewPicture(result, previewing.Token);
        big.HorizontalAlignment = HorizontalAlignment.Center;
        _preview.Children.Add(big);
        var name = Text(result.Name, 17, _palette.Ink, FontWeights.SemiBold);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.TextAlignment = TextAlignment.Center;
        name.Margin = new Thickness(0, 10, 0, 0);
        _preview.Children.Add(name);
        var kind = Text(PreviewLine(result), 12, _palette.Ink);
        kind.Opacity = 0.6;
        kind.HorizontalAlignment = HorizontalAlignment.Center;
        kind.Margin = new Thickness(0, 4, 0, 0);
        _preview.Children.Add(kind);
        if (result.Kind == ResultKind.File && result.FullPath is { } path && _module.Pc is { } pc)
            _ = FillFacts(pc, path, kind, previewing.Token);
        if (result.Kind == ResultKind.Clipboard && result.Preview is { Length: > 0 } text)
            _preview.Children.Add(ClipText(text));
        if (_actions.Count > 0)
        {
            var row = new WrapPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 14, 0, 0) };
            foreach (var action in _actions)
            {
                var button = ActionButton(action, result);
                _actionButtons.Add(button);
                row.Children.Add(button);
            }
            _preview.Children.Add(row);
        }
    }

    private string PreviewLine(Result result) => result.Kind switch
    {
        ResultKind.App => result.App is { } parsing && new StartApp(result.Name, parsing).IsStore ? "App · Store" : "App",
        ResultKind.Window => $"Window · {result.Detail}",
        ResultKind.File => result.Detail,
        ResultKind.Settings => $"Settings · {SettingsPages.SectionOf(result.Key["settings:".Length..])}",
        ResultKind.Clipboard => result.Detail,
        ResultKind.Answer => result.Detail,
        ResultKind.Emoji => "Emoji",
        ResultKind.Web => result.Detail,
        _ => result.Detail,
    };

    private async Task FillFacts(IPc pc, string path, TextBlock line, CancellationToken token)
    {
        try
        {
            if (await pc.FileFactsAsync(path) is { } facts && !token.IsCancellationRequested)
                line.Text = facts.Line(Now());
        }
        catch (Exception ex) { Log.Warn("Spotlight: reading a file's details failed", ex); }
    }

    private FrameworkElement ClipText(string text)
    {
        var block = new TextBlock
        {
            Text = text, FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = _palette.Ink, TextTrimming = TextTrimming.CharacterEllipsis,
            FontFamily = new FontFamily("Cascadia Mono, Consolas"),
        };
        return new Border
        {
            Child = new ScrollViewer { Content = block, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false, MaxHeight = 150 },
            Background = _palette.Chip, CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 12, 0, 0),
        };
    }

    private Button ActionButton(SpotlightAction action, Result result)
    {
        var label = Text(action.Name, 12, _palette.Ink);
        var button = new Button
        {
            Content = label, Margin = new Thickness(4, 0, 4, 6), Padding = new Thickness(12, 5, 12, 5), Cursor = Cursors.Hand,
            Template = ActionTemplate(), Background = _palette.Button, BorderBrush = _palette.Caret, IsTabStop = true,
        };
        AutomationProperties.SetName(button, action.Name);
        button.Click += (_, _) => _ = RunAsync(action, result);
        return button;
    }

    /// <summary>A rounded 8 pill, with a focus ring in the accent when Tab reaches it.</summary>
    private static ControlTemplate ActionTemplate()
    {
        var border = new FrameworkElementFactory(typeof(Border), "pill");
        border.SetValue(Border.CornerRadiusProperty, new CornerRadius(8));
        border.SetBinding(Border.BackgroundProperty, new System.Windows.Data.Binding(nameof(Background)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetBinding(Border.PaddingProperty, new System.Windows.Data.Binding(nameof(Padding)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent });
        border.SetValue(Border.BorderThicknessProperty, new Thickness(0));
        var content = new FrameworkElementFactory(typeof(ContentPresenter));
        border.AppendChild(content);
        var template = new ControlTemplate(typeof(Button)) { VisualTree = border };
        var focused = new Trigger { Property = IsKeyboardFocusedProperty, Value = true };
        focused.Setters.Add(new Setter(Border.BorderThicknessProperty, new Thickness(1.5), "pill"));
        focused.Setters.Add(new Setter(Border.BorderBrushProperty, new System.Windows.Data.Binding(nameof(BorderBrush)) { RelativeSource = System.Windows.Data.RelativeSource.TemplatedParent }, "pill"));
        template.Triggers.Add(focused);
        return template;
    }

    /// <summary>The preview's picture: the app's icon at 96, a file's thumbnail, the answer in large type, or the glyph.</summary>
    private FrameworkElement PreviewPicture(Result result, CancellationToken token)
    {
        if (result.Kind == ResultKind.Answer)
            return Text(result.Name, 32, _palette.Ink, FontWeights.SemiBold);
        if (result.Kind == ResultKind.File && result.FullPath is { } path && _module.Pc is { } pc && !IsFolder(result))
        {
            var image = new Image { MaxWidth = 180, MaxHeight = 190 };
            AppIcon.Configure(image);
            var placeholder = Lead(result, 96);
            var box = new Grid { Height = 190, Width = 180, Children = { placeholder, image } };
            int pixels = (int)Math.Round(256 * Scale());
            _ = Fill();
            return box;

            async Task Fill()
            {
                try
                {
                    if (await pc.ThumbnailAsync(path, pixels, token) is { } picture && !token.IsCancellationRequested)
                    {
                        image.Source = picture;
                        placeholder.Visibility = Visibility.Collapsed;
                    }
                }
                catch (OperationCanceledException) { }
                catch (Exception ex) { Log.Warn("Spotlight: reading a thumbnail failed", ex); }
            }
        }
        return Lead(result, 96);
    }

    private static bool IsFolder(Result result) => result.Icon == "Folder";

    private double Scale() => VisualTreeHelper.GetDpi(this).DpiScaleX;

    /// <summary>A result's picture at <paramref name="size"/>: an app's or window's icon (its letters until read), an emoji, the glyph.</summary>
    private FrameworkElement Lead(Result result, double size)
    {
        if (result.Emoji is { } emoji)
            return new TextBlock { Text = emoji, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = size * 0.8, Width = size, Height = size, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        if (result.App is { } parsing)
            return Mark(result.Name, size, (pc, pixels) => pc.AppIconAsync(new StartApp(result.Name, parsing), pixels));
        if (result.Window is { } window)
            return Mark(window.App, size, (pc, pixels) => pc.WindowIconAsync(window, pixels));
        if (result.IconPath is { } iconPath)
            return AppIcon.View(iconPath, size, Letters(result.Name, size));
        var tile = new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.22), Background = size > 40 ? _palette.Chip : Brushes.Transparent };
        tile.Child = new LucideIcon { Data = LucideIcons.Get(result.Icon), Size = size > 40 ? size * 0.5 : size * 0.78, Brush = _palette.Ink, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.85 };
        tile.VerticalAlignment = VerticalAlignment.Center;
        return tile;
    }

    private Border Letters(string name, double size)
    {
        var words = name.Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(w => new string([.. w.Where(char.IsLetterOrDigit)])).Where(w => w.Length > 0).ToList();
        string letters = words.Count switch
        {
            0 => "?",
            1 => words[0][..Math.Min(2, words[0].Length)],
            _ => string.Concat(words.Take(2).Select(w => char.ToUpper(w[0], System.Globalization.CultureInfo.CurrentCulture))),
        };
        var label = Text(letters, size * 0.42, _palette.Ink, FontWeights.SemiBold);
        label.HorizontalAlignment = HorizontalAlignment.Center;
        return new Border { Width = size, Height = size, CornerRadius = new CornerRadius(size * 0.22), Background = _palette.Tint, Child = label, VerticalAlignment = VerticalAlignment.Center };
    }

    private FrameworkElement Mark(string name, double size, Func<IPc, int, Task<ImageSource?>> read)
    {
        var letters = Letters(name, size);
        var image = new Image { Width = size, Height = size };
        AppIcon.Configure(image);
        var box = new Grid { Width = size, Height = size, VerticalAlignment = VerticalAlignment.Center, Children = { letters, image } };
        if (_module.Pc is not { } pc)
            return box;
        int pixels = (int)Math.Round(size * Scale());
        _ = Show();
        return box;

        async Task Show()
        {
            try
            {
                if (await read(pc, pixels) is { } icon)
                {
                    image.Source = icon;
                    letters.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception) { /* its letters stay */ }
        }
    }

    // ----- The keys and the status -----

    private void RenderKeys()
    {
        _keys.Children.Clear();
        if (Selected is null)
            return;
        void Hint(string key, string what)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 14, 0), Opacity = 0.55 };
            line.Children.Add(Keycap(key, _palette.Ink));
            var text = Text(what, 11, _palette.Ink);
            text.Margin = new Thickness(5, 0, 0, 0);
            line.Children.Add(text);
            _keys.Children.Add(line);
        }
        if (_actions.FirstOrDefault(a => a.Primary) is { } primary && primary.Name.Length > 0)
            Hint("Enter", primary.Name);
        if (_actions.Any(a => a.Reveals))
            Hint("Ctrl Enter", "Show in Finder");
        if (_actionButtons.Count > 1)
            Hint("Tab", "Actions");
    }

    private void RenderStatus()
    {
        string text = _running is not null ? "Working…"
            : _failure ?? (_filesUnavailable ? "Files unavailable" : _searchingFiles ? "Searching files…" : "");
        if (_status.Text == text)
            return;
        _status.Text = text;
        UIElementAutomationPeer.FromElement(_status)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private TextBlock Text(string text, double size, Brush brush, FontWeight? weight = null) => new()
    {
        Text = text, FontSize = size, Foreground = brush, FontWeight = weight ?? FontWeights.Normal,
        VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
    };

    private Border Keycap(string key, Brush ink) => new()
    {
        Child = Text(key, 11, ink), Background = _palette.Key, CornerRadius = new CornerRadius(4), Padding = new Thickness(5, 0, 5, 0), VerticalAlignment = VerticalAlignment.Center,
    };

    private static IEnumerable<string> Texts(FrameworkElement element) => element switch
    {
        TextBlock block => [block.Text],
        Panel panel => panel.Children.OfType<FrameworkElement>().SelectMany(Texts),
        Decorator { Child: FrameworkElement child } => Texts(child),
        ContentControl { Content: FrameworkElement content } => Texts(content),
        _ => [],
    };

    // ----- Running -----

    /// <summary>Runs one of the selection's actions; its own verb counts as a pick for the letters typed. The window hides after.</summary>
    internal async Task RunAsync(SpotlightAction action, Result result)
    {
        if (!IsActive || _running is not null || action.Name.Length == 0)
            return;
        long query = _query;
        long run = ++_run;
        var search = _module.Search;
        string text = _field.Text;
        _running = result.Key;
        _failure = null;
        RenderStatus();
        try
        {
            await action.Run();
            if (action.Primary && ReferenceEquals(search, _module.Search))
                search?.Picked(text, result);
            if (IsActive && query == _query)
                Done?.Invoke(false);
        }
        catch (Exception ex)
        {
            Log.Warn($"Spotlight: {action.Name} failed", ex);
            if (!IsActive || query != _query)
                return;
            _failure = action.Primary ? CommandBarPage.Failure(result, ex) : $"{action.Name} failed";
        }
        finally
        {
            if (run == _run)
            {
                _running = null;
                if (IsActive)
                    RenderStatus();
            }
        }
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var modifiers = Modifiers();
        bool inField = _field.IsKeyboardFocusWithin || !_actionButtons.Any(b => b.IsKeyboardFocused);
        switch (key)
        {
            case Key.Escape:
                Done?.Invoke(true);
                e.Handled = true;
                return;
            case >= Key.D1 and <= Key.D4 when modifiers == ModifierKeys.Control && _module.Settings.SpotlightModes:
            {
                var mode = (SpotlightMode)(key - Key.D0);
                SetMode(Mode == mode ? SpotlightMode.All : mode);
                _field.Focus();
                e.Handled = true;
                return;
            }
            case Key.Back when inField && _field.Text.Length == 0 && Mode != SpotlightMode.All:
                SetMode(SpotlightMode.All);
                e.Handled = true;
                return;
            case Key.Tab when inField && modifiers == ModifierKeys.None && _actionButtons.Count > 0:
                _actionButtons[0].Focus();
                e.Handled = true;
                return;
            case Key.Tab when !inField:
            {
                int at = _actionButtons.FindIndex(b => b.IsKeyboardFocused);
                int next = at + (modifiers == ModifierKeys.Shift ? -1 : 1);
                if (next < 0 || next >= _actionButtons.Count)
                    _field.Focus();
                else
                    _actionButtons[next].Focus();
                e.Handled = true;
                return;
            }
        }
        if (!inField)
            return; // the preview's buttons take Enter and Space themselves
        bool grid = Mode == SpotlightMode.Apps;
        switch (key)
        {
            case Key.Down when _rows.Count > 0:
                Select(Math.Min(_selected + (grid ? GridColumns : 1), _rows.Count - 1));
                e.Handled = true;
                break;
            case Key.Up when _rows.Count > 0:
                Select(Math.Max(_selected - (grid ? GridColumns : 1), 0));
                e.Handled = true;
                break;
            case Key.Right when grid && _rows.Count > 0 && _field.CaretIndex == _field.Text.Length:
                Select(Math.Min(_selected + 1, _rows.Count - 1));
                e.Handled = true;
                break;
            case Key.Left when grid && _rows.Count > 0 && (_field.Text.Length == 0 || _field.CaretIndex == _field.Text.Length):
                Select(Math.Max(_selected - 1, 0));
                e.Handled = true;
                break;
            case Key.Enter when Selected is { } result:
                if (modifiers == ModifierKeys.Control)
                {
                    if (ActionsOf(result).FirstOrDefault(a => a.Reveals) is { } reveal)
                        _ = RunAsync(reveal, result);
                }
                else if (!result.TextOnly)
                    _ = RunAsync(PrimaryOf(result), result);
                e.Handled = true;
                break;
        }
    }
}
