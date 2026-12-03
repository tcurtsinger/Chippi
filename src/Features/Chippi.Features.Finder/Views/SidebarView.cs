// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shell;
using Chippi.Features.Finder.Engine;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder.Views;

/// <summary>
/// The sidebar: Favorites, OneDrive and Locations, glass when transparency is on. A folder dropped on it is added; an
/// added one's right click removes it. Drives show their free space, removable ones Eject.
/// </summary>
internal sealed class SidebarView : Border
{
    private readonly FinderModel _model;
    private readonly FinderPalette _palette;
    private readonly StackPanel _rows = new() { Margin = new Thickness(10, 14, 10, 14) };
    private readonly Dictionary<SidebarEntry, Border> _byEntry = [];

    public SidebarView(FinderModel model, FinderPalette palette, bool glass)
    {
        _model = model;
        _palette = palette;
        Background = glass ? palette.Side : palette.SideSolid;
        BorderBrush = palette.Line;
        BorderThickness = new Thickness(0, 0, 1, 0);
        Child = new ScrollViewer { Content = _rows, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, Focusable = false };
        AllowDrop = true;
        DragOver += (_, e) =>
        {
            e.Effects = Folders(e).Count > 0 ? DragDropEffects.Link : DragDropEffects.None;
            e.Handled = true;
        };
        Drop += (_, e) =>
        {
            foreach (string folder in Folders(e))
                _model.AddFavorite(folder);
            e.Handled = true;
        };
        AutomationProperties.SetName(this, "Sidebar");
        Rebuild();
    }

    private static List<string> Folders(DragEventArgs e) =>
        e.Data.GetData(DataFormats.FileDrop) is string[] files ? [.. files.Where(Directory.Exists)] : [];

    /// <summary>The rows, from the model's sidebar.</summary>
    public void Rebuild()
    {
        _rows.Children.Clear();
        _byEntry.Clear();
        SidebarSection? section = null;
        foreach (var entry in _model.Sidebar)
        {
            if (entry.Section != section)
            {
                section = entry.Section;
                var header = Parts.Text(entry.Section switch
                {
                    SidebarSection.Favorites => "Favorites",
                    SidebarSection.Cloud => "OneDrive",
                    _ => "Locations",
                }, 11, _palette.Text3, FontWeights.SemiBold);
                header.Margin = new Thickness(8, _rows.Children.Count == 0 ? 0 : 10, 8, 4);
                _rows.Children.Add(header);
            }
            var row = Row(entry);
            _byEntry[entry] = row;
            _rows.Children.Add(row);
        }
        Light();
    }

    /// <summary>Lights the row of the folder that shows.</summary>
    public void Light()
    {
        var lit = Sidebar.Lit(_model.Sidebar, _model.Location);
        foreach (var (entry, row) in _byEntry)
        {
            bool on = ReferenceEquals(entry, lit);
            row.Tag = on;
            row.Background = on ? _palette.SelSoft : Brushes.Transparent;
            if (row.Child is DockPanel { Children: [.., TextBlock name] })
                name.FontWeight = on ? FontWeights.SemiBold : FontWeights.Normal;
        }
    }

    public static Geometry Glyph(SidebarKind kind) => kind switch
    {
        SidebarKind.Recents => LucideIcons.Clock,
        SidebarKind.Home => LucideIcons.Home,
        SidebarKind.Desktop => Parts.Desktop,
        SidebarKind.Documents => LucideIcons.File,
        SidebarKind.Downloads => LucideIcons.Download,
        SidebarKind.Pictures => LucideIcons.Image,
        SidebarKind.Music => LucideIcons.Music,
        SidebarKind.Videos => LucideIcons.Video,
        SidebarKind.OneDrive => LucideIcons.Cloud,
        SidebarKind.Drive => LucideIcons.HardDrive,
        SidebarKind.RemovableDrive => Parts.Usb,
        SidebarKind.Network => LucideIcons.Globe,
        _ => LucideIcons.Folder,
    };

    private Border Row(SidebarEntry entry)
    {
        var panel = new DockPanel();
        var icon = Parts.Icon(Glyph(entry.Kind), 16, _palette.Folder);
        icon.Margin = new Thickness(0, 0, 8, 0);
        DockPanel.SetDock(icon, Dock.Left);
        panel.Children.Add(icon);
        if (entry.CanEject)
        {
            var eject = Parts.Button(Parts.Icon(LucideIcons.Eject, 13, _palette.Text3), "Eject", 22, 22, 5, _palette.Hover, () => _model.Eject(entry));
            WindowChrome.SetIsHitTestVisibleInChrome(eject, true);
            DockPanel.SetDock(eject, Dock.Right);
            panel.Children.Add(eject);
        }
        else if (entry.Free is { } free)
        {
            var cap = Parts.Text(FinderFormat.Size(free), 11, _palette.Text3);
            cap.Margin = new Thickness(8, 0, 0, 0);
            DockPanel.SetDock(cap, Dock.Right);
            panel.Children.Add(cap);
        }
        panel.Children.Add(Parts.Text(entry.Name, 13, _palette.Text));
        var row = new Border
        {
            Height = 28,
            CornerRadius = new CornerRadius(6),
            Padding = new Thickness(8, 0, 6, 0),
            Margin = new Thickness(0, 1, 0, 1),
            Background = Brushes.Transparent,
            Child = panel,
            ToolTip = entry.Kind is SidebarKind.Network ? null : entry.Path,
        };
        AutomationProperties.SetName(row, entry.Name);
        WindowChrome.SetIsHitTestVisibleInChrome(row, true);
        row.MouseEnter += (_, _) => { if (row.Tag is not true) row.Background = _palette.Hover; };
        row.MouseLeave += (_, _) => row.Background = row.Tag is true ? _palette.SelSoft : Brushes.Transparent;
        row.MouseLeftButtonUp += (_, e) =>
        {
            _ = _model.OpenPlaceAsync(entry);
            e.Handled = true;
        };
        if (entry.CanRemove)
        {
            var remove = new MenuItem { Header = "Remove" };
            remove.Click += (_, _) => _model.RemoveFavorite(entry.Path);
            row.ContextMenu = new ContextMenu { Items = { remove } };
        }
        return row;
    }
}
