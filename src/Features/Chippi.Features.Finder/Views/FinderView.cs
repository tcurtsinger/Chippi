// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shell;
using System.Windows.Threading;
using Chippi.Features.Finder.Engine;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder.Views;

/// <summary>Quick Look, as the Finder window shows it; the shots draw its card over the view instead.</summary>
internal interface IQuickLook
{
    bool Shown { get; }

    void Show(FinderItem item);

    void Hide();
}

/// <summary>
/// A Finder window's content, without the window: the glass sidebar, the toolbar with its caption buttons, the view, the
/// path bar and the status line. Renders offscreen for the shots; <see cref="FinderWindow"/> hosts it.
/// </summary>
internal sealed class FinderView : Grid, IFinderHost
{
    private readonly Dictionary<ViewMode, Body> _bodies = [];
    private readonly Border _bodyHost = new() { ClipToBounds = true };
    private readonly ColumnDefinition _sideColumn;
    private readonly SidebarView _sidebar;
    private readonly FlatButton _back, _forward;
    private readonly TextBlock _title;
    private readonly Dictionary<ViewMode, FlatButton> _segments = [];
    private readonly StackPanel _path = new() { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _status;
    private readonly Grid _overlay = new() { Visibility = Visibility.Collapsed };
    private readonly LucideIcon _maximizeGlyph, _closeGlyph;
    private Body? _body;

    public FinderView(FinderModel model, FinderPalette palette, bool glass)
    {
        Model = model;
        Palette = palette;
        Focusable = true;
        FocusVisualStyle = null;
        SnapsToDevicePixels = true;
        UseLayoutRounding = true;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        AutomationProperties.SetName(this, "Finder");

        _sideColumn = new ColumnDefinition { Width = new GridLength(model.Settings.SidebarWidth) };
        ColumnDefinitions.Add(_sideColumn);
        ColumnDefinitions.Add(new ColumnDefinition());

        _sidebar = new SidebarView(model, palette, glass);
        Children.Add(_sidebar);
        var splitter = new Thumb { Width = 6, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 0, -3, 0), Cursor = Cursors.SizeWE, Opacity = 0 };
        var grip = new FrameworkElementFactory(typeof(Border));
        grip.SetValue(Border.BackgroundProperty, Brushes.Transparent);
        splitter.Template = new ControlTemplate(typeof(Thumb)) { VisualTree = grip };
        splitter.DragDelta += (_, e) => _sideColumn.Width = new GridLength(Math.Clamp(_sideColumn.ActualWidth + e.HorizontalChange, FinderSettings.MinSidebar, FinderSettings.MaxSidebar));
        splitter.DragCompleted += (_, _) => Model.SetSidebarWidth(_sideColumn.ActualWidth);
        WindowChrome.SetIsHitTestVisibleInChrome(splitter, true);
        Panel.SetZIndex(splitter, 2);
        Children.Add(splitter);

        var main = new Grid { Background = palette.Window };
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(52) });
        main.RowDefinitions.Add(new RowDefinition());
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(26) });
        main.RowDefinitions.Add(new RowDefinition { Height = new GridLength(24) });
        SetColumn(main, 1);
        Children.Add(main);

        // ----- The toolbar -----
        var toolbar = new Grid { Background = palette.Tool };
        foreach (var width in new[] { GridLength.Auto, GridLength.Auto, new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto, GridLength.Auto })
            toolbar.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        toolbar.Children.Add(Parts.Line(palette.Line).Also(l => SetColumnSpan(l, 6)));
        var nav = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _back = Chrome(Parts.Button(Parts.Icon(LucideIcons.ChevronLeft, 16, palette.Text2), "Back", 30, 28, 6, palette.Hover, () => _ = Model.BackAsync()));
        _forward = Chrome(Parts.Button(Parts.Icon(LucideIcons.ChevronRight, 16, palette.Text2), "Forward", 30, 28, 6, palette.Hover, () => _ = Model.ForwardAsync()));
        nav.Children.Add(_back);
        nav.Children.Add(_forward);
        toolbar.Children.Add(nav);
        _title = Parts.Text("", 15, palette.Text, FontWeights.SemiBold);
        _title.Margin = new Thickness(14, 0, 8, 0);
        SetColumn(_title, 1);
        toolbar.Children.Add(_title);

        var segments = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (view, glyph, name) in new[]
        {
            (ViewMode.Icons, LucideIcons.LayoutGrid, "Icons"), (ViewMode.List, LucideIcons.Rows, "List"),
            (ViewMode.Columns, LucideIcons.Columns, "Columns"), (ViewMode.Gallery, Parts.Gallery, "Gallery"),
        })
        {
            var segment = Chrome(Parts.Button(Parts.Icon(glyph, 16, palette.Text2), name, 30, 24, 5, palette.Hover, () => Model.SetView(view)));
            segment.OnBrush = palette.SegOn;
            _segments[view] = segment;
            segments.Children.Add(segment);
        }
        var segmented = new Border { Background = palette.Field, CornerRadius = new CornerRadius(7), Padding = new Thickness(2), Child = segments, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(segmented, "View");
        SetColumn(segmented, 3);
        toolbar.Children.Add(segmented);
        var more = Chrome(Parts.Button(Parts.Icon(LucideIcons.Ellipsis, 16, palette.Text2), "More", 30, 28, 6, palette.Hover, () => { }));
        more.Margin = new Thickness(6, 0, 0, 0);
        more.Click += (_, _) =>
        {
            var menu = MoreMenu();
            menu.PlacementTarget = more;
            menu.Placement = PlacementMode.Bottom;
            menu.IsOpen = true;
        };
        SetColumn(more, 4);
        toolbar.Children.Add(more);

        var captions = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(8, 0, 0, 0) };
        MinimizeButton = Chrome(Parts.Button(Parts.Icon(LucideIcons.Minus, 14, palette.Text2), "Minimize", 46, 32, 0, palette.Hover, () => Minimize?.Invoke()));
        _maximizeGlyph = Parts.Icon(LucideIcons.Square, 12, palette.Text2);
        MaximizeButton = Chrome(Parts.Button(_maximizeGlyph, "Maximize", 46, 32, 0, palette.Hover, () => Maximize?.Invoke()));
        _closeGlyph = Parts.Icon(LucideIcons.Close, 14, palette.Text2);
        CloseButton = Chrome(Parts.Button(_closeGlyph, "Close", 46, 32, 0, palette.Hover, () => Close?.Invoke()));
        CloseButton.HoverBrush = palette.CloseHover;
        CloseButton.MouseEnter += (_, _) => _closeGlyph.Brush = Brushes.White;
        CloseButton.MouseLeave += (_, _) => _closeGlyph.Brush = palette.Text2;
        captions.Children.Add(MinimizeButton);
        captions.Children.Add(MaximizeButton);
        captions.Children.Add(CloseButton);
        SetColumn(captions, 5);
        toolbar.Children.Add(captions);
        main.Children.Add(toolbar);

        // ----- The view, the path bar and the status line -----
        SetRow(_bodyHost, 1);
        main.Children.Add(_bodyHost);
        var path = new Border { BorderBrush = palette.Line, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(12, 0, 12, 0), Child = _path, ClipToBounds = true };
        SetRow(path, 2);
        main.Children.Add(path);
        _status = Parts.Text("", 11, palette.Text3);
        _status.HorizontalAlignment = HorizontalAlignment.Center;
        var status = new Border { BorderBrush = palette.Line, BorderThickness = new Thickness(0, 1, 0, 0), Child = _status };
        SetRow(status, 3);
        main.Children.Add(status);

        SetColumnSpan(_overlay, 2);
        Panel.SetZIndex(_overlay, 5);
        Children.Add(_overlay);

        PreviewKeyDown += OnKey;
        Model.Changed += OnChanged;
        Model.SelectionChanged += OnSelection;
        Unloaded += (_, _) =>
        {
            Model.Changed -= OnChanged;
            Model.SelectionChanged -= OnSelection;
        };
        Loaded += (_, _) =>
        {
            Model.Changed -= OnChanged;
            Model.SelectionChanged -= OnSelection;
            Model.Changed += OnChanged;
            Model.SelectionChanged += OnSelection;
        };
        OnChanged();
    }

    public FinderModel Model { get; }

    public FinderPalette Palette { get; }

    public FlatButton MinimizeButton { get; }

    public FlatButton MaximizeButton { get; }

    public FlatButton CloseButton { get; }

    public Action? Minimize { get; set; }

    public Action? Maximize { get; set; }

    public Action? Close { get; set; }

    public IQuickLook? QuickLook { get; set; }

    /// <summary>The view that shows, for the tests and timings.</summary>
    internal Body? Body => _body;

    internal SidebarView Sidebar => _sidebar;

    internal string StatusText => _status.Text;

    /// <summary>The maximize glyph turns to Restore while maximized.</summary>
    public void ShowMaximized(bool maximized)
    {
        _maximizeGlyph.Data = maximized ? Parts.Restore : LucideIcons.Square;
        string name = maximized ? "Restore" : "Maximize";
        AutomationProperties.SetName(MaximizeButton, name);
        MaximizeButton.ToolTip = name;
    }

    /// <summary>Something drawn over the whole view: the shots' Quick Look and menu.</summary>
    internal void Overlay(UIElement? element)
    {
        _overlay.Children.Clear();
        if (element is not null)
            _overlay.Children.Add(element);
        _overlay.Visibility = element is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private static FlatButton Chrome(FlatButton button)
    {
        WindowChrome.SetIsHitTestVisibleInChrome(button, true);
        return button;
    }

    private void OnChanged()
    {
        _title.Text = Model.Title;
        _back.IsEnabled = Model.History.CanGoBack;
        _forward.IsEnabled = Model.History.CanGoForward;
        foreach (var (view, segment) in _segments)
            segment.On = view == Model.View;
        if (_sidebar.Tag != Model.Sidebar)
        {
            _sidebar.Tag = Model.Sidebar;
            _sidebar.Rebuild();
        }
        else
            _sidebar.Light();
        BuildPath();
        _status.Text = Model.Status;
        var body = BodyFor(Model.View);
        if (!ReferenceEquals(body, _body))
        {
            _body = body;
            _bodyHost.Child = body;
        }
        body.Reload();
        body.RevealFocus();
        // A view just shown has no layout yet: reveal the selection again once it has.
        Dispatcher.BeginInvoke(DispatcherPriority.Loaded, () => _body?.RevealFocus());
    }

    private void OnSelection()
    {
        _status.Text = Model.Status;
        _body?.RefreshSelection();
        if (QuickLook is { Shown: true } look)
        {
            if (Model.Focus >= 0 && Model.Focus < Model.Items.Count)
                look.Show(Model.Items[Model.Focus]);
            else
                look.Hide();
        }
    }

    private Body BodyFor(ViewMode view)
    {
        if (!_bodies.TryGetValue(view, out var body))
            _bodies[view] = body = view switch
            {
                ViewMode.List => new ListBody(this),
                ViewMode.Columns => new ColumnsBody(this),
                ViewMode.Gallery => new GalleryBody(this),
                _ => new IconsBody(this),
            };
        return body;
    }

    private void BuildPath()
    {
        _path.Children.Clear();
        if (Model.Location is not { } here || here.StartsWith("shell:", StringComparison.OrdinalIgnoreCase))
            return;
        var steps = new List<string>();
        for (string? at = here; !string.IsNullOrEmpty(at); at = Path.GetDirectoryName(at.TrimEnd('\\')) is { Length: > 0 } up ? (up.Length == 2 ? up + "\\" : up) : null)
        {
            steps.Insert(0, at);
            if (steps.Count > 64)
                break;
        }
        for (int i = 0; i < steps.Count; i++)
        {
            string step = steps[i];
            if (i > 0)
                _path.Children.Add(Parts.Icon(LucideIcons.ChevronRight, 11, Palette.Text3).Also(c => c.Margin = new Thickness(4, 0, 4, 0)));
            var row = Model.Sidebar.FirstOrDefault(r => Engine.Sidebar.Same(r.Path, step));
            var segment = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Cursor = Cursors.Hand };
            segment.Children.Add(Parts.Icon(row is null ? LucideIcons.Folder : SidebarView.Glyph(row.Kind), 13, Palette.Text2).Also(c => c.Margin = new Thickness(0, 0, 4, 0)));
            segment.Children.Add(Parts.Text(row?.Name ?? Engine.Sidebar.DisplayName(step), 12, Palette.Text2));
            AutomationProperties.SetName(segment, row?.Name ?? Engine.Sidebar.DisplayName(step));
            segment.MouseLeftButtonUp += (_, e) =>
            {
                _ = Model.OpenAsync(step);
                e.Handled = true;
            };
            _path.Children.Add(segment);
        }
    }

    // ----- Keys -----

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.OriginalSource is TextBox)
            return; // the rename field has its own keys
        e.Handled = Key(e.Key == System.Windows.Input.Key.System ? e.SystemKey : e.Key, Keyboard.Modifiers);
    }

    /// <summary>A key in the window (or in Quick Look, which passes its keys here); true when Finder used it.</summary>
    public bool Key(Key key, ModifierKeys modifiers)
    {
        bool ctrl = (modifiers & ModifierKeys.Control) != 0, shift = (modifiers & ModifierKeys.Shift) != 0, alt = (modifiers & ModifierKeys.Alt) != 0;
        switch (key)
        {
            case System.Windows.Input.Key.Left when alt:
            case System.Windows.Input.Key.Back:
                _ = Model.BackAsync();
                return true;
            case System.Windows.Input.Key.Right when alt:
                _ = Model.ForwardAsync();
                return true;
            case System.Windows.Input.Key.Up when alt:
                _ = Model.UpAsync();
                return true;
            case System.Windows.Input.Key.Down when ctrl:
            case System.Windows.Input.Key.O when ctrl:
                OpenSelection();
                return true;
            case System.Windows.Input.Key.Space:
                ToggleQuickLook();
                return true;
            case System.Windows.Input.Key.Escape when QuickLook is { Shown: true } look:
                look.Hide();
                return true;
            case System.Windows.Input.Key.Enter:
            case System.Windows.Input.Key.F2:
                Model.BeginRename();
                return true;
            case System.Windows.Input.Key.Delete:
                _ = Model.RecycleAsync();
                return true;
            case System.Windows.Input.Key.A when ctrl:
                Model.SelectAll();
                return true;
            case System.Windows.Input.Key.C when ctrl && shift:
                _ = Model.CopyPathAsync();
                return true;
            case System.Windows.Input.Key.C when ctrl:
                _ = Model.CopyAsync(cut: false);
                return true;
            case System.Windows.Input.Key.X when ctrl:
                _ = Model.CopyAsync(cut: true);
                return true;
            case System.Windows.Input.Key.V when ctrl:
                _ = Model.PasteAsync();
                return true;
            case System.Windows.Input.Key.N when ctrl && shift:
                _ = Model.NewFolderAsync();
                return true;
            case System.Windows.Input.Key.F5:
                Model.RefreshSidebar();
                _ = Model.ReloadAsync();
                return true;
            case System.Windows.Input.Key.D1 when ctrl:
                Model.SetView(ViewMode.Icons);
                return true;
            case System.Windows.Input.Key.D2 when ctrl:
                Model.SetView(ViewMode.List);
                return true;
            case System.Windows.Input.Key.D3 when ctrl:
                Model.SetView(ViewMode.Columns);
                return true;
            case System.Windows.Input.Key.D4 when ctrl:
                Model.SetView(ViewMode.Gallery);
                return true;
            default:
                return !ctrl && !alt && _body is { } body && body.Key(key, shift);
        }
    }

    private void OpenSelection()
    {
        foreach (var item in Model.Selected.Take(16).ToList())
            Open(item);
    }

    private void ToggleQuickLook()
    {
        if (QuickLook is not { } look)
            return;
        if (look.Shown)
            look.Hide();
        else if (Model.Focus >= 0 && Model.Focus < Model.Items.Count)
            look.Show(Model.Items[Model.Focus]);
    }

    // ----- IFinderHost -----

    public void Open(FinderItem item) => _ = Model.OpenItemAsync(item);

    public ContextMenu Menu(bool onItems)
    {
        var menu = new ContextMenu();
        MenuItem Item(string header, Action act, string? keys = null, bool enabled = true)
        {
            var item = new MenuItem { Header = header, InputGestureText = keys ?? "", IsEnabled = enabled };
            item.Click += (_, _) => act();
            menu.Items.Add(item);
            return item;
        }
        if (onItems && Model.Selected.Count > 0)
        {
            bool one = Model.Selected.Count == 1;
            var first = Model.Selected[0];
            Item("Open", OpenSelection);
            Item("Open with", () => Model.Services.OpenWith(first.Path, Model.Owner()), enabled: one && !first.IsFolder);
            Item("Quick Look", ToggleQuickLook, "Space");
            menu.Items.Add(new Separator());
            Item("Rename", Model.BeginRename, "F2", one);
            Item("Copy", () => _ = Model.CopyAsync(cut: false), "Ctrl+C", Model.Services.Cut is not null);
            Item("Cut", () => _ = Model.CopyAsync(cut: true), "Ctrl+X", Model.Services.Cut is not null);
            Item("Compress", () => _ = Model.CompressAsync());
            menu.Items.Add(new Separator());
            Item("Show in Explorer", () => Model.Services.ShowInExplorer(first.Path));
            Item("Copy as path", () => _ = Model.CopyPathAsync(), "Ctrl+Shift+C", Model.Services.Clipboard is not null);
            menu.Items.Add(new Separator());
            Item("Move to Recycle Bin", () => _ = Model.RecycleAsync(), "Del", FinderModel.RecycleOffered);
        }
        else
        {
            Item("New folder", () => _ = Model.NewFolderAsync(), "Ctrl+Shift+N", Model.Location is not null);
            Item("Paste", () => _ = Model.PasteAsync(), "Ctrl+V", Model.Services.Clipboard is not null);
            menu.Items.Add(new Separator());
            Item("Show in Explorer", () => { if (Model.Location is { } here) Model.Services.Launch(here); });
        }
        return menu;
    }

    private ContextMenu MoreMenu()
    {
        var menu = new ContextMenu();
        var folder = new MenuItem { Header = "New folder", InputGestureText = "Ctrl+Shift+N", IsEnabled = Model.Location is not null };
        folder.Click += (_, _) => _ = Model.NewFolderAsync();
        menu.Items.Add(folder);
        menu.Items.Add(new Separator());
        var sort = new MenuItem { Header = "Sort by" };
        foreach (var (column, name) in new[] { (SortColumn.Name, "Name"), (SortColumn.Modified, "Date modified"), (SortColumn.Size, "Size"), (SortColumn.Kind, "Kind") })
        {
            var item = new MenuItem { Header = name, IsCheckable = true, IsChecked = Model.SortBy == column };
            item.Click += (_, _) => Model.Sort(column);
            sort.Items.Add(item);
        }
        menu.Items.Add(sort);
        var hidden = new MenuItem { Header = "Hidden files", IsCheckable = true, IsChecked = Model.Settings.ShowHidden };
        hidden.Click += (_, _) => Model.SetShowHidden(hidden.IsChecked);
        menu.Items.Add(hidden);
        return menu;
    }

    public void Drag(DependencyObject source)
    {
        if (Model.Selected.Count == 0)
            return;
        var data = new DataObject(DataFormats.FileDrop, Model.Selected.Select(s => s.Path).ToArray());
        try { DragDrop.DoDragDrop(source, data, DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link); }
        catch (Exception ex) when (ex is System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            Debug.WriteLine(ex);
        }
    }

    public void DropFiles(DragEventArgs e, string folder)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files)
            return;
        ItemInput.Effects(e, folder);
        if (e.Effects == DragDropEffects.None)
            return;
        _ = Model.TransferAsync(files, folder, move: e.Effects == DragDropEffects.Move);
    }
}

internal static class FinderExtensions
{
    /// <summary>Sets something on an element inline: <c>Parts.Line(...).Also(l =&gt; Grid.SetColumnSpan(l, 6))</c>.</summary>
    public static T Also<T>(this T value, Action<T> act)
    {
        act(value);
        return value;
    }
}
