// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.UI.Controls;

namespace Chippi.Features.Finder.Views;

/// <summary>
/// The tab strip under the toolbar, shown with two tabs or more: equal tabs across the window, the showing one lifted,
/// a tab's Close on its left while the pointer is over it, and New tab at the right end.
/// </summary>
internal sealed class TabStrip : Border
{
    public const double Tall = 28;

    private readonly FinderTabs _tabs;
    private readonly FinderPalette _palette;
    private readonly UniformGrid _row = new() { Rows = 1 };

    public TabStrip(FinderTabs tabs, FinderPalette palette)
    {
        _tabs = tabs;
        _palette = palette;
        Height = Tall;
        Background = palette.Field;
        BorderBrush = palette.Line;
        BorderThickness = new Thickness(0, 1, 0, 1);
        AutomationProperties.SetName(this, "Tabs");
        var add = Parts.Button(Parts.Icon(LucideIcons.Plus, 14, palette.Text2), "New tab", Tall, Tall - 2, 0, palette.Hover, () => _tabs.New());
        DockPanel.SetDock(add, System.Windows.Controls.Dock.Right);
        var dock = new DockPanel { LastChildFill = true };
        dock.Children.Add(add);
        dock.Children.Add(_row);
        Child = dock;
        Show();
    }

    /// <summary>Each tab's name, and which shows, for the tests.</summary>
    internal (string[] Names, int Showing) Shown => ([.. _row.Children.OfType<Tab>().Select(t => t.Name)], _tabs.Index);

    /// <summary>Draws the tabs again: after one is added, closed or switched to, or renamed by its folder.</summary>
    public void Show()
    {
        Visibility = _tabs.All.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        _row.Children.Clear();
        for (int i = 0; i < _tabs.All.Count; i++)
            _row.Children.Add(new Tab(this, i, _tabs.All[i].Title, i == _tabs.Index));
    }

    private sealed class Tab : Border
    {
        public new string Name { get; }

        public Tab(TabStrip strip, int index, string name, bool showing)
        {
            Name = name;
            var palette = strip._palette;
            Background = showing ? palette.Tool : Brushes.Transparent;
            BorderBrush = palette.Line;
            BorderThickness = new Thickness(index == 0 ? 0 : 1, 0, 0, 0);
            var label = Parts.Text(name, 12, showing ? palette.Text : palette.Text2, showing ? FontWeights.SemiBold : FontWeights.Normal);
            label.HorizontalAlignment = HorizontalAlignment.Center;
            label.VerticalAlignment = VerticalAlignment.Center;
            label.TextTrimming = TextTrimming.CharacterEllipsis;
            label.Margin = new Thickness(26, 0, 26, 0);
            var close = Parts.Button(Parts.Icon(LucideIcons.Close, 10, palette.Text2), "Close tab", 18, 18, 4, palette.Hover, () => strip._tabs.Close(index));
            close.HorizontalAlignment = HorizontalAlignment.Left;
            close.VerticalAlignment = VerticalAlignment.Center;
            close.Margin = new Thickness(5, 0, 0, 0);
            close.Visibility = Visibility.Hidden;
            Child = new Grid { Children = { label, close } };
            AutomationProperties.SetName(this, name);
            ToolTip = name;
            MouseEnter += (_, _) =>
            {
                close.Visibility = Visibility.Visible;
                if (!showing)
                    Background = palette.Hover;
            };
            MouseLeave += (_, _) =>
            {
                close.Visibility = Visibility.Hidden;
                if (!showing)
                    Background = Brushes.Transparent;
            };
            MouseLeftButtonDown += (_, e) =>
            {
                strip._tabs.Select(index);
                e.Handled = true;
            };
            MouseDown += (_, e) =>
            {
                if (e.ChangedButton != MouseButton.Middle)
                    return;
                strip._tabs.Close(index); // a middle click closes a tab, as in a browser
                e.Handled = true;
            };
        }
    }
}
