// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.Features.Finder.Engine;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder.Views;

/// <summary>A view of the folder's items: Icons, List, Columns or Gallery.</summary>
internal abstract class Body : Grid
{
    protected Body(IFinderHost host)
    {
        Host = host;
        Background = Brushes.Transparent; // the background takes clicks, the menu and drops
        AllowDrop = true;
        MouseLeftButtonDown += (_, e) =>
        {
            Host.Model.ClearSelection();
            (VisualTreeHelper.GetParent(this) as UIElement)?.Focus();
        };
        MouseRightButtonUp += (_, e) =>
        {
            Host.Model.ClearSelection();
            var menu = Host.Menu(onItems: false);
            menu.PlacementTarget = this;
            menu.IsOpen = true;
            e.Handled = true;
        };
        DragOver += (_, e) =>
        {
            if (Host.Model.Location is { } here)
                ItemInput.Effects(e, here);
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            if (Host.Model.Location is { } here)
                Host.DropFiles(e, here);
            e.Handled = true;
        };
    }

    protected IFinderHost Host { get; }

    protected FinderModel Model => Host.Model;

    protected FinderPalette Palette => Host.Palette;

    /// <summary>The folder or its order changed.</summary>
    public abstract void Reload();

    public abstract void RefreshSelection();

    /// <summary>The arrows, Home and End; true when the view took the key.</summary>
    public abstract bool Key(Key key, bool shift);

    /// <summary>Scrolls the focused item into view.</summary>
    public abstract void RevealFocus();

    /// <summary>The view's list, for the timings: scrolled a frame at a time.</summary>
    public abstract ScrollViewer? Scroller { get; }

    protected bool Arrow(Key key, bool shift, int across, int down)
    {
        int delta = key switch
        {
            System.Windows.Input.Key.Left => -across,
            System.Windows.Input.Key.Right => across,
            System.Windows.Input.Key.Up => -down,
            System.Windows.Input.Key.Down => down,
            System.Windows.Input.Key.Home => -Model.Items.Count,
            System.Windows.Input.Key.End => Model.Items.Count,
            _ => 0,
        };
        if (delta == 0)
            return false;
        Model.Move(delta, shift);
        RevealFocus();
        return true;
    }
}

// ---------------------------------------------------------------- Icons

/// <summary>Icons: 96-wide items in rows, 64 pictures, two lines of name. Rows are virtualized.</summary>
internal sealed class IconsBody : Body
{
    public const double TileWidth = 96, GapX = 10, RowHeight = 102, GapY = 14, Pad = 18;

    private readonly RowList _rows;

    public IconsBody(IFinderHost host) : base(host)
    {
        _rows = new RowList(() => new IconRow(this), Orientation.Vertical, new Thickness(Pad, Pad, Pad - GapX, Pad - GapY));
        Children.Add(_rows);
        SizeChanged += (_, e) =>
        {
            if (Fit(e.NewSize.Width) != Columns)
                Reload();
        };
    }

    public int Columns { get; private set; } = 1;

    public override ScrollViewer? Scroller => _rows.Scroller;

    private static int Fit(double width) => Math.Max(1, (int)((width - 2 * Pad + GapX) / (TileWidth + GapX)));

    public override void Reload()
    {
        Columns = Fit(ActualWidth > 0 ? ActualWidth : Width);
        _rows.Show((Model.Items.Count + Columns - 1) / Columns);
    }

    public override void RefreshSelection()
    {
        foreach (var row in _rows.Live)
            row.Refresh();
    }

    public override bool Key(Key key, bool shift) => Arrow(key, shift, 1, Columns);

    public override void RevealFocus()
    {
        if (Model.Focus < 0)
            return;
        int row = Model.Focus / Columns;
        _rows.Reveal(row * (RowHeight + GapY), row * (RowHeight + GapY) + RowHeight);
    }

    internal IFinderHost FinderHost => Host;

    private sealed class IconRow : Panel, IRow
    {
        private readonly IconsBody _body;

        public IconRow(IconsBody body)
        {
            _body = body;
            Height = RowHeight + GapY;
        }

        public void Bind(int index)
        {
            int columns = _body.Columns;
            while (Children.Count < columns)
                Children.Add(new IconTile(_body.FinderHost));
            for (int i = 0; i < Children.Count; i++)
            {
                var tile = (IconTile)Children[i];
                int at = index * columns + i;
                bool shows = i < columns && at < _body.Model.Items.Count;
                tile.Visibility = shows ? Visibility.Visible : Visibility.Collapsed;
                tile.Bind(shows ? at : -1);
            }
        }

