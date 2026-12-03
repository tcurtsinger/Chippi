// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.Features.Finder.Engine;

namespace Chippi.Features.Finder.Views;

/// <summary>What a view asks of the window it's in.</summary>
internal interface IFinderHost
{
    FinderModel Model { get; }

    FinderPalette Palette { get; }

    /// <summary>The menu for the selection, or for the folder's background.</summary>
    ContextMenu Menu(bool onItems);

    /// <summary>Drags the selection out as files.</summary>
    void Drag(DependencyObject source);

    /// <summary>Files dropped on a folder item, or on the view (the folder that shows).</summary>
    void DropFiles(DragEventArgs e, string folder);

    void Open(FinderItem item);
}

/// <summary>Clicks, double-clicks, drags, the menu and drops on one item's element, for every view.</summary>
internal static class ItemInput
{
    public static void Attach(FrameworkElement element, IFinderHost host, Func<int> index)
    {
        Point? down = null;
        element.MouseLeftButtonDown += (_, e) =>
        {
            int at = index();
            if (at < 0)
                return;
            var model = host.Model;
            if (e.ClickCount == 2)
            {
                if (at < model.Items.Count)
                    host.Open(model.Items[at]);
                e.Handled = true;
                return;
            }
            // A press on a selected item keeps the selection, so a drag takes all of it; the click lands on release.
            bool keep = !Parts.Ctrl && !Parts.Shift && at < model.Items.Count && model.IsSelected(model.Items[at]) && model.Selected.Count > 1;
            if (!keep)
                model.Click(at, Parts.Ctrl, Parts.Shift);
            down = e.GetPosition(element);
            FocusHost(element);
            e.Handled = true;
        };
        element.MouseLeftButtonUp += (_, e) =>
        {
            if (down is not null && !Parts.Ctrl && !Parts.Shift && index() is int at and >= 0 && host.Model.Selected.Count > 1)
                host.Model.Click(at, false, false);
            down = null;
        };
        element.MouseMove += (_, e) =>
        {
            if (down is not { } start || e.LeftButton != MouseButtonState.Pressed)
            {
                down = null;
                return;
            }
            var now = e.GetPosition(element);
            if (Math.Abs(now.X - start.X) < SystemParameters.MinimumHorizontalDragDistance
                && Math.Abs(now.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
                return;
            down = null;
            host.Drag(element);
        };
        element.MouseRightButtonUp += (_, e) =>
        {
            int at = index();
            if (at < 0)
                return;
            host.Model.Press(at);
            var menu = host.Menu(onItems: true);
            menu.PlacementTarget = element;
            menu.IsOpen = true;
            e.Handled = true;
        };
        element.AllowDrop = true;
        element.DragOver += (_, e) =>
        {
            if (Target(host, index()) is { } folder)
                Effects(e, folder);
            else
                return;
            e.Handled = true;
        };
        element.Drop += (_, e) =>
        {
            if (Target(host, index()) is not { } folder)
                return;
            host.DropFiles(e, folder);
            e.Handled = true;
        };
    }

    // A folder item takes a drop; a file passes it to the view (the folder that shows).
    private static string? Target(IFinderHost host, int index) =>
        index >= 0 && index < host.Model.Items.Count && host.Model.Items[index] is { IsFolder: true } item ? item.Path : null;

    /// <summary>Copy across drives, move on the same one; Ctrl copies, Shift moves, as Explorer does.</summary>
    public static void Effects(DragEventArgs e, string folder)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] { Length: > 0 } files || files.Any(f => Sidebar.Same(f, folder)))
        {
            e.Effects = DragDropEffects.None;
            return;
        }
        bool move = (e.KeyStates & DragDropKeyStates.ShiftKey) != 0
            || ((e.KeyStates & DragDropKeyStates.ControlKey) == 0 && FinderModel.DropMoves(files, folder));
        e.Effects = (move ? DragDropEffects.Move : DragDropEffects.Copy) & e.AllowedEffects;
        if (e.Effects == DragDropEffects.None)
            e.Effects = e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Move);
    }

    private static void FocusHost(DependencyObject element)
    {
        for (var at = element; at is not null; at = VisualTreeHelper.GetParent(at))
            if (at is FinderView view)
            {
                view.Focus();
                return;
            }
    }

    /// <summary>The rename field: the name selected without its extension; Enter renames, Esc doesn't.</summary>
    public static TextBox RenameBox(IFinderHost host, FinderItem item, double size, TextAlignment alignment)
    {
        var palette = host.Palette;
        var box = new TextBox
        {
            Text = item.Name,
            FontFamily = Parts.Font,
            FontSize = size,
            TextAlignment = alignment,
            Foreground = palette.Text,
            Background = palette.Window,
            CaretBrush = palette.Text,
            SelectionBrush = palette.Sel,
            BorderBrush = palette.Sel,
            BorderThickness = new Thickness(1),
            Padding = new Thickness(2, 0, 2, 0),
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        bool done = false;
        void Commit(bool keep)
        {
            if (done)
                return;
            done = true;
            if (keep)
                _ = host.Model.RenameAsync(item, box.Text);
            else
                host.Model.CancelRename();
        }
        box.Loaded += (_, _) =>
        {
            box.Focus();
            int stem = item.IsFolder ? item.Name.Length : Path.GetFileNameWithoutExtension(item.Name).Length;
            box.Select(0, stem > 0 ? stem : item.Name.Length);
        };
        box.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                Commit(true);
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Commit(false);
                e.Handled = true;
            }
            else
                e.Handled = false;
        };
        box.LostKeyboardFocus += (_, _) => Commit(true);
        return box;
    }
}
