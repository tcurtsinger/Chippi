// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using Chippi.Features.Notes.Editor;
using Chippi.Features.Notes.Engine;
using Chippi.Features.Scratchpad;
using Chippi.UI.Controls;

namespace Chippi.Features.Notes.Views;

/// <summary>
/// The Notes window's content (the mock, X:\Gathr\Designs\Chippi\macos-notes): folders, the list grouped by date, and the note edited
/// as you'd see it, with the toolbar, search and Windows' caption buttons in the editor's bar. Menus and questions draw in the window
/// itself, so the shots show them offscreen.
/// </summary>
internal sealed class NotesView : Grid
{
    private const string DragFormat = "Chippi.NoteId";

    private readonly NotesModel _model;
    private readonly NotesPalette _p;
    private readonly ColumnDefinition _sideColumn, _listColumn;
    private readonly StackPanel _folders = new();
    private readonly TextBlock _heading, _count;
    private readonly FlatButton _empty;
    private readonly NotesList _list;
    private readonly Grid _doc = new();
    private readonly NoteEditor _editor;
    private readonly StackPanel _dateRow;
    private readonly TextBlock _noteless;
    private readonly TextBox _search;
    private readonly TextBlock _searchHint;
    private readonly Grid _overlay = new();
    private readonly FlatButton _aa, _delete, _new;
    private readonly LucideIcon _maximizeGlyph;
    private long _shownId = -1;
    private bool _showing;
    private string _listSignature = "";

