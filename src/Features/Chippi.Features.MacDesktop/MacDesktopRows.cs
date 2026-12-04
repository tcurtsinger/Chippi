// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using TextElement = System.Windows.Documents.TextElement;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.Features.MacDesktop.MenuBar;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop;

/// <summary>
/// Settings › Mac-style desktop: Desktop style, then the Menu bar, Dock and Island switches and each surface's options. Terse
/// labels and values only (AGENTS.md, copy). The Menu bar section is the bar's items, top to bottom as they sit left to
/// right: a grip to reorder (or Up and Down on it), ⋯ to move or remove, Add item for the rest, and the clock, always last.
/// </summary>
public sealed class MacDesktopRows : UserControl
{
    private readonly MacDesktopModule _module;
    private readonly ComboBox _style = SettingsLayout.Combo(["Windows", "macOS"]);
    private readonly ToggleButton _menuBar = Switch("Menu bar"), _dock = Switch("Dock"), _island = Switch("Island");
    private readonly ComboBox _hide = SettingsLayout.Combo(["Always shown", "Auto-hide", "When a window touches it"]);
    private readonly ComboBox _position = SettingsLayout.Combo(["Bottom", "Left", "Right"]);
    private readonly ToggleButton _magnify = Switch("Magnification");
    private readonly Slider _size = new() { Minimum = MacDesktopSettings.MinMagnified, Maximum = MacDesktopSettings.MaxMagnified, Width = SettingsLayout.ComboWidth, IsSnapToTickEnabled = true, TickFrequency = 4, VerticalAlignment = VerticalAlignment.Center };
    private readonly Dock.StyleSwatches _iconStyle = new();
    private readonly ComboBox _tint = SettingsLayout.Combo([.. Dock.IconStyles.Tints.Select(t => t.Name)]);
    private readonly ToggleButton _labels = Switch("Labels"), _recent = Switch("Recent apps");
    private readonly ComboBox _minimize = SettingsLayout.Combo(["App icon", "Dock"]);
    private readonly ToggleButton _showDesktop = Switch("Show desktop on empty press");
    private readonly Card _stacks = new();
    private readonly Button _addFolder = new() { Content = "Browse", VerticalAlignment = VerticalAlignment.Center };
    private string _stacksKey = "";
    private readonly TextBlock _error = new() { Visibility = Visibility.Collapsed, Margin = new Thickness(0, 8, 0, 0) };
    private readonly Card _items = new(), _tiles = new();
    private readonly Button _add = new() { VerticalAlignment = VerticalAlignment.Center }, _addTile = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly FrameworkElement _surfaces, _barRows, _tileRows, _dockRows;
    private readonly ToggleButton _folders = Switch("Open folders in Finder");
    private readonly FrameworkElement? _foldersRow;
    private readonly ShortcutSetting _launchpadKeys;
    private readonly ToggleButton _launchpadTile = Switch("Dock tile");
    private readonly Button _resetLayout = new() { Content = "Reset", VerticalAlignment = VerticalAlignment.Center };
    private readonly FrameworkElement _launchpadRows;
    private readonly ToggleButton _preview = Switch("Preview pane"), _modes = Switch("Modes");
    private readonly ShortcutSetting? _spotlightKeys;
    private readonly FrameworkElement? _spotlightRows;
    private string _itemsKey = "", _tilesKey = "";
    private bool _updating, _shownAsOn;

