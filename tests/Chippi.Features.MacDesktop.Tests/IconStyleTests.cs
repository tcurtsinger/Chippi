// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Features.MacDesktop.Dock;
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>The dock's icon styles on drawn pixels (pure), and with CHIPPI_ISLAND_SHOTS each style over Windows' real icons.</summary>
public sealed class IconStyleTests
{
    /// <summary>A premultiplied pixel.</summary>
    private static byte[] Pixel(byte r, byte g, byte b, byte a) =>
        [(byte)(b * a / 255), (byte)(g * a / 255), (byte)(r * a / 255), a];

    private static byte[] Join(params byte[][] pixels) => [.. pixels.SelectMany(p => p)];

    [Fact]
    public void Default_and_Dark_leave_the_pixels_alone()
    {
        var icon = Join(Pixel(200, 30, 30, 255), Pixel(20, 200, 40, 128), Pixel(0, 0, 0, 0));
        foreach (var style in new[] { DockIconStyle.Default, DockIconStyle.Dark })
        {
            var copy = icon.ToArray();
            IconStyles.Apply(copy, style, Colors.Blue);
            Assert.Equal(icon, copy);
            Assert.False(IconStyles.ChangesPixels(style));
        }
    }

    [Fact]
    public void Clear_is_mostly_gray_and_partly_see_through()
    {
        var icon = Pixel(220, 20, 20, 255);
        IconStyles.Apply(icon, DockIconStyle.Clear, Colors.Blue);
        byte b = icon[0], g = icon[1], r = icon[2], a = icon[3];
        Assert.Equal(204, a); // 80% of its opacity
        Assert.InRange(r - g, 1, 40); // a trace of its red is left, most of it gone
        Assert.True(r <= a && g <= a && b <= a); // still premultiplied
        var clear = Pixel(0, 0, 0, 0);
        IconStyles.Apply(clear, DockIconStyle.Clear, Colors.Blue);
        Assert.Equal(new byte[4], clear);
    }

    [Fact]
    public void Tinted_maps_dark_to_dark_tint_and_light_to_light_tint_keeping_alpha()
    {
        var tint = Color.FromRgb(0x4C, 0xC2, 0xFF);
        var icon = Join(Pixel(10, 10, 10, 255), Pixel(245, 245, 245, 255), Pixel(245, 245, 245, 100));
        IconStyles.Apply(icon, DockIconStyle.Tinted, tint);
        // Dark end: the tint darkened. Light end: the tint lightened. Both lean blue, as the tint does.
        Assert.True(icon[0] > icon[2] && icon[0] < 120, $"{icon[0]},{icon[1]},{icon[2]}");
        Assert.True(icon[4] > 230 && icon[4] >= icon[6], $"{icon[4]},{icon[5]},{icon[6]}");
        Assert.Equal(255, icon[3]);
        Assert.Equal(100, icon[11]); // alpha kept
        Assert.True(icon[8] <= 100 && icon[10] <= 100); // premultiplied under it
    }

    [Fact]
    public void An_icon_of_one_tone_keeps_the_minimum_contrast()
    {
        // A white icon with a slightly off-white detail: stretched, the detail comes apart from the rest.
        var (lo, hi) = IconStyles.Range(Join(Enumerable.Range(0, 50).Select(i => Pixel((byte)(i < 40 ? 250 : 235), 250, 250, 255)).ToArray()));
        Assert.True(hi - lo >= IconStyles.MinContrast - 1e-9);
        Assert.InRange(lo, 0, 1);
        Assert.InRange(hi, 0, 1);
        var (fullLo, fullHi) = IconStyles.Range(Join(Pixel(0, 0, 0, 255), Pixel(128, 128, 128, 255), Pixel(255, 255, 255, 255)));
        Assert.True(fullHi - fullLo > 0.9); // a full-range icon keeps its own range
    }

    [Theory]
    [InlineData("#4CC2FF", true)]
    [InlineData("#4cc2ff", true)]
    [InlineData("4CC2FF", false)]
    [InlineData("#4CC2F", false)]
    [InlineData("#GGGGGG", false)]
    [InlineData(null, false)]
    public void A_tint_is_a_hex_color(string? text, bool ok)
    {
        Assert.Equal(ok, IconStyles.ParseTint(text) is not null);
        if (ok)
            Assert.Equal("#4CC2FF", IconStyles.FormatTint(IconStyles.ParseTint(text)!.Value));
    }

