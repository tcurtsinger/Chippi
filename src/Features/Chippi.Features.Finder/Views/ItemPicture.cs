// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Shell;

namespace Chippi.Features.Finder.Views;

/// <summary>
/// An item's picture, drawn, not laid out: Windows' thumbnail or icon once it's read, and until then (or for a folder) the
/// mock's glyph. A recycled row sets <see cref="Item"/> again; the request for the item it showed before is cancelled.
/// </summary>
public sealed class ItemPicture : FrameworkElement
{
    private FinderItem? _item;
    private ImageSource? _image;
    private CancellationTokenSource? _loading;

    public ItemPicture(double size, FinderPalette palette, IThumbnails? thumbnails)
    {
        Size = size;
        Palette = palette;
        Thumbnails = thumbnails;
        Width = size;
        Height = size;
        IsHitTestVisible = false;
        Unloaded += (_, _) => Cancel();
    }

    public double Size { get; }

    public FinderPalette Palette { get; set; }

    public IThumbnails? Thumbnails { get; }

    /// <summary>Whether Windows' picture shows (not the glyph): the tests' check that pictures load.</summary>
    public bool ShowsImage => _image is not null;

    /// <summary>The pixels asked of Windows: twice the size, so a 200% display and the 2x shots stay sharp.</summary>
    public int Pixels => (int)Math.Ceiling(Size * 2);

    public FinderItem? Item
    {
        get => _item;
        set
        {
            if (ReferenceEquals(value, _item))
                return;
            Cancel();
            _item = value;
            _image = null;
            if (value is { IsFolder: false } && Thumbnails is { } thumbnails)
            {
                _image = thumbnails.Cached(value, Pixels);
                if (_image is null)
                    Load(value, thumbnails);
            }
            InvalidateVisual();
        }
    }

    private async void Load(FinderItem item, IThumbnails thumbnails)
    {
        var cancel = _loading = new CancellationTokenSource();
        try
        {
            var image = await thumbnails.GetAsync(item, Pixels, cancel.Token);
            if (!cancel.IsCancellationRequested && ReferenceEquals(item, _item) && image is not null)
            {
                _image = image;
                InvalidateVisual();
            }
        }
        catch (OperationCanceledException) { }
    }

    private void Cancel()
    {
        _loading?.Cancel();
        _loading = null;
    }

    protected override void OnRender(DrawingContext dc)
    {
        if (_item is null)
            return;
        if (_image is { } image)
        {
            double scale = Math.Min(Size / image.Width, Size / image.Height);
            double w = image.Width * scale, h = image.Height * scale;
            dc.DrawImage(image, new Rect((Size - w) / 2, (Size - h) / 2, w, h));
            return;
        }
        if (_item.IsFolder)
            DrawFolder(dc, Size, Palette.Folder);
        else
            DrawDocument(dc, Size, _item.Extension, Palette);
    }

    /// <summary>The mock's folder: a tab and a body, in the folder blue.</summary>
    public static void DrawFolder(DrawingContext dc, double size, Brush folder)
    {
        double w = size, h = size * 50 / 64, top = (size - h) / 2;
        var color = (folder as SolidColorBrush)?.Color ?? Colors.SteelBlue;
        var tab = new SolidColorBrush(Shade(color, 0.85));
        tab.Freeze();
        double r = Math.Max(1, size / 16);
        dc.DrawRoundedRectangle(tab, null, new Rect(0, top, w * 28 / 64, h * 10 / 50 + r), r, r);
        var body = new LinearGradientBrush(color, Shade(color, 0.8), 90);
        body.Freeze();
        dc.DrawRoundedRectangle(body, null, new Rect(0, top + h * 6 / 50, w, h - h * 6 / 50), r * 1.4, r * 1.4);
    }

    /// <summary>A page with its extension on a colored badge, for a file Windows has no picture of yet.</summary>
    public static void DrawDocument(DrawingContext dc, double size, string extension, FinderPalette palette)
    {
        double h = size * 56 / 64, w = h * 44 / 56, left = (size - w) / 2, top = (size - h) / 2;
        var paper = new Rect(left, top, w, h);
        double r = Math.Max(1, size / 16);
        dc.DrawRoundedRectangle(Paper, Edge, paper, r, r);
        string label = extension.TrimStart('.').ToUpperInvariant();
        if (label.Length == 0 || size < 32)
        {
            if (size < 32)
                dc.DrawRectangle(Badge(extension), null, new Rect(left, top + h - Math.Max(2, h / 4), w, Math.Max(2, h / 4)));
            return;
        }
        if (label.Length > 4)
            label = label[..4];
        var text = new FormattedText(label, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, BadgeFace, size * 9 / 64,
            Brushes.White, 1.25);
        double bw = text.Width + size * 8 / 64, bh = text.Height + size * 2 / 64;
        var badge = new Rect(left + (w - bw) / 2, top + h - bh - size * 6 / 64, bw, bh);
        dc.DrawRoundedRectangle(Badge(extension), null, badge, size * 3 / 64, size * 3 / 64);
        dc.DrawText(text, new Point(badge.Left + (bw - text.Width) / 2, badge.Top + (bh - text.Height) / 2));
    }

    private static readonly Typeface BadgeFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.Bold, FontStretches.Normal);
    private static readonly Brush Paper = Frozen(Color.FromRgb(0xF4, 0xF4, 0xF6));
    private static readonly Pen Edge = FrozenPen(Color.FromArgb(0x4D, 0, 0, 0), 0.5);

    private static Brush Badge(string extension) => extension switch
    {
        ".pdf" => Frozen(Color.FromRgb(0xD9, 0x3A, 0x3A)),
        ".xlsx" or ".xls" or ".csv" => Frozen(Color.FromRgb(0x1F, 0x8A, 0x4C)),
        ".docx" or ".doc" or ".rtf" => Frozen(Color.FromRgb(0x2B, 0x57, 0x9A)),
        ".pptx" or ".ppt" => Frozen(Color.FromRgb(0xC4, 0x3E, 0x1C)),
        ".zip" or ".7z" or ".rar" or ".gz" or ".tar" => Frozen(Color.FromRgb(0x8A, 0x6D, 0x3B)),
        ".exe" or ".msi" or ".msix" or ".bat" or ".cmd" or ".ps1" => Frozen(Color.FromRgb(0x4A, 0x6C, 0xF7)),
        _ => Frozen(Color.FromRgb(0x55, 0x55, 0x5C)),
    };

    private static Color Shade(Color color, double by) =>
        Color.FromArgb(color.A, (byte)(color.R * by), (byte)(color.G * by), (byte)(color.B * by));

    private static SolidColorBrush Frozen(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }

    private static Pen FrozenPen(Color color, double thickness)
    {
        var pen = new Pen(Frozen(color), thickness);
        pen.Freeze();
        return pen;
    }
}