        public void Refresh()
        {
            foreach (IconTile tile in Children)
                tile.Refresh();
        }

        protected override Size MeasureOverride(Size available)
        {
            foreach (UIElement child in Children)
                child.Measure(new Size(TileWidth, RowHeight));
            return new Size(_body.Columns * (TileWidth + GapX), RowHeight + GapY);
        }

        protected override Size ArrangeOverride(Size final)
        {
            for (int i = 0; i < Children.Count; i++)
                Children[i].Arrange(new Rect(i * (TileWidth + GapX), 0, TileWidth, RowHeight));
            return final;
        }
    }

    private sealed class IconTile : Grid
    {
        private readonly IFinderHost _host;
        private readonly Border _frame, _label;
        private readonly ItemPicture _picture;
        private readonly TextBlock _name;
        private int _index = -1;

        public IconTile(IFinderHost host)
        {
            _host = host;
            Background = Brushes.Transparent;
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(64) });
            RowDefinitions.Add(new RowDefinition { Height = new GridLength(6) });
            RowDefinitions.Add(new RowDefinition());
            _picture = new ItemPicture(64, host.Palette, host.Model.Services.Thumbnails);
            _frame = new Border { Width = 80, Height = 64, CornerRadius = new CornerRadius(8), Child = _picture };
            Children.Add(_frame);
            _name = new TextBlock
            {
                FontFamily = Parts.Font,
                FontSize = 12,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                LineHeight = 15,
                LineStackingStrategy = LineStackingStrategy.BlockLineHeight,
                MaxHeight = 30,
            };
            _label = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 1, 4, 1), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Top, MaxWidth = TileWidth, Child = _name };
            SetRow(_label, 2);
            Children.Add(_label);
            ItemInput.Attach(this, host, () => _index);
        }

        public void Bind(int index)
        {
            _index = index;
            var items = _host.Model.Items;
            var item = index >= 0 && index < items.Count ? items[index] : null;
            _picture.Item = item;
            _name.Text = item?.DisplayName ?? "";
            Refresh();
        }

        public void Refresh()
        {
            var model = _host.Model;
            var palette = _host.Palette;
            var item = _index >= 0 && _index < model.Items.Count ? model.Items[_index] : null;
            bool selected = item is not null && model.IsSelected(item);
            _frame.Background = selected ? palette.SelSoft : Brushes.Transparent;
            _label.Background = selected ? palette.Sel : Brushes.Transparent;
            _name.Foreground = selected ? palette.OnSel : palette.Text;
            Opacity = item is not null && model.IsCut(item) ? 0.5 : 1;
            bool renaming = item is not null && ReferenceEquals(model.Renaming, item);
            if (renaming && _label.Child is not TextBox)
                _label.Child = ItemInput.RenameBox(_host, item!, 12, TextAlignment.Center);
            else if (!renaming && _label.Child is TextBox)
                _label.Child = _name;
        }
    }
}

// ---------------------------------------------------------------- List

/// <summary>List: Name, Date modified, Size and Kind, sorted by a click on a header; 26-high rows, every other one striped.</summary>
internal sealed class ListBody : Body
{
    public const double RowHeight = 26;
    private static readonly double[] Fixed = [170, 90, 170];

    private readonly RowList _rows;
    private readonly Grid _header;
    private readonly Dictionary<SortColumn, LucideIcon> _arrows = [];

    public ListBody(IFinderHost host) : base(host)
    {
        RowDefinitions.Add(new RowDefinition { Height = new GridLength(28) });
        RowDefinitions.Add(new RowDefinition());
        _header = Columns();
        _header.Background = Brushes.Transparent;
        var line = Parts.Line(Palette.Line);
        Grid.SetColumnSpan(line, 4);
        _header.Children.Add(line);
        Header(0, "Name", SortColumn.Name);
        Header(1, "Date modified", SortColumn.Modified);
        Header(2, "Size", SortColumn.Size);
        Header(3, "Kind", SortColumn.Kind);
        Children.Add(_header);
        _rows = new RowList(() => new ListRow(this), Orientation.Vertical, new Thickness(0));
        SetRow(_rows, 1);
        Children.Add(_rows);
    }

    public override ScrollViewer? Scroller => _rows.Scroller;

    internal IFinderHost FinderHost => Host;