    [Fact]
    public void Settings_refuse_a_bad_tint_and_compare_the_new_fields()
    {
        Assert.Throws<ArgumentException>(() => new MacDesktopSettings { Tint = "blue" }.Validate());
        new MacDesktopSettings { Tint = "#112233", IconStyle = DockIconStyle.Tinted }.Validate();
        Assert.NotEqual(new MacDesktopSettings(), new MacDesktopSettings { IconStyle = DockIconStyle.Clear });
        Assert.NotEqual(new MacDesktopSettings(), new MacDesktopSettings { Labels = false });
        Assert.NotEqual(new MacDesktopSettings(), new MacDesktopSettings { CustomIcons = new Dictionary<string, string> { ["a"] = "b.png" } });
        Assert.Equal(new MacDesktopSettings { Recent = ["a"] }, new MacDesktopSettings { Recent = ["a"] });
    }

    // ---- the shot ----

    /// <summary>
    /// dock-icon-styles.png: Windows' own icons (Notepad and Settings among them) in each style, at 48, on the dock's dark and
    /// light glass, shown 3 times. Shows nothing on screen.
    /// </summary>
    [Fact]
    public async Task Render_each_style_over_real_icons()
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        if (string.IsNullOrWhiteSpace(output))
            return;
        Directory.CreateDirectory(output);
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
        var items = new List<string>
        {
            Path.Combine(windows, "explorer.exe"),
            Path.Combine(windows, "System32", "notepad.exe"),
            "shell:AppsFolder\\windows.immersivecontrolpanel_cw5n1h2txyewy!microsoft.windows.immersivecontrolpanel",
            Path.Combine(windows, "System32", "cmd.exe"),
            Path.Combine(windows, "System32", "mspaint.exe"),
            Path.Combine(windows, "System32", "calc.exe"),
            Path.Combine(windows, "System32", "taskmgr.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads"),
        };
        if (Environment.GetEnvironmentVariable("CHIPPI_DOCK_SHOT_ITEMS") is { Length: > 0 } extra)
            items.InsertRange(0, extra.Split('|', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries));
        var icons = new List<BitmapSource>();
        foreach (var item in items)
            if (await AppIcon.LoadFittedAsync(item, 144) is { } icon)
                icons.Add(icon);

        OnSta(() =>
        {
            var page = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x50, 0x3A, 0x8C)) };
            foreach (bool light in new[] { false, true })
                foreach (var style in Enum.GetValues<DockIconStyle>())
                {
                    var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(10, 6, 10, 6) };
                    row.Children.Add(new TextBlock { Text = $"{style} {(light ? "light" : "dark")}", Width = 110, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, FontSize = 12 });
                    var shelf = new StackPanel { Orientation = Orientation.Horizontal };
                    foreach (var icon in icons)
                    {
                        var tile = DockTile.Still("shot", icon);
                        tile.SetStyle(style, DockWindow.DefaultTint, light);
                        tile.Width = tile.Height = DockLayout.Icon;
                        tile.Margin = new Thickness(5, 0, 5, 0);
                        shelf.Children.Add(tile);
                    }
                    row.Children.Add(new Border
                    {
                        Background = new SolidColorBrush(light ? Color.FromArgb(0xC4, 0xF6, 0xF6, 0xF8) : Color.FromArgb(0xC4, 0x28, 0x28, 0x2E)),
                        CornerRadius = new CornerRadius(18), Padding = new Thickness(8), Child = shelf,
                    });
                    page.Children.Add(row);
                }
            page.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            page.Arrange(new Rect(page.DesiredSize));
            page.UpdateLayout();
            const int zoom = 3;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth * zoom), (int)Math.Ceiling(page.ActualHeight * zoom), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
            bitmap.Render(page);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(output, "dock-icon-styles.png"));
            encoder.Save(file);
        });
    }

    internal static void OnSta(Action body)
    {
        ExceptionDispatchInfo? failure = null;
        var thread = new Thread(() =>
        {
            try { body(); }
            catch (Exception ex) { failure = ExceptionDispatchInfo.Capture(ex); }
            finally { Dispatcher.CurrentDispatcher.InvokeShutdown(); }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        failure?.Throw();
    }
}
