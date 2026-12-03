// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace Chippi.Island.Tests;

/// <summary>
/// A rail page laid out at the macOS shell's open notch: 366 wide, at most a full page tall. Linked into the rail pages'
/// feature test projects; it shows nothing.
/// </summary>
internal static class NotchFit
{
    public const double Width = 366, Height = 304;

    /// <summary>Lays <paramref name="page"/> out at 366 and fails on any text, control or shape that ends past its right edge.</summary>
    public static void Check(FrameworkElement page, string what)
    {
        var host = new Border { Width = Width, Child = page };
        host.Measure(new Size(Width, Height));
        host.Arrange(new Rect(0, 0, Width, Height));
        host.UpdateLayout();
        host.UpdateLayout(); // a page that lays out again at its new width (the Shelf's tiles)
        foreach (var shown in Visible(page))
        {
            double right = shown.TranslatePoint(new Point(shown.ActualWidth, 0), page).X;
            Assert.True(right <= Width + 0.5, $"{what}: {shown.GetType().Name} {(shown as TextBlock)?.Text} ends at {right:0.#}");
        }
        host.Child = null;
    }

    private static IEnumerable<FrameworkElement> Visible(DependencyObject root)
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            if (VisualTreeHelper.GetChild(root, i) is not FrameworkElement child || child.Visibility != Visibility.Visible || child.ActualWidth <= 0)
                continue;
            if (child is TextBlock or Control or System.Windows.Shapes.Shape)
                yield return child;
            foreach (var nested in Visible(child))
                yield return nested;
        }
    }
}
