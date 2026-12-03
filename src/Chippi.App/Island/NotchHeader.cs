// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;

namespace Chippi.App.Island;

/// <summary>
/// In the notch a page's own header keeps its controls, but its title shows only while it says something the band
/// doesn't: Clipboard's "Clipboard" goes, System's "CPU" on a detail page stays. A row left with nothing showing goes too.
/// Disposing shows the title again, for the puck.
/// </summary>
internal sealed class NotchHeader : IDisposable
{
    private static readonly DependencyPropertyDescriptor TextChanges = DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock));
    private static readonly DependencyPropertyDescriptor VisibilityChanges = DependencyPropertyDescriptor.FromProperty(UIElement.VisibilityProperty, typeof(UIElement));

    private readonly FrameworkElement _row;
    private readonly IReadOnlyList<string> _band;
    private readonly List<TextBlock> _titles;
    private readonly List<UIElement> _others;
    private bool _fitting;

    private NotchHeader(Panel header, FrameworkElement row, IReadOnlyList<string> band, List<TextBlock> titles)
    {
        _row = row;
        _band = band;
        _titles = titles;
        _others = [.. header.Children.OfType<UIElement>().Where(c => c is not TextBlock t || !titles.Contains(t))];
        foreach (var title in titles)
            TextChanges.AddValueChanged(title, OnChanged);
        foreach (var other in _others)
            VisibilityChanges.AddValueChanged(other, OnChanged);
        Fit();
    }

    /// <summary>
    /// Watches <paramref name="header"/>'s title (a semibold TextBlock of its own) while it shows in the notch, whose band
    /// reads one of <paramref name="band"/>; null for a header with no title, such as a field or tabs.
    /// </summary>
    public static IDisposable? Watch(FrameworkElement header, FrameworkElement row, IReadOnlyList<string> band)
    {
        if (header is not Panel panel)
            return null;
        var titles = panel.Children.OfType<TextBlock>().Where(t => t.FontWeight == FontWeights.SemiBold).ToList();
        return titles.Count == 0 ? null : new NotchHeader(panel, row, band, titles);
    }

    private void OnChanged(object? sender, EventArgs e) => Fit();

    private void Fit()
    {
        if (_fitting)
            return;
        _fitting = true;
        try
        {
            foreach (var title in _titles)
                title.Visibility = _band.Contains(title.Text, StringComparer.Ordinal) ? Visibility.Collapsed : Visibility.Visible;
            bool any = _titles.Any(t => t.Visibility == Visibility.Visible) || _others.Any(o => o.Visibility == Visibility.Visible);
            _row.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        }
        finally { _fitting = false; }
    }

    public void Dispose()
    {
        foreach (var title in _titles)
        {
            TextChanges.RemoveValueChanged(title, OnChanged);
            title.Visibility = Visibility.Visible;
        }
        foreach (var other in _others)
            VisibilityChanges.RemoveValueChanged(other, OnChanged);
        _row.Visibility = Visibility.Visible;
    }
}
