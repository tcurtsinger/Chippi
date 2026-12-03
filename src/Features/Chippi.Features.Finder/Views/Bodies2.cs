// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.Features.Finder.Engine;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder.Views;

// ---------------------------------------------------------------- Columns

/// <summary>
/// Columns: the folder above (this one lit), this folder, and the selected folder's items; a selected file shows its
/// preview beside them. Each column is 220 wide with 24-high rows.
/// </summary>
internal sealed class ColumnsBody : Body
{
    public const double ColumnWidth = 220, RowHeight = 24;

    private readonly StackPanel _columns = new() { Orientation = Orientation.Horizontal };
    private readonly ScrollViewer _scroller;
    private readonly Border _preview = new();
    private readonly Column _parent, _here, _child;
    private CancellationTokenSource? _loading;

    public ColumnsBody(IFinderHost host) : base(host)
    {
        ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        ColumnDefinitions.Add(new ColumnDefinition());
        _parent = new Column(this, Side.Parent);
        _here = new Column(this, Side.Here);
        _child = new Column(this, Side.Child);
        _columns.Children.Add(_parent);
        _columns.Children.Add(_here);
        _columns.Children.Add(_child);
        _scroller = new ScrollViewer
        {
            Content = _columns,
            HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled,
            Focusable = false,
        };
        Children.Add(_scroller);
        SetColumn(_preview, 1);
        Children.Add(_preview);
        SizeChanged += (_, e) => _scroller.MaxWidth = Math.Max(ColumnWidth, e.NewSize.Width - 240);
    }

    public override ScrollViewer? Scroller => _here.Rows.Scroller;

    internal IFinderHost FinderHost => Host;

    private enum Side { Parent, Here, Child }

    public override void Reload()
    {
        _here.Show(Model.Items);
        _loading?.Cancel();
        var cancel = _loading = new CancellationTokenSource();
        string? parent = Model.Location is { } here ? Path.GetDirectoryName(here.TrimEnd('\\')) : null;
        if (parent is { Length: 2 })
            parent += "\\";
        _parent.Folder = parent;
        _parent.Show([]);
        _parent.Visibility = parent is null ? Visibility.Collapsed : Visibility.Visible;
        if (parent is not null)
            _ = LoadAsync(_parent, parent, cancel.Token);
        RefreshSelection();
    }

    private async Task LoadAsync(Column column, string folder, CancellationToken cancel)
    {
        try
        {
            var listing = await Model.Services.Read(folder, Model.Settings.ShowHidden, cancel);
            if (cancel.IsCancellationRequested)
                return;
            column.Show(FinderSort.Sort(listing.Items, SortColumn.Name, true, Model.Kind));
            if (column == _parent)
                column.Rows.Reveal(column.LitIndex * RowHeight, (column.LitIndex + 1) * RowHeight);
        }
        catch (OperationCanceledException) { }
    }

    private CancellationTokenSource? _childLoading;

    public override void RefreshSelection()
    {
        _parent.Refresh();
        _here.Refresh();
        var selected = Model.Selected.Count == 1 ? Model.Selected[0] : null;
        if (selected is { IsFolder: true })
        {
            if (!string.Equals(_child.Folder, selected.Path, StringComparison.OrdinalIgnoreCase))
            {
                _child.Folder = selected.Path;
                _child.Show([]);
                _childLoading?.Cancel();
                _childLoading = new CancellationTokenSource();
                _ = LoadAsync(_child, selected.Path, _childLoading.Token);
            }
            _child.Visibility = Visibility.Visible;
            _preview.Child = null;
        }
        else
        {
            _child.Folder = null;
            _child.Visibility = Visibility.Collapsed;
            _preview.Child = selected is null ? null : Preview(selected);
        }
    }

