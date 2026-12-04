// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>
/// The list beside the panel (the mock's Wi-Fi list): the networks, the paired devices or the outputs, then the Windows
/// Settings page for them. Wi-Fi shows what Windows knows at once and again after a scan; a new secured network asks for
/// its password in its row.
/// </summary>
public sealed class CcListView : UserControl
{
    private readonly CcModel _model;
    private readonly Border _glass = new() { CornerRadius = new CornerRadius(16), BorderThickness = new Thickness(1), Padding = new Thickness(8) };
    private readonly TextBlock _title = new() { FontSize = 13, FontWeight = FontWeights.SemiBold, Margin = new Thickness(8, 6, 8, 6) };
    private readonly StackPanel _rows = new();
    private CcPalette _palette;
    private int _shows;
    private string? _asking;

    /// <summary>A row opened Windows Settings: the panel closes.</summary>
    public event Action? Done;

    /// <summary>A row changed something the panel shows (a network, a device, an output).</summary>
    public event Action? Changed;

    public CcListView(CcModel model, CcPalette palette)
    {
        _model = model;
        _palette = palette;
        Width = CcPlacement.ListWidth;
        var stack = new StackPanel();
        stack.Children.Add(_title);
        stack.Children.Add(_rows);
        KeyboardNavigation.SetDirectionalNavigation(_rows, KeyboardNavigationMode.Contained);
        _glass.Child = stack;
        Content = _glass;
        TextOptions.SetTextFormattingMode(this, TextFormattingMode.Display);
        Apply();
    }

    /// <summary>Which list shows: a tile's id.</summary>
    public string? Showing { get; private set; }

    /// <summary>The rows' names and states, for the tests.</summary>
    internal IReadOnlyList<string> Rows => [.. _rows.Children.OfType<FrameworkElement>().Select(r => AutomationProperties.GetName(r) + (AutomationProperties.GetItemStatus(r) is { Length: > 0 } s ? $" ({s})" : ""))];

    public void SetPalette(CcPalette palette)
    {
        _palette = palette;
        Apply();
        if (Showing is { } id)
            _ = ShowAsync(id);
    }

    private void Apply()
    {
        _glass.Background = _palette.Glass;
        _glass.BorderBrush = _palette.Edge;
        _title.Foreground = _palette.Ink;
    }

    /// <summary>Fills the list for <paramref name="id"/>; Wi-Fi fills twice, before and after its scan (<paramref name="scan"/> false skips it).</summary>
    public async Task ShowAsync(string id, bool scan = true)
    {
        int show = ++_shows;
        bool fresh = Showing != id;
        Showing = id;
        if (fresh)
            _asking = null;
        switch (id)
        {
            case CcTiles.WiFi:
                _title.Text = "Wi-Fi";
                Networks(await _model.NetworksAsync(scan: false));
                if (scan)
                {
                    var after = await _model.NetworksAsync(scan: true);
                    if (show == _shows && Showing == id)
                        Networks(after);
                }
                break;
            case CcTiles.Bluetooth:
                _title.Text = "Bluetooth";
                Devices(await _model.DevicesAsync());
                break;
            case CcTiles.Sound:
                _title.Text = "Sound";
                Outputs(_model.Outputs());
                break;
        }
    }

    /// <summary>The first row takes the keyboard.</summary>
    public void FocusFirst() => _rows.Children.OfType<UIElement>().FirstOrDefault(r => r.Focusable)?.Focus();

    private void Networks(CcNetworks list)
    {
        _rows.Children.Clear();
        if (list.LocationNeeded)
            _rows.Children.Add(Row(LucideIcons.Globe, "Location access", null, false, () => Open(CcModel.LocationSettings)));
        foreach (var network in list.Networks)
        {
            var each = network;
            _rows.Children.Add(Row(LucideIcons.Wifi, network.Name, network.Connected ? "Connected" : null, network.Connected, () => _ = PickAsync(each)));
            if (_asking == network.Name)
                _rows.Children.Add(Password(network));
        }
        _rows.Children.Add(Row(null, "Network settings", null, false, () => Open(CcModel.NetworkSettings), quiet: true));
    }

    private async Task PickAsync(CcNetwork network)
    {
        if (network.Connected || _connecting is not null)
            return;
        if (network.Secured && !network.Saved)
        {
            _asking = network.Name;
            await ShowAsync(CcTiles.WiFi, scan: false);
            _rows.Children.OfType<FrameworkElement>().SelectMany(Descendants).OfType<PasswordBox>().FirstOrDefault()?.Focus();
            return;
        }
        await ConnectAsync(network, null);
    }

    private string? _connecting;

    private async Task ConnectAsync(CcNetwork network, string? password)
    {
        if (_connecting is not null)
            return; // one join at a time; the row that's connecting says so
        _connecting = network.Name;
        Mark(network.Name, "Connecting");
        bool done;
        try { done = await _model.ConnectAsync(network, password); }
        finally { _connecting = null; }
        if (done)
            _asking = null;
        Changed?.Invoke();
        await ShowAsync(CcTiles.WiFi, scan: false);
        if (!done)
            Mark(network.Name, "Failed");
    }

    /// <summary>A row's state on the right while something happens to it.</summary>
    private void Mark(string name, string state)
    {
        foreach (var row in _rows.Children.OfType<Button>())
            if (AutomationProperties.GetName(row) == name && row.Tag is TextBlock right)
            {
                right.Text = state;
                AutomationProperties.SetItemStatus(row, state);
            }
    }

