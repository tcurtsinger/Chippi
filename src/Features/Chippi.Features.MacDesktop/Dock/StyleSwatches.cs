// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;

namespace Chippi.Features.MacDesktop.Dock;

/// <summary>Settings › Dock › Icon style: one small swatch per style, the chosen one ringed in the accent.</summary>
internal sealed class StyleSwatches : StackPanel
{
    private readonly List<(RadioButton Button, Border Ring)> _swatches = [];
    private bool _setting;

    public event Action<DockIconStyle>? Chosen;

    public StyleSwatches()
    {
        Orientation = Orientation.Horizontal;
        VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetName(this, "Icon style");
        foreach (var style in Enum.GetValues<DockIconStyle>())
        {
            var fill = new Border { Width = 28, Height = 28, CornerRadius = new CornerRadius(7), Background = Fill(style), BorderThickness = new Thickness(1) };
            fill.SetResourceReference(Border.BorderBrushProperty, "BorderStrongBrush");
            var ring = new Border { Padding = new Thickness(2), CornerRadius = new CornerRadius(9), BorderThickness = new Thickness(2), BorderBrush = Brushes.Transparent, Child = fill };
            var template = new ControlTemplate(typeof(RadioButton)) { VisualTree = new FrameworkElementFactory(typeof(ContentPresenter)) };
            var button = new RadioButton
            {
                GroupName = "dock-icon-style", Content = ring, Template = template, ToolTip = style.ToString(),
                Margin = new Thickness(_swatches.Count == 0 ? 0 : 2, 0, 0, 0), Cursor = System.Windows.Input.Cursors.Hand, Focusable = true,
            };
            AutomationProperties.SetName(button, style.ToString());
            button.Checked += (_, _) => { Ring(); if (!_setting) Chosen?.Invoke(style); };
            button.Unchecked += (_, _) => Ring();
            _swatches.Add((button, ring));
            Children.Add(button);
        }
    }

    public void Set(DockIconStyle style)
    {
        _setting = true;
        try { _swatches[(int)style].Button.IsChecked = true; }
        finally { _setting = false; }
        Ring();
    }

    private void Ring()
    {
        foreach (var (button, ring) in _swatches)
            if (button.IsChecked == true)
                ring.SetResourceReference(Border.BorderBrushProperty, "AccentBrush");
            else
                ring.BorderBrush = Brushes.Transparent;
    }

    /// <summary>The mock's swatches: Windows' blue, the dark plate, glass, the tint's ramp.</summary>
    private static Brush Fill(DockIconStyle style)
    {
        Brush brush = style switch
        {
            DockIconStyle.Dark => new SolidColorBrush(Color.FromRgb(0x1D, 0x1D, 0x23)),
            DockIconStyle.Clear => new SolidColorBrush(Color.FromArgb(0x40, 0xFF, 0xFF, 0xFF)),
            DockIconStyle.Tinted => new LinearGradientBrush(Color.FromRgb(0xB7, 0x8F, 0xFF), Color.FromRgb(0x82, 0xAE, 0xFF), new Point(0.2, 0), new Point(0.8, 1)),
            _ => new SolidColorBrush(Color.FromRgb(0x2A, 0x6D, 0xF4)),
        };
        brush.Freeze();
        return brush;
    }
}