    public MacDesktopRows(MacDesktopModule module)
    {
        _module = module;
        AutomationProperties.SetName(_style, "Desktop style");
        AutomationProperties.SetName(_hide, "Hide");
        AutomationProperties.SetName(_position, "Position");
        AutomationProperties.SetName(_size, "Magnified size");
        AutomationProperties.SetName(_tint, "Tint");
        AutomationProperties.SetName(_minimize, "Minimize into");
        _error.SetResourceReference(StyleProperty, "CaptionTextStyle");
        _error.SetResourceReference(TextBlock.ForegroundProperty, "WarningTextBrush");

        var surfaces = new List<FrameworkElement>
        {
            SettingsLayout.Row("Menu bar", _menuBar),
            SettingsLayout.Row("Dock", _dock),
            SettingsLayout.Row("Island", _island),
        };
        if (module.FinderFolders is { } folders)
        {
            surfaces.Add(_foldersRow = SettingsLayout.Row(folders.Name, _folders));
            _folders.Checked += (_, _) => SetFolders(true);
            _folders.Unchecked += (_, _) => SetFolders(false);
        }
        _surfaces = SettingsLayout.Card([.. surfaces]);
        _surfaces.Margin = new Thickness(0, 8, 0, 0);
        AddButton(_add, "Add item");
        _add.Click += (_, _) => AddMenu();
        _barRows = new StackPanel { Children = { SettingsLayout.Section("Menu bar", _add), _items } };
        AddButton(_addTile, "Add tile");
        _addTile.Click += (_, _) => AddTileMenu();
        _tileRows = new StackPanel { Children = { SettingsLayout.Section("Control Center", _addTile), _tiles } };
        _dockRows = new StackPanel
        {
            Children =
            {
                SettingsLayout.Section("Dock"),
                SettingsLayout.Card(
                    SettingsLayout.Row("Hide", _hide),
                    SettingsLayout.Row("Position", _position),
                    SettingsLayout.Row("Magnification", _magnify),
                    SettingsLayout.Row("Magnified size", _size),
                    SettingsLayout.Row("Icon style", _iconStyle),
                    SettingsLayout.Row("Tint", _tint),
                    SettingsLayout.Row("Labels", _labels),
                    SettingsLayout.Row("Recent apps", _recent)),
                SettingsLayout.Section("Windows"),
                SettingsLayout.Card(
                    SettingsLayout.Row("Minimize into", _minimize),
                    SettingsLayout.Row("Show desktop on empty press", _showDesktop)),
                SettingsLayout.Section("Stacks"),
                _stacks,
                SettingsLayout.Card(SettingsLayout.Row("Add folder", _addFolder)),
            },
        };
        _launchpadKeys = new ShortcutSetting("Launchpad", module.EditLaunchpadShortcut);
        _resetLayout.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
        AutomationProperties.SetName(_resetLayout, "Reset layout");
        _resetLayout.Click += (_, _) => ShowFailure(module.ResetLaunchpad());
        _launchpadTile.Checked += (_, _) => { if (!_updating) ShowFailure(module.SetLaunchpadTile(true)); };
        _launchpadTile.Unchecked += (_, _) => { if (!_updating) ShowFailure(module.SetLaunchpadTile(false)); };
        _launchpadRows = new StackPanel
        {
            Children =
            {
                SettingsLayout.Section("Launchpad"),
                SettingsLayout.Card(
                    SettingsLayout.Row("Shortcut", _launchpadKeys),
                    SettingsLayout.Row("Dock tile", _launchpadTile),
                    SettingsLayout.Row("Layout", _resetLayout)),
            },
        };
        if (module.Spotlight is { } spotlight)
        {
            _spotlightKeys = new ShortcutSetting("Search", spotlight.Edit);
            _spotlightRows = new StackPanel
            {
                Children =
                {
                    SettingsLayout.Section("Spotlight"),
                    SettingsLayout.Card(
                        SettingsLayout.Row("Shortcut", _spotlightKeys),
                        SettingsLayout.Row("Preview pane", _preview),
                        SettingsLayout.Row("Modes", _modes)),
                },
            };
            _preview.Checked += (_, _) => SetSpotlight(spotlight.Preview, true);
            _preview.Unchecked += (_, _) => SetSpotlight(spotlight.Preview, false);
            _modes.Checked += (_, _) => SetSpotlight(spotlight.Modes, true);
            _modes.Unchecked += (_, _) => SetSpotlight(spotlight.Modes, false);
        }
        var content = new StackPanel
        {
            Children =
            {
                SettingsLayout.Card(SettingsLayout.Row("Desktop style", _style)),
                _error,
                _surfaces,
                _barRows,
                _tileRows,
                _dockRows,
                _launchpadRows,
            },
        };
        if (_spotlightRows is not null)
            content.Children.Add(_spotlightRows);
        Content = content;

        _style.SelectionChanged += (_, _) => Save(s => s with { Style = _style.SelectedIndex == 1 ? DesktopStyle.MacStyle : DesktopStyle.Windows });
        Hook(_menuBar, on => s => s with { MenuBar = on });
        Hook(_dock, on => s => s with { Dock = on });
        Hook(_island, on => s => s with { Island = on });
        Hook(_magnify, on => s => s with { Magnify = on });
        _hide.SelectionChanged += (_, _) => Save(s => s with { DockHide = (DockHiding)Math.Max(0, _hide.SelectedIndex) });
        _position.SelectionChanged += (_, _) => Save(s => s with { DockPosition = (DockEdge)Math.Max(0, _position.SelectedIndex) });
        _size.ValueChanged += (_, _) => Save(s => s with { MagnifiedSize = (int)Math.Round(_size.Value) });
        _iconStyle.Chosen += style => Save(s => s with { IconStyle = style });
        _tint.SelectionChanged += (_, _) => Save(s => s with { Tint = Dock.IconStyles.Tints[Math.Max(0, _tint.SelectedIndex)].Hex });
        Hook(_labels, on => s => s with { Labels = on });
        Hook(_recent, on => s => s with { RecentApps = on });
        _minimize.SelectionChanged += (_, _) => Save(s => s with { MinimizeInto = (DockMinimize)Math.Max(0, _minimize.SelectedIndex) });
        Hook(_showDesktop, on => s => s with { ShowDesktop = on });
        _addFolder.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
        AutomationProperties.SetName(_addFolder, "Add folder");
        _addFolder.Click += (_, _) => AddFolder();

        Loaded += (_, _) =>
        {
            module.Changed += Refresh;
            if (module.FinderFolders is { } folders)
                folders.Changed += Refresh;
            if (module.Spotlight is { } spotlight)
                spotlight.Changed += Refresh;
            Refresh();
        };
        Unloaded += (_, _) =>
        {
            module.Changed -= Refresh;
            if (module.FinderFolders is { } folders)
                folders.Changed -= Refresh;
            if (module.Spotlight is { } spotlight)
                spotlight.Changed -= Refresh;
        };
        Refresh();
    }

