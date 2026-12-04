// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Shell;
using Chippi.Features.Finder.Views;
using Chippi.Island.Tests;

namespace Chippi.Features.Finder.Tests;

/// <summary>
/// Finder's window content, built and laid out offscreen: nothing shows on the desktop. With CHIPPI_ISLAND_SHOTS it saves
/// each view of a 5,000-item Downloads, Quick Look and the light or dark theme (CHIPPI_SHOTS_THEME=light); with
/// CHIPPI_FINDER_TIMINGS it writes the opening, view switch and scroll times over 5,000 real files in a temp folder.
/// </summary>
public sealed class ScreenTests
{
    private const double Width = 1060, Height = 640;

    private static bool Light => WpfTestThread.ShotsTheme == "Light";

    /// <summary>Newest first, as a Downloads is usually read: the kinds mix.</summary>
    private static FinderModel Newest() => Fixture.Model(new Fixture.SettingsStore { Value = new FinderSettings { SortBy = SortColumn.Modified, SortAscending = false } });

    private static FinderView View(FinderModel model, bool glass = false) => new(model, FinderPalette.For(Light), glass) { Width = Width, Height = Height };

    private static void Settle(FrameworkElement element)
    {
        for (int i = 0; i < 3; i++)
        {
            element.Measure(new Size(element.Width, element.Height));
            element.Arrange(new Rect(0, 0, element.Width, element.Height));
            element.UpdateLayout();
            Dispatcher.CurrentDispatcher.Invoke(() => { }, DispatcherPriority.Background);
        }
    }

