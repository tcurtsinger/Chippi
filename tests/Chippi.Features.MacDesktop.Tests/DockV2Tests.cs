// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Core.Actions;
using Chippi.Features.MacDesktop.Dock;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>Dock v2's recent apps, labels, custom icons, tint choices and the preview's title row, all without a window.</summary>
public sealed class DockV2Tests
{
    private static ListedWindow Window(int handle, string exe, string title = "") => new(handle, 1, Path.GetFileNameWithoutExtension(exe), title, exe, false, 0);

    private static DockApp App(string exe, bool pinned, bool running) =>
        new(DockApps.Key(exe), exe, exe, Path.GetFileNameWithoutExtension(exe), pinned, running ? [Window(1, exe)] : []);

    // ----- Recent apps -----

    [Fact]
    public void An_unpinned_app_that_closes_goes_first_in_recent()
    {
        var before = new[] { App(@"C:\a.exe", true, true), App(@"C:\b.exe", false, true), App(@"C:\c.exe", false, true) };
        var now = new[] { App(@"C:\a.exe", true, false), App(@"C:\c.exe", false, true) };
        var recent = DockApps.Remember([@"C:\old.exe"], before, now);
        Assert.Equal([@"C:\b.exe", @"C:\old.exe"], recent);
    }

    [Fact]
    public void A_pinned_app_closing_is_never_recent_and_three_are_kept()
    {
        var before = new[] { App(@"C:\pinned.exe", true, true), App(@"C:\d.exe", false, true) };
        var now = new[] { App(@"C:\pinned.exe", true, false) };
        var recent = DockApps.Remember([@"C:\x.exe", @"C:\y.exe", @"C:\z.exe"], before, now);
        Assert.Equal([@"C:\d.exe", @"C:\x.exe", @"C:\y.exe"], recent);
    }

    [Fact]
    public void A_recent_app_opened_again_or_pinned_leaves_recent()
    {
        var now = new[] { App(@"C:\X.EXE", false, true), App(@"C:\y.exe", true, false) };
        var recent = DockApps.Remember([@"C:\x.exe", @"C:\y.exe", @"C:\z.exe"], [], now);
        Assert.Equal([@"C:\z.exe"], recent);
    }

    [Fact]
    public void An_app_still_open_on_another_desktop_is_not_recent()
    {
        var before = new[] { App(@"C:\b.exe", false, true) };
        var everywhere = new[] { App(@"C:\b.exe", false, true) }; // its window is on another desktop now
        Assert.Empty(DockApps.Remember([], before, everywhere));
    }

    [Fact]
    public void Recent_tiles_are_named_as_pins_and_never_share_a_key_with_the_app()
    {
        var apps = new[] { App(@"C:\running.exe", false, true) };
        var shown = DockApps.Recent([@"C:\running.exe", @"C:\gone.exe"], apps, launch => new DockPin(launch, launch, "Gone"));
        var tile = Assert.Single(shown);
        Assert.Equal(@"C:\gone.exe", tile.Launch);
        Assert.Equal("Gone", tile.Name);
        Assert.False(tile.Running);
        Assert.True(DockApps.IsRecent(tile));
        Assert.NotEqual(DockApps.Key(@"C:\gone.exe"), tile.Key);
    }

    // ----- Labels -----