    private FrameworkElement Preview(FinderItem item)
    {
        var panel = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(24) };
        var frame = new Border { Width = 220, Height = 150, CornerRadius = new CornerRadius(8), ClipToBounds = true };
        frame.Child = new ItemPicture(150, Palette, Model.Services.Thumbnails) { Item = item, HorizontalAlignment = HorizontalAlignment.Center };
        panel.Children.Add(frame);
        var name = Parts.Text(item.DisplayName, 14, Palette.Text, FontWeights.SemiBold);
        name.HorizontalAlignment = HorizontalAlignment.Center;
        name.Margin = new Thickness(0, 10, 0, 10);
        panel.Children.Add(name);
        var facts = new Grid { HorizontalAlignment = HorizontalAlignment.Center };
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        facts.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        void Fact(string label, string value)
        {
            int row = facts.RowDefinitions.Count;
            facts.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
            var key = Parts.Text(label, 12, Palette.Text3);
            key.HorizontalAlignment = HorizontalAlignment.Right;
            key.Margin = new Thickness(0, 0, 12, 0);
            Grid.SetRow(key, row);
            facts.Children.Add(key);
            var text = Parts.Text(value, 12, Palette.Text);
            Grid.SetRow(text, row);
            Grid.SetColumn(text, 1);
            facts.Children.Add(text);
        }
        Fact("Kind", Model.Kind(item));
        Fact("Size", FinderFormat.Size(item.Size));
        Fact("Modified", FinderFormat.Date(item.Modified, Model.Services.Now()));
        panel.Children.Add(facts);
        return panel;
    }

    public override bool Key(Key key, bool shift)
    {
        switch (key)
        {
            case System.Windows.Input.Key.Right when Model.Selected is [{ IsFolder: true } folder]:
                _ = OpenInto(folder.Path, null);
                return true;
            case System.Windows.Input.Key.Left:
                _ = Model.UpAsync();
                return true;
            default:
                return key is not System.Windows.Input.Key.Right && Arrow(key, shift, 0, 1);
        }
    }

    private async Task OpenInto(string folder, string? select)
    {
        await Model.OpenAsync(folder);
        if (select is not null)
            Model.SelectPath(select);
        else if (Model.Items.Count > 0)
            Model.Click(0, false, false);
    }

    public override void RevealFocus()
    {
        if (Model.Focus >= 0)
            _here.Rows.Reveal(Model.Focus * RowHeight, (Model.Focus + 1) * RowHeight);
    }

    private sealed class Column : Border
    {
        private readonly ColumnsBody _body;
        private readonly Side _side;
        private IReadOnlyList<FinderItem> _items = [];

        public Column(ColumnsBody body, Side side)
        {
            _body = body;
            _side = side;
            Width = ColumnWidth;
            BorderBrush = body.Palette.Line;
            BorderThickness = new Thickness(0, 0, 1, 0);
            Rows = new RowList(() => new ColumnRow(this), Orientation.Vertical, new Thickness(4));
            Child = Rows;
        }

        public RowList Rows { get; }

        public string? Folder { get; set; }

        public FinderModel Model => _body.Model;

        public FinderPalette Palette => _body.Palette;

        public IFinderHost Host => _body.FinderHost;

        public IReadOnlyList<FinderItem> Items => _items;

        public bool Main => _side == Side.Here;

        public int LitIndex => _side == Side.Parent && Model.Location is { } here
            ? _items.ToList().FindIndex(i => Sidebar.Same(i.Path, here)) : -1;

        public void Show(IReadOnlyList<FinderItem> items)
        {
            _items = items;
            Rows.Show(items.Count);
        }

        public void Refresh()
        {
            foreach (var row in Rows.Live)
                row.Refresh();
        }

        public bool Selected(FinderItem item) => Main && Model.IsSelected(item);

        public bool Lit(FinderItem item) => _side == Side.Parent && Model.Location is { } here && Sidebar.Same(item.Path, here);

        /// <summary>A click in a side column goes there: the folder above, or into the selected folder.</summary>
        public void Press(FinderItem item)
        {
            if (_side == Side.Parent)
                _ = item.IsFolder ? Model.OpenAsync(item.Path) : _body.OpenInto(Folder!, item.Path);
            else if (_side == Side.Child && Folder is { } folder)
                _ = _body.OpenInto(folder, item.Path);
        }
    }

    private sealed class ColumnRow : Border, IRow
    {
        private readonly Column _column;
        private readonly ItemPicture _picture;
        private readonly TextBlock _name;
        private readonly LucideIcon _chevron;
        private int _index = -1;

        public ColumnRow(Column column)
        {
            _column = column;
            Height = RowHeight;
            CornerRadius = new CornerRadius(5);
            Padding = new Thickness(8, 0, 8, 0);
            var row = new DockPanel();
            _picture = new ItemPicture(16, column.Palette, column.Model.Services.Thumbnails) { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            DockPanel.SetDock(_picture, Dock.Left);
            row.Children.Add(_picture);
            _chevron = Parts.Icon(LucideIcons.ChevronRight, 12, column.Palette.Text3);
            DockPanel.SetDock(_chevron, Dock.Right);
            row.Children.Add(_chevron);
            _name = Parts.Text("", 13, column.Palette.Text);
            row.Children.Add(_name);
            Child = row;
            if (column.Main)
                ItemInput.Attach(this, column.Host, () => _index);
            else
            {
                Background = Brushes.Transparent;
                MouseLeftButtonDown += (_, e) =>
                {
                    if (_index >= 0 && _index < _column.Items.Count)
                        _column.Press(_column.Items[_index]);
                    e.Handled = true;
                };
            }
        }

        public void Bind(int index)
        {
            _index = index;
            var items = _column.Main ? _column.Model.Items : _column.Items;
            if (index >= items.Count)
                return;
            var item = items[index];
            _picture.Item = item;
            _name.Text = item.DisplayName;
            _chevron.Visibility = item.IsFolder ? Visibility.Visible : Visibility.Hidden;
            Refresh();
        }

        public void Refresh()
        {
            var items = _column.Main ? _column.Model.Items : _column.Items;
            if (_index < 0 || _index >= items.Count)
                return;
            var item = items[_index];
            var palette = _column.Palette;
            bool selected = _column.Selected(item);
            Background = selected ? palette.Sel : _column.Lit(item) ? palette.SelSoft : Brushes.Transparent;
            _name.Foreground = selected ? palette.OnSel : palette.Text;
            _chevron.Brush = selected ? palette.OnSel : palette.Text3;
        }
    }
}