    private static ToggleButton Switch(string name)
    {
        var toggle = new ToggleButton { VerticalAlignment = VerticalAlignment.Center };
        toggle.SetResourceReference(StyleProperty, "SwitchWithLabelStyle");
        AutomationProperties.SetName(toggle, name);
        return toggle;
    }

    private void Hook(ToggleButton toggle, Func<bool, Func<MacDesktopSettings, MacDesktopSettings>> change)
    {
        toggle.Checked += (_, _) => Save(change(true));
        toggle.Unchecked += (_, _) => Save(change(false));
    }

    private void Save(Func<MacDesktopSettings, MacDesktopSettings> change)
    {
        if (_updating)
            return;
        var next = change(_module.Settings);
        if (next == _module.Settings)
            return;
        try
        {
            _ = _module.ApplyAsync(next);
            _error.Visibility = Visibility.Collapsed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            Chippi.Core.Diagnostics.Log.Warn("macOS shell: saving settings failed", ex);
            _error.Text = "Save failed";
            _error.Visibility = Visibility.Visible;
        }
        Refresh();
    }

    private void SetFolders(bool on)
    {
        if (_updating || _module.FinderFolders is not { } folders)
            return;
        if (folders.Set(on) is { } failed)
        {
            _error.Text = failed;
            _error.Visibility = Visibility.Visible;
        }
        Refresh();
    }

    private void SetSpotlight(ShellSwitch setting, bool on)
    {
        if (!_updating)
            ShowFailure(setting.Set(on));
    }

    private void ShowFailure(string? failed)
    {
        if (failed is not null)
        {
            _error.Text = failed;
            _error.Visibility = Visibility.Visible;
        }
        Refresh();
    }

