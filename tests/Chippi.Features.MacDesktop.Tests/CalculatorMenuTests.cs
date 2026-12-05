// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Features.Calculator;
using Chippi.Features.Calculator.Views;
using Chippi.Features.MacDesktop.MenuBar;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// Calculator's own Win32 menu (made without a window) read as the bar reads an app's menu and drawn with the bar's menu style, offscreen.
/// With CHIPPI_ISLAND_SHOTS it saves the View menu (`calculator-view-menu-dark.png`, `-light.png`). The open menu on a real bar is a live check.
/// </summary>
public sealed class CalculatorMenuTests
{
    [Fact]
    public void The_bar_reads_edit_and_view_with_their_shortcuts_and_the_tick() => IconStyleTests.OnSta(() =>
    {
        nint menu = CalcMenu.Create(new CalculatorSettings { View = CalcMode.Basic });
        try
        {
            var titles = AppMenus.TitlesOf(menu);
            Assert.Equal(["Edit", "View"], titles.Select(t => t.Text));
            var view = MenuBarController.Rows(0, AppMenus.EntriesOf(titles[1].SubMenu));
            Assert.Equal(["Basic", "Scientific", "Convert", "", "Show history"], view.Select(r => r.Text));
            Assert.Equal(["Ctrl+1", "Ctrl+2", "Ctrl+3", null, "Ctrl+T"], view.Select(r => r.Hint));
            Assert.Equal([true, false, false, false, false], view.Select(r => r.Checked));
            Assert.True(view[3].IsSeparator);
            var edit = MenuBarController.Rows(0, AppMenus.EntriesOf(titles[0].SubMenu));
            Assert.Equal(["Copy", "Paste"], edit.Select(r => r.Text));
            Assert.Equal(["Ctrl+C", "Ctrl+V"], edit.Select(r => r.Hint));

            CalcMenu.Check(menu, new CalculatorSettings { View = CalcMode.Scientific, History = true });
            view = MenuBarController.Rows(0, AppMenus.EntriesOf(titles[1].SubMenu));
            Assert.Equal([false, true, false, false, true], view.Select(r => r.Checked));

            if (Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS") is { Length: > 0 } folder)
            {
                CalcMenu.Check(menu, new CalculatorSettings { View = CalcMode.Basic });
                foreach (var theme in new[] { "Dark", "Light" })
                    Shoot(MenuBarController.Rows(0, AppMenus.EntriesOf(titles[1].SubMenu)), theme, Path.Combine(folder, $"calculator-view-menu-{theme.ToLowerInvariant()}.png"));
            }
        }
        finally { CalcMenu.Destroy(menu); }
    });

    private static void Shoot(IReadOnlyList<BarMenuItem> rows, string theme, string path)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        // A ContextMenu takes no parent: it's drawn on its own, as its popup draws it, then laid on a backdrop.
        var menu = BarMenu.Build(rows);
        // The app's theme, which the bar's menus take their colors from.
        foreach (var source in new[] { $"Themes/{theme}.xaml", "Themes/Palette.xaml" })
            menu.Resources.MergedDictionaries.Insert(0, new ResourceDictionary { Source = new Uri($"pack://application:,,,/Chippi.UI;component/{source}") });
        for (int i = 0; i < 3; i++)
        {
            menu.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            menu.Arrange(new Rect(menu.DesiredSize));
            menu.UpdateLayout();
        }
        Assert.True(menu.DesiredSize.Width > 100 && menu.DesiredSize.Height > 100, $"menu drew at {menu.DesiredSize}");
        var drawn = new RenderTargetBitmap((int)Math.Ceiling(menu.DesiredSize.Width * 2), (int)Math.Ceiling(menu.DesiredSize.Height * 2), 192, 192, PixelFormats.Pbgra32);
        drawn.Render(menu);
        var stage = new Border
        {
            Padding = new Thickness(24),
            Background = new LinearGradientBrush(theme == "Light" ? Color.FromRgb(0x9C, 0xB8, 0xE8) : Color.FromRgb(0x2B, 0x2D, 0x5C), theme == "Light" ? Color.FromRgb(0xF0, 0xC8, 0xD8) : Color.FromRgb(0x5A, 0x2A, 0x4A), 35),
            Child = new Image { Source = drawn, Width = menu.DesiredSize.Width, Height = menu.DesiredSize.Height },
        };
        for (int i = 0; i < 3; i++)
        {
            stage.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            stage.Arrange(new Rect(stage.DesiredSize));
            stage.UpdateLayout();
        }
        var size = stage.DesiredSize;
        var bitmap = new RenderTargetBitmap((int)Math.Ceiling(size.Width * 2), (int)Math.Ceiling(size.Height * 2), 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(stage);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
    }
}