// ---------------------------------------------------------------- Gallery

/// <summary>Gallery: the selected item large on a stage, and a strip of every item under it.</summary>
internal sealed class GalleryBody : Body
{
    public const double StripHeight = 90, ThumbWidth = 72, ThumbHeight = 52, ThumbGap = 8;

    private readonly RowList _strip;
    private readonly ItemPicture _stage;
    private readonly TextBlock _name;

    public GalleryBody(IFinderHost host) : base(host)
    {
        RowDefinitions.Add(new RowDefinition());
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(StripHeight) });
        var stage = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        _stage = new ItemPicture(320, Palette, Model.Services.Thumbnails);
        stage.Children.Add(_stage);
        _name = Parts.Text("", 13, Palette.Text2);
        _name.HorizontalAlignment = HorizontalAlignment.Center;
        _name.Margin = new Thickness(0, 12, 0, 0);
        stage.Children.Add(_name);
        Children.Add(stage);
        var strip = new Border { BorderBrush = Palette.Line, BorderThickness = new Thickness(0, 1, 0, 0) };
        _strip = new RowList(() => new Thumb(this), Orientation.Horizontal, new Thickness(10, 10, 10 - ThumbGap, 0));
        strip.Child = _strip;
        SetRow(strip, 1);
        Children.Add(strip);
    }

    public override ScrollViewer? Scroller => _strip.Scroller;

    internal IFinderHost FinderHost => Host;

    public override void Reload()
    {
        _strip.Show(Model.Items.Count);
        if (Model.Selected.Count == 0 && Model.Items.Count > 0)
            Model.Click(0, false, false);
        else
            RefreshSelection();
    }

    public override void RefreshSelection()
    {
        var item = Model.Focus >= 0 && Model.Focus < Model.Items.Count ? Model.Items[Model.Focus] : null;
        _stage.Item = item;
        _name.Text = item?.DisplayName ?? "";
        foreach (var row in _strip.Live)
            row.Refresh();
    }

    public override bool Key(Key key, bool shift) => Arrow(key, shift, 1, 1);

    public override void RevealFocus()
    {
        if (Model.Focus >= 0)
            _strip.Reveal(Model.Focus * (ThumbWidth + ThumbGap), Model.Focus * (ThumbWidth + ThumbGap) + ThumbWidth);
    }

    private sealed class Thumb : Border, IRow
    {
        private readonly GalleryBody _body;
        private readonly ItemPicture _picture;
        private int _index = -1;

        public Thumb(GalleryBody body)
        {
            _body = body;
            Width = ThumbWidth + 6;
            Height = ThumbHeight + 6;
            Margin = new Thickness(-3, 0, ThumbGap - 3, 0);
            BorderThickness = new Thickness(3);
            Padding = new Thickness(0);
            CornerRadius = new CornerRadius(6);
            VerticalAlignment = VerticalAlignment.Center;
            Background = Brushes.Transparent;
            _picture = new ItemPicture(ThumbHeight, body.Palette, body.Model.Services.Thumbnails) { HorizontalAlignment = HorizontalAlignment.Center };
            Child = _picture;
            ItemInput.Attach(this, body.FinderHost, () => _index);
        }

        public void Bind(int index)
        {
            _index = index;
            _picture.Item = index < _body.Model.Items.Count ? _body.Model.Items[index] : null;
            Refresh();
        }

        public void Refresh() => BorderBrush = _index == _body.Model.Focus ? _body.Palette.Sel : Brushes.Transparent;
    }
}