    private void Refresh()
    {
        if (!Dispatcher.CheckAccess()) { Dispatcher.BeginInvoke(Refresh); return; }
        _updating = true;
        try
        {
            var s = _module.Settings;
            _style.SelectedIndex = s.IsMac ? 1 : 0;
            Set(_menuBar, s.MenuBar);
            Set(_dock, s.Dock);
            Set(_island, s.Island);
            if (_module.FinderFolders is { } folders && _foldersRow is not null)
            {
                Set(_folders, folders.On);
                _foldersRow.Visibility = folders.Shown ? Visibility.Visible : Visibility.Collapsed;
            }
            _island.IsEnabled = s.MenuBar; // the island is in the menu bar
            Set(_magnify, s.Magnify);
            _hide.SelectedIndex = (int)s.DockHide;
            _position.SelectedIndex = (int)s.DockPosition;
            _size.Value = s.MagnifiedSize;
            _size.IsEnabled = s.Magnify;
            _iconStyle.Set(s.IconStyle);
            _tint.SelectedIndex = Dock.IconStyles.TintIndex(s.Tint);
            _tint.IsEnabled = s.IconStyle == DockIconStyle.Tinted;
            Set(_labels, s.Labels);
            Set(_recent, s.RecentApps);
            _minimize.SelectedIndex = (int)s.MinimizeInto;
            Set(_showDesktop, s.ShowDesktop);
            RefreshStacks();
            RefreshItems();
            RefreshTiles();
            Dim(_surfaces, s.IsMac);
            Dim(_barRows, s.IsMac && s.MenuBar);
            Dim(_tileRows, s.IsMac && s.MenuBar);
            Dim(_dockRows, s.IsMac && s.Dock);
            _launchpadKeys.Show(s.LaunchpadShortcut, _module.LaunchpadShortcutError);
            Set(_launchpadTile, s.LaunchpadTile);
            _resetLayout.IsEnabled = s.LaunchpadOrder is not null;
            Dim(_launchpadRows, s.IsMac);
            if (_module.Spotlight is { } spotlight && _spotlightRows is not null && _spotlightKeys is not null)
            {
                _spotlightRows.Visibility = spotlight.Shown ? Visibility.Visible : Visibility.Collapsed;
                _spotlightKeys.Show(spotlight.Keys, spotlight.Error);
                Set(_preview, spotlight.Preview.On);
                Set(_modes, spotlight.Modes.On);
                Dim(_spotlightRows, s.IsMac);
            }
            if (_module.Error is { } error)
            {
                _error.Text = error;
                _error.Visibility = Visibility.Visible;
            }
        }
        finally { _updating = false; }
    }

    // ----- Stacks -----

    private IReadOnlyList<DockStack> StacksNow => Dock.DockStacks.Of(_module.Settings, Dock.DockController.Downloads);

    /// <summary>A row per stack with Remove. Built again only when the folders change.</summary>
    private void RefreshStacks()
    {
        var stacks = StacksNow;
        string key = string.Join('|', stacks.Select(st => st.Folder));
        if (key == _stacksKey && _stacks.Children.Count > 0)
            return;
        _stacksKey = key;
        _stacks.Children.Clear();
        foreach (var stack in stacks)
        {
            string folder = stack.Folder;
            var remove = new Button { Content = "Remove", VerticalAlignment = VerticalAlignment.Center };
            remove.SetResourceReference(StyleProperty, "SubtleButtonStyle");
            AutomationProperties.SetName(remove, "Remove " + Dock.DockStacks.Name(folder));
            remove.Click += (_, _) => Save(s => s with { Stacks = Dock.DockStacks.Remove(StacksNow, folder) });
            var glyph = Dock.DockStacks.Same(folder, Dock.DockController.Downloads) ? LucideIcons.Download : LucideIcons.Folder;
            var row = Row(null, glyph, Dock.DockStacks.Name(folder), remove);
            row.ToolTip = folder;
            _stacks.Children.Add(row);
        }
        if (stacks.Count == 0)
            _stacks.Children.Add(new Border { MinHeight = SettingsLayout.RowHeight, Padding = new Thickness(16, 0, 8, 0), Child = new TextBlock { Text = "None", VerticalAlignment = VerticalAlignment.Center, Opacity = 0.62 } });
    }