    private FrameworkElement Password(CcNetwork network)
    {
        var box = new PasswordBox { VerticalContentAlignment = VerticalAlignment.Center, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FocusVisualStyle = null };
        box.Foreground = _palette.Ink;
        box.CaretBrush = _palette.Ink;
        var field = new Border { Height = 28, CornerRadius = new CornerRadius(8), Background = _palette.Row, BorderThickness = new Thickness(1.5), BorderBrush = _palette.Edge, Padding = new Thickness(6, 0, 6, 0), Child = box };
        box.GotKeyboardFocus += (_, _) => field.BorderBrush = _palette.Ring;
        box.LostKeyboardFocus += (_, _) => field.BorderBrush = _palette.Edge;
        AutomationProperties.SetName(box, "Password");
        var join = new Button { Template = Templates.Plain, Margin = new Thickness(6, 0, 0, 0), IsEnabled = false };
        var joinText = new TextBlock { Text = "Join", FontSize = 12, Foreground = _palette.OnAccent };
        join.Content = new Border { CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 4, 10, 4), Background = _palette.Accent, Child = joinText };
        AutomationProperties.SetName(join, "Join");
        box.PasswordChanged += (_, _) => join.IsEnabled = Profiles.ValidKey(box.Password);
        join.Click += (_, _) => _ = ConnectAsync(network, box.Password);
        box.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter && join.IsEnabled)
            {
                _ = ConnectAsync(network, box.Password);
                e.Handled = true;
            }
        };
        var row = new DockPanel { Margin = new Thickness(8, 2, 8, 6) };
        DockPanel.SetDock(join, System.Windows.Controls.Dock.Right);
        row.Children.Add(join);
        row.Children.Add(field);
        AutomationProperties.SetName(row, "Password");
        return row;
    }

    private void Devices(IReadOnlyList<CcDevice> devices)
    {
        _rows.Children.Clear();
        foreach (var device in devices)
        {
            var each = device;
            _rows.Children.Add(Row(LucideIcons.Bluetooth, device.Name, device.Connected ? "Connected" : null, device.Connected, () => _ = ToggleAsync(each)));
        }
        _rows.Children.Add(Row(null, "Bluetooth settings", null, false, () => Open(CcModel.BluetoothSettings), quiet: true));
    }

    private async Task ToggleAsync(CcDevice device)
    {
        Mark(device.Name, device.Connected ? "Disconnecting" : "Connecting");
        if (!await _model.ToggleDeviceAsync(device))
        {
            Done?.Invoke(); // Bluetooth settings opened instead
            return;
        }
        Changed?.Invoke();
        Devices(await _model.DevicesAsync());
    }

    private void Outputs(IReadOnlyList<CcOutput> outputs)
    {
        _rows.Children.Clear();
        foreach (var output in outputs)
        {
            var each = output;
            _rows.Children.Add(Row(LucideIcons.Speaker, output.Name, output.InUse ? "In use" : null, output.InUse, () => _ = UseAsync(each)));
        }
        _rows.Children.Add(Row(null, "Sound settings", null, false, () => Open(CcModel.SoundSettings), quiet: true));
    }

    private async Task UseAsync(CcOutput output)
    {
        if (output.InUse)
            return;
        bool done = await _model.UseOutputAsync(output);
        Changed?.Invoke();
        Outputs(_model.Outputs());
        if (!done)
            Mark(output.Name, "Failed");
    }

    private void Open(string address)
    {
        _model.OpenAddress?.Invoke(address);
        Done?.Invoke();
    }

    private Button Row(Geometry? glyph, string name, string? state, bool on, Action press, bool quiet = false)
    {
        var right = new TextBlock { FontSize = 11, Foreground = _palette.Ink2, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), Text = state ?? "" };
        var label = new TextBlock { Text = name, FontSize = 13, Foreground = quiet ? _palette.Ink2 : _palette.Ink, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
        var line = new DockPanel { LastChildFill = true };
        if (glyph is not null)
        {
            var icon = new LucideIcon { Data = glyph, Size = 14, Brush = _palette.Ink, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 8, 0) };
            DockPanel.SetDock(icon, System.Windows.Controls.Dock.Left);
            line.Children.Add(icon);
        }
        DockPanel.SetDock(right, System.Windows.Controls.Dock.Right);
        line.Children.Add(right);
        line.Children.Add(label);
        var box = new Border { Height = 32, Padding = new Thickness(8, 0, 8, 0), CornerRadius = new CornerRadius(8), Background = on ? _palette.Row : Brushes.Transparent, BorderThickness = new Thickness(1.5), BorderBrush = Brushes.Transparent, Child = line };
        var row = new Button { Template = Templates.Plain, Content = box, HorizontalContentAlignment = HorizontalAlignment.Stretch, FocusVisualStyle = null, Tag = right };
        row.GotKeyboardFocus += (_, _) => box.BorderBrush = _palette.Ring;
        row.LostKeyboardFocus += (_, _) => box.BorderBrush = Brushes.Transparent;
        row.Click += (_, _) => press();
        AutomationProperties.SetName(row, name);
        if (state is not null)
            AutomationProperties.SetItemStatus(row, state);
        return row;
    }

    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        yield return root;
        if (root is Panel panel)
            foreach (UIElement child in panel.Children)
                foreach (var each in Descendants(child))
                    yield return each;
    }
}