    internal static Grid Columns()
    {
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star), MinWidth = 160 });
        foreach (double width in Fixed)
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(width) });
        return grid;
    }

    private void Header(int column, string name, SortColumn sort)
    {
        var text = Parts.Text(name, 11, Palette.Text3, FontWeights.SemiBold);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 0, 10, 0), VerticalAlignment = VerticalAlignment.Center };
        row.Children.Add(text);
        var arrow = new LucideIcon { Size = 10, Brush = Palette.Text3, Margin = new Thickness(4, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center };
        _arrows[sort] = arrow;
        row.Children.Add(arrow);
        var cell = new Border { Background = Brushes.Transparent, Child = row, Cursor = Cursors.Hand };
        System.Windows.Automation.AutomationProperties.SetName(cell, name);
        cell.MouseLeftButtonUp += (_, e) =>
        {
            Model.Sort(sort);
            e.Handled = true;
        };
        cell.MouseLeftButtonDown += (_, e) => e.Handled = true;
        Grid.SetColumn(cell, column);
        _header.Children.Add(cell);
    }

    public override void Reload()
    {
        foreach (var (column, arrow) in _arrows)
        {
            arrow.Visibility = column == Model.SortBy ? Visibility.Visible : Visibility.Collapsed;
            arrow.Data = Model.SortAscending ? LucideIcons.Up : LucideIcons.Down;
        }
        _rows.Show(Model.Items.Count);
    }

    public override void RefreshSelection()
    {
        foreach (var row in _rows.Live)
            row.Refresh();
    }

    public override bool Key(Key key, bool shift) => key is not (System.Windows.Input.Key.Left or System.Windows.Input.Key.Right) && Arrow(key, shift, 0, 1);

    public override void RevealFocus()
    {
        if (Model.Focus >= 0)
            _rows.Reveal(Model.Focus * RowHeight, (Model.Focus + 1) * RowHeight);
    }

    private sealed class ListRow : Grid, IRow
    {
        private readonly ListBody _body;
        private readonly Border _back;
        private readonly ItemPicture _picture;
        private readonly TextBlock _name, _date, _size, _kind;
        private readonly Border _nameCell;
        private int _index = -1;

        public ListRow(ListBody body)
        {
            _body = body;
            Height = RowHeight;
            foreach (var definition in Columns().ColumnDefinitions.ToList())
                ColumnDefinitions.Add(new ColumnDefinition { Width = definition.Width, MinWidth = definition.MinWidth });
            _back = new Border();
            SetColumnSpan(_back, 4);
            Children.Add(_back);
            _picture = new ItemPicture(16, body.Palette, body.Model.Services.Thumbnails) { Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            _name = Parts.Text("", 13, body.Palette.Text);
            var name = new DockPanel { Margin = new Thickness(10, 0, 10, 0) };
            DockPanel.SetDock(_picture, Dock.Left);
            name.Children.Add(_picture);
            _nameCell = new Border { Child = _name, VerticalAlignment = VerticalAlignment.Center };
            name.Children.Add(_nameCell);
            Children.Add(name);
            _date = Cell(1);
            _size = Cell(2);
            _kind = Cell(3);
            ItemInput.Attach(this, body.FinderHost, () => _index);
        }

        private TextBlock Cell(int column)
        {
            var text = Parts.Text("", 13, _body.Palette.Text2);
            text.Margin = new Thickness(10, 0, 10, 0);
            SetColumn(text, column);
            Children.Add(text);
            return text;
        }

        public void Bind(int index)
        {
            _index = index;
            var model = _body.Model;
            var item = model.Items[index];
            _picture.Item = item;
            _name.Text = item.DisplayName;
            _date.Text = FinderFormat.Date(item.Modified, model.Services.Now());
            _size.Text = item.IsFolder ? "—" : FinderFormat.Size(item.Size);
            _kind.Text = model.Kind(item);
            Refresh();
        }

        public void Refresh()
        {
            var model = _body.Model;
            var palette = _body.Palette;
            if (_index < 0 || _index >= model.Items.Count)
                return;
            var item = model.Items[_index];
            bool selected = model.IsSelected(item);
            _back.Background = selected ? palette.Sel : _index % 2 == 0 ? palette.Stripe : Brushes.Transparent;
            _name.Foreground = selected ? palette.OnSel : palette.Text;
            _date.Foreground = _size.Foreground = _kind.Foreground = selected ? palette.OnSel : palette.Text2;
            Opacity = model.IsCut(item) ? 0.5 : 1;
            bool renaming = ReferenceEquals(model.Renaming, item);
            if (renaming && _nameCell.Child is not TextBox)
                _nameCell.Child = ItemInput.RenameBox(_body.FinderHost, item, 13, TextAlignment.Left);
            else if (!renaming && _nameCell.Child is TextBox)
                _nameCell.Child = _name;
        }
    }
}