    private void AddFolder()
    {
        var dialog = new Microsoft.Win32.OpenFolderDialog { Multiselect = true };
        if ((Window.GetWindow(this) is { } owner ? dialog.ShowDialog(owner) : dialog.ShowDialog()) != true)
            return;
        Save(s =>
        {
            var stacks = Dock.DockStacks.Of(s, Dock.DockController.Downloads);
            foreach (var folder in dialog.FolderNames)
                stacks = Dock.DockStacks.Add(stacks, folder);
            return s with { Stacks = stacks };
        });
    }

    // ----- Menu bar items -----

    /// <summary>A row per item on the bar, then the clock. Built again only when the items or what can be added change.</summary>
    private void RefreshItems()
    {
        var shown = _module.BarItemsShown;
        var toAdd = _module.BarItemsToAdd;
        _add.IsEnabled = toAdd.Count > 0;
        string key = string.Join('|', shown);
        if (key == _itemsKey && _items.Children.Count > 0)
            return;
        _itemsKey = key;
        _items.Children.Clear();
        for (int i = 0; i < shown.Count; i++)
            _items.Children.Add(ItemRow(shown, i));
        _items.Children.Add(Row(null, MenuBar.Glyphs.Of(MenuBarController.Clock), "Clock", Lock()));
    }

    private static void AddButton(Button button, string text)
    {
        var plus = new LucideIcon { Data = LucideIcons.Plus, Size = 14, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
        plus.SetResourceReference(LucideIcon.BrushProperty, "TextPrimaryBrush");
        button.Content = new StackPanel { Orientation = Orientation.Horizontal, Children = { plus, new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center } } };
        button.SetResourceReference(StyleProperty, "SecondaryButtonStyle");
        AutomationProperties.SetName(button, text);
    }

    private FrameworkElement ItemRow(IReadOnlyList<string> shown, int index)
    {
        string id = shown[index];
        return OrderRow(shown, index, BarItems.Find(id)?.Name ?? id, MenuBar.Glyphs.Of(id),
            to => Move(_items, shown, id, to, SaveItems), () => SaveItems(shown, BarItems.Removed(shown, id)));
    }