    private static IEnumerable<T> Walk<T>(DependencyObject root) where T : DependencyObject
    {
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            if (child is T found) yield return found;
            foreach (var nested in Walk<T>(child)) yield return nested;
        }
    }

    // Offscreen nothing is IsVisible (it needs a window): an item shows when it and every parent is Visible.
    private static ItemPicture[] Pictures(FinderView view) => [.. Walk<ItemPicture>(view).Where(p => p.Item is not null && Shown(p, view))];

    private static bool Shown(DependencyObject element, DependencyObject root)
    {
        for (var at = element; at is not null && at != root; at = VisualTreeHelper.GetParent(at))
            if (at is UIElement { Visibility: not Visibility.Visible })
                return false;
        return true;
    }

    [Fact]
    public void Each_view_opens_filled_and_follows_the_selection() => WpfTestThread.Run(() =>
    {
        var model = Newest();
        var view = View(model);
        WpfTestThread.Wait(model.OpenAsync(Fixture.Downloads));
        foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Columns, ViewMode.Gallery })
        {
            model.SetView(mode);
            if (mode == ViewMode.Gallery)
                model.Click(25, false, false); // a photo, on the stage; the strip starts with folders
            Settle(view);
            var pictures = Pictures(view);
            Assert.True(pictures.Length >= (mode == ViewMode.Gallery ? 8 : 18), $"{mode}: {pictures.Length} items drawn");
            Assert.True(pictures.Length < 400, $"{mode}: {pictures.Length} items drawn: not virtualized");
            Assert.True(pictures.Any(p => p.ShowsImage), $"{mode}: no photo drawn among {string.Join(", ", pictures.Take(40).Select(p => p.Item!.Name))}"); // the photos' pictures, not their glyphs
        }
        view.Body!.RevealFocus();
        Settle(view);
        var strip = view.Body.Scroller!;
        Assert.True(Pictures(view).Count(p => ReferenceEquals(p.Item, model.Items[25])) == 2,
            $"the strip shows the photo on the stage: offset {strip.HorizontalOffset}, viewport {strip.ViewportWidth}, extent {strip.ExtentWidth}");
        Assert.Equal("1 of 5,000 selected, 412 GB available", view.StatusText);
        model.ClearSelection();
        Assert.Equal("5,000 items, 412 GB available", view.StatusText);
        model.SetView(ViewMode.Icons);
        Settle(view);
        int columns = ((IconsBody)view.Body!).Columns;
        Assert.Equal(7, columns); // (1060 - 210 - 36 + 10) / 106
        model.Click(0, false, false);
        Assert.True(view.Key(System.Windows.Input.Key.Down, System.Windows.Input.ModifierKeys.None));
        Assert.Equal(columns, model.Focus);
        Assert.True(view.Key(System.Windows.Input.Key.End, System.Windows.Input.ModifierKeys.None));
        Settle(view);
        Assert.Equal(4999, model.Focus);
        Assert.Contains(Pictures(view), p => ReferenceEquals(p.Item, model.Items[4999])); // scrolled to it
    });

    [Fact]
    public void Quick_look_shows_a_picture_or_the_card() => WpfTestThread.Run(() =>
    {
        var model = Fixture.Model();
        WpfTestThread.Wait(model.OpenAsync(Fixture.Downloads));
        var card = new QuickLookCard(model, FinderPalette.For(Light), glass: false, live: false);
        card.Show(model.Items.First(i => i.Extension == ".jpg"));
        Assert.Equal("picture", card.Shows);
        card.Show(model.Items.First(i => i.Extension == ".pdf"));
        Assert.Equal("card", card.Shows);
    });

    // ---- the shots ----

    [Fact]
    public void Render_each_view_at_five_thousand_items()
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        if (string.IsNullOrWhiteSpace(output)) return;
        Directory.CreateDirectory(output);
        string theme = WpfTestThread.ShotsTheme.ToLowerInvariant();
        WpfTestThread.Run(() =>
        {
            var model = Newest();
            var view = View(model, glass: true);
            WpfTestThread.Wait(model.OpenAsync(Fixture.Downloads));
            foreach (var mode in new[] { ViewMode.Icons, ViewMode.List, ViewMode.Columns, ViewMode.Gallery })
            {
                model.SetView(mode);
                model.Click(mode switch { ViewMode.List => 2, ViewMode.Icons or ViewMode.Gallery => 26, _ => 24 }, false, false);
                Settle(view);
                view.Body!.RevealFocus();
                Settle(view);
                Save(Desktop(view), Path.Combine(output, $"finder-{mode.ToString().ToLowerInvariant()}-{theme}.png"));
            }
            model.SetView(ViewMode.Icons);
            model.Click(26, false, false); // Screenshot.png
            var card = new QuickLookCard(model, view.Palette, glass: false, live: false);
            card.Show(model.Items[26]);
            view.Overlay(new Grid { Background = view.Palette.Dim, Children = { card } });
            Settle(view);
            Save(Desktop(view), Path.Combine(output, $"finder-quicklook-{theme}.png"));
            card.Show(model.Items.First(i => i.Extension == ".pdf"));
            Settle(view);
            Save(Desktop(view), Path.Combine(output, $"finder-quicklook-card-{theme}.png"));
            view.Overlay(null);
            // A search as you type: the field, its scope bar and the results.
            model.SetView(ViewMode.List);
            view.SearchField.Text = "Trip photos";
            WpfTestThread.Wait(model.SearchAsync("Trip photos"));
            model.Click(1, false, false);
            Settle(view);
            Save(Desktop(view), Path.Combine(output, $"finder-search-{theme}.png"));
        });
    }

    /// <summary>The view as a window on the mock's desktop: 12 corners, a shadow, and the desktop blurred under the glass.</summary>
    private static FrameworkElement Desktop(FinderView view)
    {
        var wallpaper = new LinearGradientBrush(
            Light ? Color.FromRgb(0xCB, 0xB8, 0xFF) : Color.FromRgb(0x3A, 0x2A, 0x6E),
            Light ? Color.FromRgb(0xFF, 0xC4, 0xE1) : Color.FromRgb(0x6B, 0x1F, 0x5A), 35);
        var desk = new Canvas { Width = 1200, Height = 760, Background = wallpaper };
        // Stands in for Windows' acrylic, which only shows on a real desktop: the wallpaper, blurred, under the window.
        var acrylic = new Border { Width = Width, Height = Height, Background = wallpaper, Effect = new BlurEffect { Radius = 60 } };
        var frame = new Grid
        {
            Width = Width,
            Height = Height,
            Clip = new RectangleGeometry(new Rect(0, 0, Width, Height), 12, 12),
            Children = { acrylic },
        };
        if (view.Parent is Panel old)
            old.Children.Remove(view);
        frame.Children.Add(view);
        var shadow = new Border { Width = Width, Height = Height, CornerRadius = new CornerRadius(12), Background = Brushes.Black, Effect = new DropShadowEffect { BlurRadius = 60, ShadowDepth = 24, Opacity = Light ? 0.2 : 0.45 } };
        Canvas.SetLeft(shadow, 70); Canvas.SetTop(shadow, 60);
        Canvas.SetLeft(frame, 70); Canvas.SetTop(frame, 60);
        desk.Children.Add(shadow);
        desk.Children.Add(frame);
        for (int pass = 0; pass < 2; pass++)
        {
            desk.Measure(new Size(1200, 760));
            desk.Arrange(new Rect(0, 0, 1200, 760));
            desk.UpdateLayout();
            view.Body?.RevealFocus(); // a list moved to a new parent lays out again from its top
        }
        return desk;
    }

    private static void Save(FrameworkElement element, string path)
    {
        var bitmap = new RenderTargetBitmap((int)element.Width * 2, (int)element.Height * 2, 192, 192, PixelFormats.Pbgra32);
        bitmap.Render(element);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(path);
        encoder.Save(stream);
        if (element is Canvas desk)
            foreach (var frame in desk.Children.OfType<Grid>())
                frame.Children.Clear(); // the view goes back to no parent for the next shot
    }

    // ---- the timings ----

    [Fact]
    public async Task Time_opening_switching_and_scrolling_five_thousand_files()
    {
        string? report = Environment.GetEnvironmentVariable("CHIPPI_FINDER_TIMINGS");
        if (string.IsNullOrWhiteSpace(report)) return;
        string folder = Directory.CreateTempSubdirectory("finder-timings-").FullName;
        var lines = new List<string> { $"Finder timings, {DateTime.Now:yyyy-MM-dd HH:mm}, {Environment.ProcessorCount} CPUs, theme {WpfTestThread.ShotsTheme}" };
        try
        {
            string[] extensions = [".txt", ".jpg", ".pdf", ".docx", ".png", ".zip", ".md", ".xlsx"];
            for (int i = 0; i < 24; i++)
                Directory.CreateDirectory(Path.Combine(folder, $"Folder {i}"));
            for (int i = 24; i < 5000; i++)
                File.WriteAllBytes(Path.Combine(folder, $"File {i}{extensions[i % extensions.Length]}"), []);
            WpfTestThread.Run(() =>
            {
                // The disk and Windows' kinds are real; the pictures are the fixture's, so each run draws the same.
                var fake = Fixture.Services();
                var real = new FinderServices(fake.Places, fake.Thumbnails, new ShellKinds(), fake.Ops)
                { Read = FolderReader.ReadAsync, FreeSpace = WindowsPlaces.FreeSpace, Now = fake.Now };
                var model = new FinderModel(real, () => new FinderSettings(), _ => { });
                var view = View(model);
                Settle(view);

                // Open: read, sort and the first filled frame.
                var clock = Stopwatch.StartNew();
                WpfTestThread.Wait(model.OpenAsync(folder));
                double read = clock.Elapsed.TotalMilliseconds;
                Settle(view);
                Frame(view);
                double open = clock.Elapsed.TotalMilliseconds;
                Assert.Equal(5000, model.Items.Count);
                Assert.True(Pictures(view).Length > 18);
                lines.Add($"open 5,000: read and sorted {read:0} ms, first filled frame {open:0} ms ({Pictures(view).Length} items drawn)");

                // Switches: to a rendered frame each.
                foreach (var mode in new[] { ViewMode.List, ViewMode.Columns, ViewMode.Gallery, ViewMode.Icons })
                {
                    clock.Restart();
                    model.SetView(mode);
                    Settle(view);
                    Frame(view);
                    lines.Add($"switch to {mode}: {clock.Elapsed.TotalMilliseconds:0} ms");
                }

                // Scrolls: 40 DIPs a frame (a fast wheel), layout and a full frame rendered each step.
                foreach (var mode in new[] { ViewMode.Icons, ViewMode.List })
                {
                    model.SetView(mode);
                    Settle(view);
                    var scroller = view.Body!.Scroller!;
                    var layout = new List<double>();
                    var frames = new List<double>();
                    for (int step = 1; step <= 150; step++)
                    {
                        clock.Restart();
                        scroller.ScrollToVerticalOffset(step * 40);
                        view.UpdateLayout();
                        layout.Add(clock.Elapsed.TotalMilliseconds);
                        Frame(view);
                        frames.Add(clock.Elapsed.TotalMilliseconds);
                    }
                    lines.Add($"scroll {mode}, 150 steps of 40: layout mean {layout.Average():0.0} ms, p95 {P95(layout):0.0}, max {layout.Max():0.0}; " +
                        $"with a frame rendered offscreen mean {frames.Average():0.0} ms, p95 {P95(frames):0.0}, max {frames.Max():0.0}, over 16.7 ms: {frames.Count(f => f > 16.7)}");
                }

                // Search as you type: a stand-in index over these 5,000 names (Windows' own index is timed only on a real PC),
                // from each query to its results in a rendered frame.
                var names = model.Items.ToList();
                var searching = new FinderModel(real with { Search = new Fixture.FakeSearch(_ => names) }, () => new FinderSettings { DefaultView = ViewMode.List }, _ => { });
                var results = View(searching);
                WpfTestThread.Wait(searching.OpenAsync(folder));
                Settle(results);
                foreach (var query in new[] { "F", "Fi", "File 1", "File 12", "File 123" })
                {
                    clock.Restart();
                    WpfTestThread.Wait(searching.SearchAsync(query));
                    Settle(results);
                    Frame(results);
                    lines.Add($"search \"{query}\" ({searching.Items.Count:N0} found): {clock.Elapsed.TotalMilliseconds:0} ms");
                }
                searching.Dispose();

                // A new tab: its model, its view and the folder read, to a filled frame.
                using var tabs = new FinderTabs(() => new FinderModel(real, () => new FinderSettings(), _ => { }));
                WpfTestThread.Wait(tabs.Active.OpenAsync(folder));
                clock.Restart();
                var tab = tabs.New();
                WpfTestThread.Wait(tab.ReloadAsync());
                var tabView = View(tab);
                Settle(tabView);
                Frame(tabView);
                lines.Add($"new tab at 5,000: {clock.Elapsed.TotalMilliseconds:0} ms");
            });

            // Windows' own pictures for one screen of files, read on Finder's two threads.
            using var shell = new FinderThumbnails();
            var screen = Directory.EnumerateFiles(folder).Take(60).Select(FinderItem.Of).ToList();
            var watch = Stopwatch.StartNew();
            await Task.WhenAll(screen.Select(item => shell.GetAsync(item, 128, CancellationToken.None))).WaitAsync(TimeSpan.FromSeconds(60));
            lines.Add($"Windows pictures for 60 files at 128 px: {watch.Elapsed.TotalMilliseconds:0} ms");
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
        File.WriteAllLines(report, lines);
    }

    private static void Frame(FrameworkElement view)
    {
        var bitmap = new RenderTargetBitmap((int)Width, (int)Height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(view);
    }

    private static double P95(List<double> values)
    {
        var sorted = values.Order().ToList();
        return sorted[(int)Math.Ceiling(sorted.Count * 0.95) - 1];
    }
}
