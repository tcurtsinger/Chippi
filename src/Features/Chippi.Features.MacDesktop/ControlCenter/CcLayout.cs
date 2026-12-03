// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>Where a tile sits in the panel's four columns.</summary>
public readonly record struct CcCell(int Row, int Column, int Span);

/// <summary>The panel's grid and its arrow keys. Pure and tested.</summary>
public static class CcLayout
{
    public const int Columns = 4;

    /// <summary>
    /// Each tile's cell, in order: left to right, a tile that doesn't fit the row's rest starts the next row. A square that
    /// follows a 2-wide tile fills beside it.
    /// </summary>
    public static IReadOnlyList<CcCell> Place(IReadOnlyList<int> spans)
    {
        var cells = new List<CcCell>(spans.Count);
        int row = 0, column = 0;
        foreach (int raw in spans)
        {
            int span = Math.Clamp(raw, 1, Columns);
            if (column + span > Columns)
            {
                row++;
                column = 0;
            }
            cells.Add(new CcCell(row, column, span));
            column += span;
            if (column >= Columns)
            {
                row++;
                column = 0;
            }
        }
        return cells;
    }

    /// <summary>The rows the cells take.</summary>
    public static int Rows(IReadOnlyList<CcCell> cells) => cells.Count == 0 ? 0 : cells.Max(c => c.Row) + 1;

    /// <summary>
    /// The tile an arrow key moves to from <paramref name="from"/>: Left and Right step through the order, Up and Down go to
    /// the tile in the row above or below that overlaps this one's left column (else the nearest). It stays put at an edge.
    /// </summary>
    public static int Move(IReadOnlyList<CcCell> cells, int from, CcArrow arrow)
    {
        if (cells.Count == 0)
            return -1;
        if (from < 0 || from >= cells.Count)
            return 0;
        switch (arrow)
        {
            case CcArrow.Left:
                return Math.Max(0, from - 1);
            case CcArrow.Right:
                return Math.Min(cells.Count - 1, from + 1);
        }
        var here = cells[from];
        int row = here.Row + (arrow == CcArrow.Down ? 1 : -1);
        int best = -1;
        int bestDistance = int.MaxValue;
        for (int i = 0; i < cells.Count; i++)
        {
            var cell = cells[i];
            if (cell.Row != row)
                continue;
            int distance = here.Column >= cell.Column && here.Column < cell.Column + cell.Span ? 0
                : Math.Min(Math.Abs(cell.Column - here.Column), Math.Abs(cell.Column + cell.Span - 1 - here.Column));
            if (distance < bestDistance)
                (best, bestDistance) = (i, distance);
        }
        return best < 0 ? from : best;
    }
}

public enum CcArrow { Left, Right, Up, Down }
