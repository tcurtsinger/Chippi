// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Windows;
using System.Windows.Controls;

namespace Chippi.App.Island;

/// <summary>
/// Holds the page in the card. While <see cref="Watching"/> (the macOS shell's notch, which hugs its page) it measures the
/// page at its natural height as well, and says when that changes after the page has opened: System's overview to CPU,
/// Clipboard's search results, Scratchpad's tabs. Elsewhere it's a plain decorator.
/// </summary>
internal sealed class PageFitter : Decorator
{
    private double _natural = double.NaN;

    public bool Watching { get; set; }

    /// <summary>The page's own height at the card's width, as last measured.</summary>
    public double Natural => _natural;

    /// <summary>The page's natural height changed; raised after layout, never during it.</summary>
    public event Action? NaturalChanged;

    protected override Size MeasureOverride(Size constraint)
    {
        if (Child is not { } child)
            return default;
        if (!Watching)
        {
            child.Measure(constraint);
            return child.DesiredSize;
        }
        child.Measure(new Size(constraint.Width, double.PositiveInfinity));
        double natural = child.DesiredSize.Height;
        if (!natural.Equals(_natural))
        {
            bool first = double.IsNaN(_natural);
            _natural = natural;
            if (!first)
                Dispatcher.BeginInvoke(() => NaturalChanged?.Invoke());
        }
        return new Size(child.DesiredSize.Width, Math.Min(natural, constraint.Height));
    }

    protected override Size ArrangeOverride(Size arrangeSize)
    {
        Child?.Arrange(new Rect(arrangeSize));
        return arrangeSize;
    }

    /// <summary>Forgets the last height: the next page's first measure is its opening, not a change.</summary>
    public void Reset() => _natural = double.NaN;
}