    public NotesView(NotesModel model, NotesPalette palette, double sideWidth, double listWidth)
    {
        _model = model;
        _p = palette;
        Background = palette.Window;
        Focusable = true;
        FocusVisualStyle = null;
        _sideColumn = new ColumnDefinition { Width = new GridLength(sideWidth), MinWidth = 160, MaxWidth = 320 };
        _listColumn = new ColumnDefinition { Width = new GridLength(listWidth), MinWidth = 220, MaxWidth = 480 };
        ColumnDefinitions.Add(_sideColumn);
        ColumnDefinitions.Add(_listColumn);
        ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 320 });

        // ----- Folders -----
        var side = new Grid { Background = palette.Side };
        side.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        side.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var sideTop = new StackPanel { Margin = new Thickness(10, 44, 10, 0) };
        var notesHead = Parts.Text("Notes", 11, palette.Text2, FontWeights.SemiBold);
        notesHead.Margin = new Thickness(8, 10, 8, 4);
        sideTop.Children.Add(notesHead);
        sideTop.Children.Add(_folders);
        side.Children.Add(new ScrollViewer { Content = sideTop, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false });
        var newFolderContent = new StackPanel { Orientation = Orientation.Horizontal };
        newFolderContent.Children.Add(Parts.Icon(Parts.NewFolder, 14, palette.Text2));
        var newFolderText = Parts.Text("New folder", 13, palette.Text2);
        newFolderText.Margin = new Thickness(6, 0, 0, 0);
        newFolderContent.Children.Add(newFolderText);
        var newFolder = Parts.Button(newFolderContent, "New folder", double.NaN, 30, 7, palette.Hover, () => _ = AddFolderAsync());
        newFolder.HorizontalAlignment = HorizontalAlignment.Left;
        newFolder.HorizontalContentAlignment = HorizontalAlignment.Left;
        newFolder.Padding = new Thickness(8, 0, 8, 0);
        newFolder.Margin = new Thickness(10, 0, 10, 12);
        SetRow(newFolder, 1);
        side.Children.Add(newFolder);
        side.Children.Add(Edge());
        WindowChrome.SetIsHitTestVisibleInChrome(side, false);
        Children.Add(side);
        Children.Add(Splitter(0));

        // ----- List -----
        var list = new Grid();
        list.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        list.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var head = new DockPanel { Margin = new Thickness(12, 0, 12, 0), LastChildFill = false };
        _heading = Parts.Text("All notes", 15, palette.Text, FontWeights.SemiBold);
        _count = Parts.Text("", 12, palette.Text2);
        _count.Margin = new Thickness(8, 1, 0, 0);
        head.Children.Add(_heading);
        head.Children.Add(_count);
        var emptyLabel = Parts.Text("Empty", 12, palette.Text);
        emptyLabel.Margin = new Thickness(12, 0, 12, 0);
        _empty = Chrome(Parts.Button(emptyLabel, "Empty", double.NaN, 24, 7, palette.Pill, AskEmpty));
        _empty.OnBrush = palette.Pill;
        _empty.On = true;
        DockPanel.SetDock(_empty, Dock.Right);
        head.Children.Add(_empty);
        list.Children.Add(head);
        list.Children.Add(Line(0));
        _list = new NotesList(this) { Background = palette.Window };
        SetRow(_list, 1);
        list.Children.Add(_list);
        list.Children.Add(Edge());
        SetColumn(list, 1);
        Children.Add(list);
        Children.Add(Splitter(1));

        // ----- Note -----
        var note = new Grid();
        note.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        note.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        var bar = new DockPanel { LastChildFill = false, Margin = new Thickness(14, 0, 0, 0) };
        var aaText = Parts.Text("Aa", 13, palette.Text2, FontWeights.SemiBold);
        _aa = Tool(aaText, "Text styles", ShowStyles);
        var bold = Parts.Text("B", 13, palette.Text2, FontWeights.Bold);
        var boldButton = Tool(bold, "Bold", () => Act(_editor!.ToggleBold));
        var check = Tool(Parts.Icon(Parts.Check, 16, palette.Text2), "Checklist", () => Act(_editor!.ToggleChecklist));
        var bullets = Tool(Parts.Icon(Parts.List, 16, palette.Text2), "List", () => Act(_editor!.ToggleList));
        _delete = Tool(Parts.Icon(Parts.Delete, 16, palette.Text2), "Delete", DeleteSelected);
        _new = Tool(Parts.Icon(Parts.NewNote, 16, palette.Text2), "New note", () => _ = NewAsync());
        foreach (var tool in new[] { _aa, boldButton, check, bullets, _delete, _new })
        {
            tool.Margin = new Thickness(0, 0, 4, 0);
            bar.Children.Add(tool);
        }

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
        DockPanel.SetDock(captions, Dock.Right);
        bar.Children.Add(captions);

        var searchRow = new Grid();
        searchRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        searchRow.ColumnDefinitions.Add(new ColumnDefinition());
        searchRow.Children.Add(new LucideIcon { Data = LucideIcons.Search, Size = 13, Brush = palette.Text2, Margin = new Thickness(0, 0, 6, 0), VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false });
        _searchHint = Parts.Text("Search", 12, palette.Text2);
        _searchHint.IsHitTestVisible = false;
        SetColumn(_searchHint, 1);
        _search = new TextBox
        {
            Background = Brushes.Transparent, BorderThickness = new Thickness(0), Foreground = palette.Text, CaretBrush = palette.Accent,
            FontFamily = NotesPalette.Ui, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Template = Parts.BareField(),
        };
        AutomationProperties.SetName(_search, "Search");
        _search.TextChanged += (_, _) => OnSearch();
        _search.PreviewKeyDown += OnSearchKey;
        SetColumn(_search, 1);
        searchRow.Children.Add(_searchHint);
        searchRow.Children.Add(_search);
        var searchBox = new Border { Width = 200, Height = 28, CornerRadius = new CornerRadius(7), Background = palette.Field, Padding = new Thickness(8, 0, 8, 0), Child = searchRow, VerticalAlignment = VerticalAlignment.Center };
        WindowChrome.SetIsHitTestVisibleInChrome(searchBox, true);
        WindowChrome.SetIsHitTestVisibleInChrome(_search, true);
        DockPanel.SetDock(searchBox, Dock.Right);
        bar.Children.Add(searchBox);
        note.Children.Add(bar);
        note.Children.Add(Line(0));

        // The note: its date (or Save failed, or Deleted … ago) above the text.
        _doc.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        _doc.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        _dateRow = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 20, 0, 14), Height = 22 };
        _doc.Children.Add(_dateRow);
        _editor = new NoteEditor(palette) { Padding = new Thickness(0), Margin = new Thickness(60, 0, 40, 0) };
        _editor.OpenLink = address => OpenLink?.Invoke(address);
        _editor.TextChanged += (_, _) => OnTyped();
        SetRow(_editor, 1);
        _doc.Children.Add(_editor);
        SetRow(_doc, 1);
        note.Children.Add(_doc);
        _noteless = Parts.Text("No note selected", 13, palette.Text2);
        _noteless.HorizontalAlignment = HorizontalAlignment.Center;
        SetRow(_noteless, 1);
        note.Children.Add(_noteless);
        SetColumn(note, 2);
        Children.Add(note);

        SetColumnSpan(_overlay, 3);
        Children.Add(_overlay);
        PreviewKeyDown += OnKey;
        Redraw();
    }

    public NoteEditor Editor => _editor;

    public NotesModel Model => _model;

    public NotesPalette Palette => _p;

    public FlatButton MinimizeButton { get; }

    public FlatButton MaximizeButton { get; }

    public FlatButton CloseButton { get; }

    public Action? Minimize { get; set; }

    public Action? Maximize { get; set; }

    public Action? Close { get; set; }

    public Action<string>? OpenLink { get; set; }

    /// <summary>The panes' widths, when a splitter moves.</summary>
    public Action<double, double>? WidthsChanged { get; set; }

    public double SideWidth => _sideColumn.ActualWidth > 0 ? _sideColumn.ActualWidth : _sideColumn.Width.Value;

    public double ListWidth => _listColumn.ActualWidth > 0 ? _listColumn.ActualWidth : _listColumn.Width.Value;

    // ----- Drawing from the model -----

    /// <summary>Draws the panes from the model: call on the UI thread after the session changes.</summary>
    public void Redraw()
    {
        var doc = _model.Document;
        DrawFolders();
        var (name, count) = _model.Heading();
        _heading.Text = name;
        _count.Text = count.ToString(System.Globalization.CultureInfo.CurrentCulture);
        _empty.Visibility = _model.Place.Kind == PlaceKind.Deleted && !_model.Searching && count > 0 ? Visibility.Visible : Visibility.Collapsed;
        var groups = _model.Groups();
        var selected = _model.Selected;
        var signature = string.Join("\u0001", groups.SelectMany(g => g.Rows.Select(r => $"{r.Id}\u0002{r.Title}\u0002{r.Time}\u0002{r.Preview}\u0002{r.Pinned}").Prepend(g.Name))) + "\u0003" + selected?.Id;
        if (signature != _listSignature)
        {
            _listSignature = signature;
            _list.Show(groups, selected?.Id);
        }
        _new.IsEnabled = _model.CanAdd;
        _delete.IsEnabled = selected is not null && selected.DeletedAt is null;
        ShowNote(selected, doc);
    }

    private void ShowNote(ScratchpadNote? note, ScratchpadDocument? doc)
    {
        // A failed write shows even with no note left selected (the last one in a folder deleted, a folder renamed).
        bool failed = _model.SaveFailed || Failure is not null;
        _doc.Visibility = note is null && !failed ? Visibility.Collapsed : Visibility.Visible;
        _editor.Visibility = note is null ? Visibility.Hidden : Visibility.Visible;
        _noteless.Visibility = note is null && doc is not null && !failed ? Visibility.Visible : Visibility.Collapsed;
        if (_model.LoadFailed)
        {
            _noteless.Text = "Load failed";
            _noteless.Visibility = Visibility.Visible;
        }
        if (note is null)
        {
            _shownId = -1;
            _dateRow.Children.Clear();
            if (failed)
                DrawFailed();
            return;
        }
        _showing = true;
        try
        {
            if (note.Id != _shownId)
            {
                _shownId = note.Id;
                _editor.Show(note.Text);
            }
            else if (_editor.Text != note.Text)
                _editor.Take(note.Text); // another view typed in this note
        }
        finally { _showing = false; }
        _editor.IsReadOnly = note.DeletedAt is not null;
        _editor.Highlight = _model.Searching ? _model.Query : null;
        DrawDate(note);
    }

    private void DrawDate(ScratchpadNote note)
    {
        _dateRow.Children.Clear();
        RestoreButton = null;
        if (_model.SaveFailed || Failure is not null)
            DrawFailed();
        else if (note.DeletedAt is not null)
        {
            _dateRow.Children.Add(Parts.Text(_model.NoteDate(note), 12, _p.Text2));
            var restore = Pill("Restore", () => _ = Then(_model.Restore(note.Id)));
            restore.IsEnabled = _model.CanRestore; // no room at 500 live notes: the note stays in Recently deleted
            RestoreButton = restore;
            _dateRow.Children.Add(restore);
        }
        else
            _dateRow.Children.Add(Parts.Text(_model.NoteDate(note), 12, _p.Text2));
    }

    private void DrawFailed()
    {
        if (!_model.SaveFailed && Failure is { } failure)
        {
            _dateRow.Children.Add(Parts.Text(failure, 12, _p.Failed));
            return;
        }
        _dateRow.Children.Add(Parts.Text("Save failed", 12, _p.Failed));
        _dateRow.Children.Add(Pill("Retry", () => _ = RetryAsync()));
    }

    /// <summary>Whether "Save failed" with Retry shows, for tests.</summary>
    internal bool SaveFailedShown => Says("Save failed");

    /// <summary>Whether the note's date row shows <paramref name="text"/> (for tests).</summary>
    internal bool Says(string text) => _doc.Visibility == Visibility.Visible && _dateRow.Children.OfType<TextBlock>().Any(t => t.Text == text);

    /// <summary>The detail pane's Restore, for tests; null when it isn't shown.</summary>
    internal FlatButton? RestoreButton { get; private set; }

    private FlatButton Pill(string text, Action click)
    {
        var label = Parts.Text(text, 12, _p.Text);
        label.Margin = new Thickness(12, 0, 12, 0);
        var pill = Chrome(Parts.Button(label, text, double.NaN, 22, 7, _p.Pill, click));
        pill.OnBrush = _p.Pill;
        pill.On = true;
        pill.Margin = new Thickness(8, 0, 0, 0);
        return pill;
    }

    private void DrawFolders()
    {
        _folders.Children.Clear();
        foreach (var row in _model.Sidebar())
            _folders.Children.Add(FolderRow(row));
    }

    private Border FolderRow(SideRow row)
    {
        bool on = row.Place == _model.Place && !_model.Searching;
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition());
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        var glyph = row.Place.Kind switch { PlaceKind.Pinned => Parts.Pin, PlaceKind.Deleted => Parts.Delete, _ => Parts.Folder };
        grid.Children.Add(Parts.Icon(glyph, 15, _p.Accent));
        var name = Parts.Text(row.Name, 13, _p.Text);
        name.Margin = new Thickness(8, 0, 8, 0);
        SetColumn(name, 1);
        grid.Children.Add(name);
        var count = Parts.Text(row.Count.ToString(System.Globalization.CultureInfo.CurrentCulture), 12, _p.Text2);
        SetColumn(count, 2);
        grid.Children.Add(count);
        var border = new Border
        {
            Height = 30, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(7), Child = grid,
            Background = on ? _p.On : Brushes.Transparent, Tag = row.Place,
        };
        AutomationProperties.SetName(border, row.Name);
        border.MouseEnter += (_, _) => { if (!on) border.Background = _p.Hover; };
        border.MouseLeave += (_, _) => border.Background = on ? _p.On : Brushes.Transparent;
        border.MouseLeftButtonUp += (_, _) => Go(row.Place);
        if (row.Place.Kind == PlaceKind.Folder)
        {
            border.MouseRightButtonUp += (_, e) => { ShowFolderMenu(row, e.GetPosition(this)); e.Handled = true; };
        }
        if (row.Place.Kind is PlaceKind.Folder or PlaceKind.All)
        {
            border.AllowDrop = true;
            border.DragOver += (_, e) => { e.Effects = e.Data.GetDataPresent(DragFormat) ? DragDropEffects.Move : DragDropEffects.None; e.Handled = true; };
            border.Drop += (_, e) =>
            {
                if (e.Data.GetData(DragFormat) is string text && long.TryParse(text, out var id))
                    _ = Then(_model.Move(id, row.Place.Folder));
                e.Handled = true;
            };
        }
        return border;
    }

    internal void Go(Place place)
    {
        _model.Go(place);
        _showing = true;
        _search.Text = "";
        _showing = false;
        Redraw();
    }

    // ----- What the list does -----

    internal void SelectRow(long id) => _ = Then(_model.Select(id));

    internal void StartDrag(FrameworkElement row, long id)
    {
        if (_model.Place.Kind == PlaceKind.Deleted && !_model.Searching)
            return;
        DragDrop.DoDragDrop(row, new DataObject(DragFormat, id.ToString(System.Globalization.CultureInfo.InvariantCulture)), DragDropEffects.Move);
    }

    // Model changes the session reports back come through the window's Changed hook; this redraws now as well, for actions here.
    private async Task Then(Task work)
    {
        Failure = null;
        await work;
        Redraw();
    }

    private void OnTyped()
    {
        if (_showing || _shownId < 0 || _editor.IsReadOnly)
            return;
        _ = _model.Edit(_shownId, _editor.Text);
    }

    private void Act(Action change)
    {
        if (_editor.IsReadOnly || _shownId < 0)
            return;
        change();
        _editor.Focus();
    }

    internal async Task NewAsync()
    {
        if (await _model.New())
        {
            Redraw();
            _editor.Focus();
        }
    }

    internal void DeleteSelected()
    {
        if (_model.Selected is { DeletedAt: null } note)
            _ = Then(_model.Delete(note.Id));
    }

    private async Task RetryAsync()
    {
        await _model.Retry();
        Redraw();
    }

    private async Task AddFolderAsync()
    {
        long id = await _model.AddFolder();
        if (id == 0)
            return;
        Go(Place.In(id));
        BeginRename(id);
    }

    /// <summary>A folder's name becomes a field in its row; Enter or leaving it saves, Escape keeps the old name.</summary>
    internal void BeginRename(long id)
    {
        var row = _folders.Children.OfType<Border>().FirstOrDefault(b => b.Tag is Place { Kind: PlaceKind.Folder } p && p.Folder == id);
        if (row?.Child is not Grid grid || grid.Children.OfType<TextBlock>().FirstOrDefault() is not { } name)
            return;
        var field = new TextBox
        {
            Text = name.Text, Background = _p.Field, BorderThickness = new Thickness(0), Foreground = _p.Text, CaretBrush = _p.Accent,
            FontFamily = NotesPalette.Ui, FontSize = 13, Margin = name.Margin, Padding = new Thickness(2, 1, 2, 1), MaxLength = ScratchpadDocument.MaximumNameLength,
            VerticalAlignment = VerticalAlignment.Center, Template = Parts.BareField(),
        };
        AutomationProperties.SetName(field, "Folder name");
        SetColumn(field, 1);
        grid.Children.Remove(name);
        grid.Children.Add(field);
        bool done = false;
        void End(bool keep)
        {
            if (done)
                return;
            done = true;
            if (keep && !string.IsNullOrWhiteSpace(field.Text))
                _ = Then(_model.RenameFolder(id, field.Text));
            else
                Redraw();
        }
        field.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter) { End(true); e.Handled = true; }
            else if (e.Key == Key.Escape) { End(false); e.Handled = true; }
        };
        field.LostKeyboardFocus += (_, _) => End(true);
        field.Loaded += (_, _) => { field.Focus(); field.SelectAll(); };
        if (field.IsLoaded)
        {
            field.Focus();
            field.SelectAll();
        }
    }

    // ----- Search -----

    private void OnSearch()
    {
        _searchHint.Visibility = _search.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_showing)
            return;
        _model.Search(_search.Text);
        Redraw();
    }

    private void OnSearchKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            _search.Text = "";
            _editor.Focus();
            e.Handled = true;
        }
        else if (e.Key == Key.Enter || e.Key == Key.Down)
        {
            _list.Focus();
            e.Handled = true;
        }
    }

    /// <summary>Types a search, as the field does (tests and shots).</summary>
    internal void Find(string query) => _search.Text = query;

    // ----- Keys -----

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        if (_overlay.Children.Count > 0)
        {
            if (key == Key.Escape)
            {
                HideOverlay();
                e.Handled = true;
            }
            return;
        }
        if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.N)
        {
            _ = NewAsync();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && key == Key.F)
        {
            _search.Focus();
            _search.SelectAll();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.None && key == Key.Delete && _list.IsKeyboardFocusWithin)
        {
            DeleteSelected();
            e.Handled = true;
        }
    }

    // ----- Menus and the question, drawn in the window -----

    /// <summary>Aa: Title, Heading, Body, Monospace, the caret line's style lit.</summary>
    internal void ShowStyles()
    {
        if (_editor.IsReadOnly || _shownId < 0)
            return;
        var current = _editor.CurrentStyle;
        var rows = new (string, Action, TextBlock)[]
        {
            ("Title", () => _editor.SetStyle(TextStyle.Title), Parts.Text("Title", 18, _p.MenuText, FontWeights.SemiBold)),
            ("Heading", () => _editor.SetStyle(TextStyle.Heading), Parts.Text("Heading", 13, _p.MenuText, FontWeights.SemiBold)),
            ("Body", () => _editor.SetStyle(TextStyle.Body), Parts.Text("Body", 13, _p.MenuText)),
            ("Monospace", () => _editor.SetStyle(TextStyle.Monospace), new TextBlock { Text = "Monospace", FontFamily = NotesPalette.Mono, FontSize = 13, Foreground = _p.MenuText, VerticalAlignment = VerticalAlignment.Center }),
        };
        var lit = current switch { TextStyle.Title => 0, TextStyle.Heading => 1, TextStyle.Monospace => 3, _ => 2 };
        var anchor = _aa.TranslatePoint(new Point(0, _aa.ActualHeight + 4), this);
        ShowMenu(anchor, rows.Select((r, i) => new MenuRow(r.Item1, () => { r.Item2(); _editor.Focus(); }, r.Item3, i == lit)).ToArray());
    }

    /// <summary>A right-click on a note: Pin, Move to, Duplicate, Delete (Restore for a deleted one).</summary>
    internal void ShowNoteMenu(long id, Point at)
    {
        var doc = _model.Document;
        if (doc is null)
            return;
        if (doc.Deleted.FirstOrDefault(n => n.Id == id) is { } gone)
        {
            ShowMenu(at, [new MenuRow("Restore", () => _ = Then(_model.Restore(gone.Id)), Enabled: _model.CanRestore)]);
            return;
        }
        if (doc.Notes.FirstOrDefault(n => n.Id == id) is not { } note)
            return;
        var rows = new List<MenuRow>
        {
            new(note.Pinned ? "Unpin" : "Pin", () => _ = Then(_model.Pin(id, !note.Pinned))),
        };
        if (doc.Folders.Count > 0)
            rows.Add(new("Move to", () => ShowMoveMenu(note, at), Submenu: true));
        rows.Add(new("Duplicate", () => _ = Then(_model.Duplicate(id)), Enabled: _model.CanAdd));
        rows.Add(new("Delete", () => _ = Then(_model.Delete(id))));
        ShowMenu(at, rows);
    }

    private void ShowMoveMenu(ScratchpadNote note, Point at)
    {
        var doc = _model.Document!;
        var rows = new List<MenuRow> { new("Notes", () => _ = Then(_model.Move(note.Id, 0)), Lit: note.Folder == 0) };
        rows.AddRange(doc.Folders.Select(f => new MenuRow(f.Name, () => _ = Then(_model.Move(note.Id, f.Id)), Lit: note.Folder == f.Id)));
        ShowMenu(at, rows);
    }

    private void ShowFolderMenu(SideRow row, Point at) => ShowMenu(at,
    [
        new("Rename", () => BeginRename(row.Place.Folder)),
        new("Delete", () => AskDeleteFolder(row)),
    ]);

    internal sealed record MenuRow(string Name, Action Act, TextBlock? Look = null, bool Lit = false, bool Submenu = false, bool Enabled = true);

    /// <summary>The menu that shows, for tests; null when none does.</summary>
    internal IReadOnlyList<MenuRow>? MenuShown { get; private set; }

    /// <summary>Where a right-click on the note's row lands (its middle, toward the right), in this view; null when its row isn't in view.</summary>
    internal Point? RowPoint(long id) =>
        RowOf(id) is { } row ? row.TranslatePoint(new Point(row.ActualWidth * 0.6, row.ActualHeight / 2), this) : null;

    /// <summary>The note's row in the list, while it's laid out; null otherwise.</summary>
    internal Border? RowOf(long id) => Descendants(_list).OfType<Border>().FirstOrDefault(r => r.Tag is long tag && tag == id && r.ActualWidth > 0);

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var deeper in Descendants(child))
                yield return deeper;
        }
    }

    internal void ShowMenu(Point at, IReadOnlyList<MenuRow> rows)
    {
        MenuShown = rows;
        var panel = new StackPanel();
        foreach (var row in rows)
        {
            var look = row.Look ?? Parts.Text(row.Name, 13, row.Lit ? Brushes.Black : _p.MenuText);
            if (row.Lit)
                look.Foreground = Brushes.Black;
            var content = new DockPanel { LastChildFill = true };
            if (row.Submenu)
            {
                var more = Parts.Text("›", 12, _p.MenuText);
                more.Opacity = 0.6;
                DockPanel.SetDock(more, Dock.Right);
                content.Children.Add(more);
            }
            content.Children.Add(look);
            var item = new Border
            {
                Height = row.Look?.FontSize > 14 ? 34 : 28, Padding = new Thickness(10, 0, 10, 0), CornerRadius = new CornerRadius(6), Child = content,
                Background = row.Lit ? _p.Accent : Brushes.Transparent, Opacity = row.Enabled ? 1 : 0.4,
            };
            AutomationProperties.SetName(item, row.Name);
            if (row.Enabled)
            {
                item.MouseEnter += (_, _) => { if (!row.Lit) item.Background = _p.MenuHover; };
                item.MouseLeave += (_, _) => item.Background = row.Lit ? _p.Accent : Brushes.Transparent;
                item.MouseLeftButtonUp += (_, e) =>
                {
                    e.Handled = true;
                    if (!row.Submenu)
                        HideOverlay();
                    row.Act();
                };
            }
            panel.Children.Add(item);
        }
        var menu = new Border
        {
            Width = 180, Padding = new Thickness(5), CornerRadius = new CornerRadius(10), Background = _p.Menu, BorderBrush = _p.MenuEdge,
            BorderThickness = new Thickness(1), Child = panel, HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 34, ShadowDepth = 14, Direction = 270, Opacity = 0.45 },
        };
        double width = ActualWidth > 0 ? ActualWidth : 1300, height = ActualHeight > 0 ? ActualHeight : 800;
        menu.Margin = new Thickness(Math.Clamp(at.X, 4, width - 188), Math.Clamp(at.Y, 4, Math.Max(4, height - 40 - rows.Count * 30)), 0, 0);
        ShowOverlay(menu, dim: false);
    }

    internal void AskEmpty()
    {
        // The notes counted now are the only ones Delete removes: one deleted while the question is open stays recoverable.
        var ids = _model.DeletedIds();
        int count = ids.Count;
        if (count == 0)
            return;
        Ask(count == 1 ? "Delete 1 note?" : $"Delete {count} notes?", () => _ = Then(_model.Empty(ids)));
    }

    private void AskDeleteFolder(SideRow row) => Ask($"Delete {row.Name}?", () => _ = DeleteFolderAsync(row.Place.Folder));

    internal async Task DeleteFolderAsync(long id)
    {
        Failure = await _model.DeleteFolder(id) ? null : "Delete failed";
        Redraw();
    }

    /// <summary>An action that changed nothing ("Delete failed"), shown where the date goes until the next action.</summary>
    internal string? Failure { get; private set; }

    internal FlatButton? AskConfirm { get; private set; }

    private void Ask(string question, Action confirm)
    {
        var card = new Border
        {
            Width = 300, Padding = new Thickness(18), CornerRadius = new CornerRadius(12), Background = _p.Ask, BorderBrush = _p.AskEdge,
            BorderThickness = new Thickness(1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
            Effect = new System.Windows.Media.Effects.DropShadowEffect { BlurRadius = 40, ShadowDepth = 12, Direction = 270, Opacity = 0.4 },
        };
        var body = new StackPanel();
        var text = Parts.Text(question, 14, _p.AskText, FontWeights.SemiBold);
        text.HorizontalAlignment = HorizontalAlignment.Center;
        text.Margin = new Thickness(0, 0, 0, 14);
        body.Children.Add(text);
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, HorizontalAlignment = HorizontalAlignment.Center };
        var cancel = AskButton("Cancel", _p.AskButton, _p.AskText, HideOverlay);
        var go = AskConfirm = AskButton("Delete", _p.Danger, _p.OnDanger, () => { HideOverlay(); confirm(); });
        go.Margin = new Thickness(8, 0, 0, 0);
        buttons.Children.Add(cancel);
        buttons.Children.Add(go);
        body.Children.Add(buttons);
        card.Child = body;
        ShowOverlay(card, dim: true);
        // Cancel holds the keyboard, so a stray Enter deletes nothing.
        FocusManager.SetFocusedElement(this, cancel);
        cancel.Focus();
    }

    private FlatButton AskButton(string text, Brush back, Brush ink, Action click)
    {
        var label = Parts.Text(text, 13, ink);
        label.Margin = new Thickness(16, 0, 16, 0);
        var button = Parts.Button(label, text, double.NaN, 28, 7, back, click);
        button.OnBrush = back;
        button.On = true;
        button.Focusable = true;
        button.FocusVisualStyle = Parts.FocusRing;
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    private void ShowOverlay(FrameworkElement content, bool dim)
    {
        _overlay.Children.Clear();
        var catcher = new Border { Background = dim ? _p.Dim : Brushes.Transparent };
        catcher.MouseLeftButtonDown += (_, e) => { HideOverlay(); e.Handled = true; };
        catcher.MouseRightButtonDown += (_, e) => { HideOverlay(); e.Handled = true; };
        WindowChrome.SetIsHitTestVisibleInChrome(catcher, true);
        WindowChrome.SetIsHitTestVisibleInChrome(content, true);
        _overlay.Children.Add(catcher);
        _overlay.Children.Add(content);
    }

    internal bool OverlayShown => _overlay.Children.Count > 0;

    internal void HideOverlay()
    {
        _overlay.Children.Clear();
        AskConfirm = null;
        MenuShown = null;
    }

    // ----- Helpers -----

    public void ShowMaximized(bool maximized)
    {
        _maximizeGlyph.Data = maximized ? Parts.Restore : LucideIcons.Square;
        string name = maximized ? "Restore" : "Maximize";
        AutomationProperties.SetName(MaximizeButton, name);
        MaximizeButton.ToolTip = name;
    }

    private FlatButton Tool(UIElement content, string name, Action click) => Chrome(Parts.Button(content, name, 32, 28, 7, _p.Hover, click));

    private static T Chrome<T>(T element) where T : UIElement
    {
        WindowChrome.SetIsHitTestVisibleInChrome(element, true);
        return element;
    }

    private Border Line(int row)
    {
        var line = new Border { Height = 1, Background = _p.Line, VerticalAlignment = VerticalAlignment.Bottom, IsHitTestVisible = false };
        SetRow(line, row);
        return line;
    }

    private Border Edge() => new() { Width = 1, Background = _p.Line, HorizontalAlignment = HorizontalAlignment.Right, IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Stretch };

    private GridSplitter Splitter(int column)
    {
        var splitter = new GridSplitter
        {
            Width = 6, Margin = new Thickness(0, 0, -3, 0), HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Stretch,
            Background = Brushes.Transparent, ResizeBehavior = GridResizeBehavior.CurrentAndNext, Focusable = false, Cursor = Cursors.SizeWE,
        };
        SetColumn(splitter, column);
        SetZIndex(splitter, 5);
        WindowChrome.SetIsHitTestVisibleInChrome(splitter, true);
        splitter.DragCompleted += (_, _) => WidthsChanged?.Invoke(SideWidth, ListWidth);
        return splitter;
    }
}