    /// <summary>A row of an ordered list: a grip that drags or steps it, its glyph and name, and Move up, Move down and Remove.</summary>
    private static FrameworkElement OrderRow(IReadOnlyList<string> shown, int index, string name, Geometry glyph, Action<int> moveTo, Action remove)
    {
        var handle = new DragHandle { Width = 16, Height = 24, ToolTip = "Reorder" };
        AutomationProperties.SetName(handle, $"Reorder {name}");
        handle.MoveRequested += (_, delta) => moveTo(index + delta);
        double distance = 0;
        int target = index;
        handle.DragStarted += (_, _) => { distance = 0; target = index; };
        handle.DragDelta += (_, e) =>
        {
            distance += e.VerticalChange;
            target = Math.Clamp(index + (int)Math.Round(distance / SettingsLayout.RowHeight), 0, shown.Count - 1);
            handle.ToolTip = $"Position {target + 1}";
        };
        handle.DragCompleted += (_, e) =>
        {
            if (!e.Canceled)
                moveTo(target);
        };
        var more = new IconButton { Icon = LucideIcons.Ellipsis, ToolTip = $"Options for {name}", VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(more, $"Options for {name}");
        more.Click += (_, _) => Menu(more,
        [
            new("Move up", () => moveTo(index - 1), index > 0),
            new("Move down", () => moveTo(index + 1), index + 1 < shown.Count),
            new("Remove", remove, Divider: true),
        ]);
        return Row(handle, glyph, name, more);
    }

    /// <summary>A grip (or its room), the item's glyph, its name, and what ends the row.</summary>
    private static Border Row(DragHandle? handle, Geometry glyphData, string name, FrameworkElement end)
    {
        FrameworkElement grip = handle is not null ? handle : new Border { Width = 16 };
        grip.Margin = new Thickness(0, 0, 16, 0);
        var glyph = new LucideIcon { Data = glyphData, Size = 16, Margin = new Thickness(0, 0, 16, 0), VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(LucideIcon.BrushProperty, "TextSecondaryBrush");
        var label = new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        DockPanel.SetDock(grip, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(glyph, System.Windows.Controls.Dock.Left);
        DockPanel.SetDock(end, System.Windows.Controls.Dock.Right);
        return new Border { MinHeight = SettingsLayout.RowHeight, Padding = new Thickness(16, 0, 8, 0), Child = new DockPanel { Children = { grip, glyph, end, label } } };
    }

    /// <summary>The clock's row ends in a lock: it's always last.</summary>
    private static FrameworkElement Lock()
    {
        var glyph = new LucideIcon { Data = LucideIcons.Lock, Size = 14, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        glyph.SetResourceReference(LucideIcon.BrushProperty, "TextTertiaryBrush");
        return new Border { Width = 32, Child = glyph, ToolTip = "Always last" };
    }

    private static void Move(Card card, IReadOnlyList<string> shown, string id, int to, Action<IReadOnlyList<string>, IReadOnlyList<string>> save)
    {
        var moved = Chippi.Features.MacDesktop.ControlCenter.ItemOrder.Moved(shown, id, to);
        if (ReferenceEquals(moved, shown))
            return;
        save(shown, moved);
        // The grip keeps the keyboard, so Up and Down can be pressed again.
        int at = moved.ToList().IndexOf(id);
        if (card.Children.OfType<Border>().ElementAtOrDefault(at)?.Child is DockPanel row)
            row.Children.OfType<DragHandle>().FirstOrDefault()?.Focus();
    }

    /// <summary>Saves an edit of the rows. Items this PC can't show now have no row, and stay saved (<see cref="BarItems.Kept"/>).</summary>
    private void SaveItems(IReadOnlyList<string> before, IReadOnlyList<string> after) =>
        Save(s => s with { BarItems = BarItems.Kept(s.BarItems, before, after) });

    /// <summary>Add item: what isn't on the bar, Chippi's first, then Windows' own. A pick goes at the right end.</summary>
    private void AddMenu()
    {
        var shown = _module.BarItemsShown;
        var choices = new List<Choice>();
        bool windows = false;
        foreach (string id in _module.BarItemsToAdd)
        {
            if (BarItems.Find(id) is not { } item)
                continue;
            choices.Add(new Choice(item.Name, () => SaveItems(shown, BarItems.Added(shown, id)), Glyph: MenuBar.Glyphs.Of(id), Divider: item.Windows && !windows && choices.Count > 0));
            windows |= item.Windows;
        }
        if (choices.Count > 0)
            Menu(_add, choices);
    }

    // ----- Control Center's tiles -----

    /// <summary>A row per tile in the panel, in order. Built again only when the tiles or what can be added change.</summary>
    private void RefreshTiles()
    {
        var shown = _module.ControlTilesShown;
        _addTile.IsEnabled = _module.ControlTilesToAdd.Count > 0;
        string key = string.Join('|', shown);
        if (key == _tilesKey && _tiles.Children.Count > 0)
            return;
        _tilesKey = key;
        _tiles.Children.Clear();
        for (int i = 0; i < shown.Count; i++)
        {
            string id = shown[i];
            _tiles.Children.Add(OrderRow(shown, i, CcTileName(id), ControlCenter.ControlCenterView.TileGlyph(id),
                to => Move(_tiles, shown, id, to, SaveTiles), () => SaveTiles(shown, Chippi.Features.MacDesktop.ControlCenter.ItemOrder.Removed(shown, id))));
        }
    }

    private static string CcTileName(string id) => Chippi.Features.MacDesktop.ControlCenter.CcTiles.Find(id)?.Name ?? id;

    /// <summary>Saves an edit of the tiles; a tile whose feature is off has no row and stays saved where it was.</summary>
    private void SaveTiles(IReadOnlyList<string> before, IReadOnlyList<string> after) =>
        Save(s => s with { ControlTiles = Chippi.Features.MacDesktop.ControlCenter.CcTiles.Kept(s.ControlTiles, before, after) });

    /// <summary>Add tile: the tiles not in the panel whose feature runs. A pick goes at the end.</summary>
    private void AddTileMenu()
    {
        var shown = _module.ControlTilesShown;
        var choices = _module.ControlTilesToAdd
            .Select(id => new Choice(CcTileName(id), () => SaveTiles(shown, Chippi.Features.MacDesktop.ControlCenter.CcTiles.Added(shown, id)), Glyph: ControlCenter.ControlCenterView.TileGlyph(id)))
            .ToList();
        if (choices.Count > 0)
            Menu(_addTile, choices);
    }

    private sealed record Choice(string Label, Action Run, bool Enabled = true, Geometry? Glyph = null, bool Divider = false);

    /// <summary>A small menu under <paramref name="anchor"/>, in the flyout's look: Up, Down and Esc work, and a pick closes it.</summary>
    private static void Menu(FrameworkElement anchor, IReadOnlyList<Choice> choices)
    {
        var stack = new StackPanel();
        var border = new Border { Padding = new Thickness(4), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1), Child = stack };
        border.SetResourceReference(Border.BackgroundProperty, "FlyoutBrush");
        border.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        border.SetResourceReference(TextElement.ForegroundProperty, "TextPrimaryBrush");
        border.SetResourceReference(TextElement.FontFamilyProperty, "UiFont");
        border.SetValue(TextElement.FontSizeProperty, 14d);
        var popup = new Popup { Child = border, PlacementTarget = anchor, Placement = PlacementMode.Bottom, StaysOpen = false, AllowsTransparency = true };
        var buttons = new List<Button>();
        foreach (var choice in choices)
        {
            if (choice.Divider)
            {
                var line = new Border { Height = 1, Margin = new Thickness(8, 4, 8, 4) };
                line.SetResourceReference(Border.BackgroundProperty, "BorderBrush");
                stack.Children.Add(line);
            }
            var content = new DockPanel();
            if (choice.Glyph is { } data)
            {
                var glyph = new LucideIcon { Data = data, Size = 16, Margin = new Thickness(0, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center };
                glyph.SetResourceReference(LucideIcon.BrushProperty, "TextSecondaryBrush");
                DockPanel.SetDock(glyph, System.Windows.Controls.Dock.Left);
                content.Children.Add(glyph);
            }
            content.Children.Add(new TextBlock { Text = choice.Label, VerticalAlignment = VerticalAlignment.Center });
            var button = new Button { Content = content, IsEnabled = choice.Enabled, HorizontalContentAlignment = HorizontalAlignment.Left, MinWidth = 160 };
            AutomationProperties.SetName(button, choice.Label);
            button.SetResourceReference(StyleProperty, "FlyoutRowButtonStyle");
            button.Click += (_, _) =>
            {
                popup.IsOpen = false;
                choice.Run();
            };
            stack.Children.Add(button);
            if (choice.Enabled)
                buttons.Add(button);
        }
        border.PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape)
            {
                popup.IsOpen = false;
                anchor.Focus();
                e.Handled = true;
            }
            else if (buttons.Count > 0 && e.Key is Key.Up or Key.Down)
            {
                int index = buttons.FindIndex(b => b.IsKeyboardFocusWithin);
                buttons[(index + (e.Key == Key.Up ? buttons.Count - 1 : 1) + buttons.Count) % buttons.Count].Focus();
                e.Handled = true;
            }
        };
        popup.Opened += (_, _) => buttons.FirstOrDefault()?.Focus();
        popup.IsOpen = true;
    }

    private static void Set(ToggleButton toggle, bool on)
    {
        toggle.IsChecked = on;
        toggle.Content = on ? "On" : "Off";
    }

    /// <summary>
    /// The sections as they are with the mode on, for <c>--settings-snapshot</c>: a snapshot run never turns the mode on
    /// (the bars would show on the desktop), and with it off they're dimmed.
    /// </summary>
    public void ShowAsOnForShot()
    {
        _shownAsOn = true;
        Refresh();
    }

    private void Dim(FrameworkElement rows, bool enabled)
    {
        enabled |= _shownAsOn;
        rows.IsEnabled = enabled;
        rows.Opacity = enabled ? 1 : 0.45;
    }
}