    [Fact]
    public void A_label_waits_120ms_then_shows_at_once_while_moving_along()
    {
        var now = new DateTime(2026, 12, 3, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(TimeSpan.FromMilliseconds(120), DockLayout.LabelWait(null, now));
        Assert.Equal(TimeSpan.Zero, DockLayout.LabelWait(now.AddMilliseconds(-100), now));
        Assert.Equal(TimeSpan.FromMilliseconds(120), DockLayout.LabelWait(now.AddMilliseconds(-400), now));
    }

    // ----- Custom icons -----

    [Fact]
    public void A_picked_icon_is_copied_into_the_folder_and_named_for_its_pin()
    {
        string root = Directory.CreateTempSubdirectory("chippi-dock-icons-").FullName;
        try
        {
            string source = Path.Combine(root, "Pick.PNG");
            File.WriteAllBytes(source, Png(32));
            string folder = Path.Combine(root, DockIcons.FolderName);
            var at = new DateTime(2026, 12, 3, 0, 0, 0, DateTimeKind.Utc);
            string kept = DockIcons.Keep(source, folder, @"C:\Apps\Tool.exe", at);
            Assert.True(File.Exists(kept));
            Assert.True(DockIcons.Inside(kept, folder));
            Assert.EndsWith(".png", kept, StringComparison.Ordinal);
            Assert.StartsWith(DockIcons.Name(@"c:\apps\tool.exe"), Path.GetFileName(kept), StringComparison.Ordinal);
            Assert.NotEqual(kept, DockIcons.Keep(source, folder, @"C:\Apps\Tool.exe", at.AddSeconds(1))); // a new pick, a new name
            Assert.Throws<ArgumentException>(() => DockIcons.Keep(Path.Combine(root, "notes.txt"), folder, "x", at));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Dropping_a_kept_icon_deletes_only_inside_its_folder()
    {
        string root = Directory.CreateTempSubdirectory("chippi-dock-icons-").FullName;
        try
        {
            string folder = Path.Combine(root, DockIcons.FolderName);
            Directory.CreateDirectory(folder);
            string inside = Path.Combine(folder, "a.ico"), outside = Path.Combine(root, "b.ico"), sibling = Path.Combine(root, DockIcons.FolderName + "-2", "c.ico");
            Directory.CreateDirectory(Path.GetDirectoryName(sibling)!);
            foreach (var file in new[] { inside, outside, sibling })
                File.WriteAllBytes(file, [1]);
            DockIcons.Drop(outside, folder);
            DockIcons.Drop(sibling, folder);
            DockIcons.Drop(Path.Combine(folder, "..", "b.ico"), folder);
            DockIcons.Drop(inside, folder);
            Assert.True(File.Exists(outside));
            Assert.True(File.Exists(sibling));
            Assert.False(File.Exists(inside));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_refused_save_keeps_the_old_icon_and_drops_only_the_new_copy(bool reset)
    {
        string root = Directory.CreateTempSubdirectory("chippi-dock-icons-").FullName;
        try
        {
            var (folder, old, fresh) = Icons(root);
            string? kept = reset ? null : fresh;
            string? settings = old;
            Assert.False(DockIcons.Swap(old, kept, folder, () => { /* the store refused the write: nothing committed */ }, () => settings));
            Assert.True(File.Exists(old));
            Assert.Equal(reset, File.Exists(fresh)); // Change drops its new copy; Reset had none
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void A_save_that_commits_then_fails_to_refresh_keeps_the_icon_the_settings_name(bool reset)
    {
        string root = Directory.CreateTempSubdirectory("chippi-dock-icons-").FullName;
        try
        {
            var (folder, old, fresh) = Icons(root);
            string? kept = reset ? null : fresh;
            string? settings = old;
            // Persisted and assigned, then the dock's refresh threw: DockController.Save reports false, the settings changed.
            bool moved = DockIcons.Swap(old, kept, folder, () => settings = kept, () => settings);
            Assert.True(moved);
            Assert.False(File.Exists(old));
            if (!reset)
                Assert.True(File.Exists(fresh));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static (string Folder, string Old, string Fresh) Icons(string root)
    {
        string folder = Path.Combine(root, DockIcons.FolderName);
        Directory.CreateDirectory(folder);
        string old = Path.Combine(folder, "old.png"), fresh = Path.Combine(folder, "new.png");
        File.WriteAllBytes(old, [1]);
        File.WriteAllBytes(fresh, [2]);
        return (folder, old, fresh);
    }

    [Fact]
    public void A_png_loads_as_a_fitted_premultiplied_icon_and_a_bad_one_as_none()
    {
        string root = Directory.CreateTempSubdirectory("chippi-dock-icons-").FullName;
        try
        {
            string good = Path.Combine(root, "good.png"), bad = Path.Combine(root, "bad.png");
            File.WriteAllBytes(good, Png(300));
            File.WriteAllBytes(bad, [1, 2, 3]);
            var icon = DockIcons.LoadPicture(good, 96);
            Assert.NotNull(icon);
            Assert.Equal(PixelFormats.Pbgra32, icon.Format);
            Assert.True(icon.PixelWidth <= 256 && icon.PixelHeight <= 256);
            Assert.True(icon.IsFrozen);
            Assert.Null(DockIcons.LoadPicture(bad, 96));
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static byte[] Png(int size)
    {
        var pixels = new byte[size * size * 4];
        for (int i = 0; i < pixels.Length; i += 4)
            (pixels[i], pixels[i + 1], pixels[i + 2], pixels[i + 3]) = (40, 120, 220, 255);
        var bitmap = BitmapSource.Create(size, size, 96, 96, PixelFormats.Bgra32, null, pixels, size * 4);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    // ----- Settings -----

    [Fact]
    public void Tint_choices_round_trip_and_an_unknown_one_reads_as_the_accent()
    {
        for (int i = 0; i < IconStyles.Tints.Count; i++)
            Assert.Equal(i, IconStyles.TintIndex(IconStyles.Tints[i].Hex));
        Assert.Equal(0, IconStyles.TintIndex("#123456"));
        Assert.Equal(1, IconStyles.TintIndex(IconStyles.Tints[1].Hex!.ToLowerInvariant()));
    }

    [Fact]
    public void Dock_v2_settings_default_and_survive_a_save()
    {
        var fresh = new MacDesktopSettings();
        Assert.True(fresh.Labels);
        Assert.False(fresh.RecentApps);
        Assert.Equal(DockIconStyle.Default, fresh.IconStyle);
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
        var settings = fresh with
        {
            IconStyle = DockIconStyle.Tinted, Tint = "#A779FF", Labels = false, RecentApps = true, Recent = [@"C:\a.exe"],
            CustomIcons = new Dictionary<string, string> { [@"C:\A.EXE"] = @"C:\data\dock-icons\a.png" },
        };
        var back = JsonSerializer.Deserialize<MacDesktopSettings>(JsonSerializer.Serialize(settings, options), options)!;
        back.Validate();
        Assert.Equal(settings, back);
    }

    // ----- Hover preview -----

    [Fact]
    public void A_preview_title_sits_in_its_own_row_under_the_picture_in_both_themes()
    {
        IconStyleTests.OnSta(() =>
        {
            foreach (bool light in new[] { false, true })
            {
                var palette = PreviewPalette.For(light);
                var slot = DockPreview.Slot("Quarterly report.docx - Word", palette);
                slot.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                slot.Arrange(new Rect(slot.DesiredSize));
                slot.UpdateLayout();
                var text = ((Grid)slot.Child).Children.OfType<TextBlock>().Single();
                var top = text.TranslatePoint(new Point(0, 0), slot);
                // The picture's room is 4..SlotHeight-4; the title starts under it and ends inside the slot.
                Assert.True(top.Y >= DockPreview.SlotHeight - 4, $"title at {top.Y}");
                Assert.True(top.Y + text.ActualHeight <= slot.ActualHeight - 4 + 0.5);
                Assert.True(text.ActualHeight > 10);
                var ink = ((SolidColorBrush)text.Foreground).Color;
                var card = ((SolidColorBrush)palette.Card).Color;
                Assert.True(Math.Abs(Luma(ink) - Luma(card)) > 0.6, $"{ink} on {card}");
            }
        });
    }

    private static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;

    /// <summary>With CHIPPI_ISLAND_SHOTS: the preview card with three windows, dark and light, picture rooms marked.</summary>
    [Fact]
    public void Render_preview_titles()
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        if (string.IsNullOrWhiteSpace(output))
            return;
        Directory.CreateDirectory(output);
        IconStyleTests.OnSta(() =>
        {
            var page = new StackPanel { Background = new SolidColorBrush(Color.FromRgb(0x50, 0x3A, 0x8C)) };
            foreach (bool light in new[] { false, true })
            {
                var palette = PreviewPalette.For(light);
                var row = new StackPanel { Orientation = Orientation.Horizontal };
                foreach (var title in new[] { "Quarterly report.docx - Word", "Inbox - Outlook", "A very long window title that runs past the slot's width" })
                {
                    var slot = DockPreview.Slot(title, palette);
                    // Stand-in for Windows' picture, which DWM draws over the card on screen.
                    var picture = new Border { Background = new SolidColorBrush(Color.FromRgb(0x9A, 0xB4, 0xD8)), Margin = new Thickness(10, 8, 10, 8) };
                    ((Grid)slot.Child).Children.Insert(0, picture);
                    row.Children.Add(slot);
                }
                page.Children.Add(new Border
                {
                    Margin = new Thickness(24), Padding = new Thickness(DockPreview.Pad), CornerRadius = new CornerRadius(8), BorderThickness = new Thickness(1),
                    Background = palette.Card, BorderBrush = palette.Edge, Child = row, HorizontalAlignment = HorizontalAlignment.Left,
                });
            }
            page.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            page.Arrange(new Rect(page.DesiredSize));
            page.UpdateLayout();
            const int zoom = 2;
            var bitmap = new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth * zoom), (int)Math.Ceiling(page.ActualHeight * zoom), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
            bitmap.Render(page);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            using var file = File.Create(Path.Combine(output, "dock-preview-titles.png"));
            encoder.Save(file);
        });
    }
}
