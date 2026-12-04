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
using Chippi.UI.Controls;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>Dock v2 part 2 without a window: stacks on fixture folders, show desktop's hit test, minimized slots.</summary>
public sealed class DockPart2Tests
{
    // ----- Stacks -----

    [Fact]
    public void Downloads_is_the_stack_until_the_user_changes_them()
    {
        var stacks = DockStacks.Of(new MacDesktopSettings(), @"C:\Users\Me\Downloads");
        Assert.Equal(@"C:\Users\Me\Downloads", Assert.Single(stacks).Folder);
        Assert.Empty(DockStacks.Of(new MacDesktopSettings { Stacks = [] }, @"C:\Users\Me\Downloads"));
    }

    [Fact]
    public void Stacks_are_added_once_removed_and_changed_by_folder_however_written()
    {
        IReadOnlyList<DockStack> stacks = [new(@"C:\Users\Me\Downloads")];
        stacks = DockStacks.Add(stacks, @"C:\Work\Shots\");
        stacks = DockStacks.Add(stacks, @"c:\work\shots");
        Assert.Equal(2, stacks.Count);
        Assert.Equal(@"C:\Work\Shots", stacks[1].Folder);
        stacks = DockStacks.Change(stacks, @"C:\WORK\SHOTS", s => s with { Sort = StackSort.Kind, View = StackView.List });
        Assert.Equal((StackSort.Kind, StackView.List), (stacks[1].Sort, stacks[1].View));
        Assert.Equal(StackSort.DateAdded, stacks[0].Sort);
        Assert.Equal(DockStacks.Key(@"C:\Work\Shots"), DockStacks.Key(@"c:\work\shots\"));
        stacks = DockStacks.Remove(stacks, @"c:\work\shots\");
        Assert.Equal(@"C:\Users\Me\Downloads", Assert.Single(stacks).Folder);
        Assert.Equal("Shots", DockStacks.Name(@"C:\Work\Shots\"));
    }

    [Fact]
    public void A_stack_reads_its_folder_newest_first_without_hidden_or_arriving_files()
    {
        string root = Directory.CreateTempSubdirectory("chippi-stack-").FullName;
        try
        {
            var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 15; i++)
                Make(root, $"file{i:00}.{(i % 3 == 0 ? "pdf" : "png")}", start.AddMinutes(i));
            Make(root, "arriving.zip.crdownload", start.AddDays(1));
            Make(root, "partial.partial", start.AddDays(1));
            var hidden = Make(root, "hidden.txt", start.AddDays(1));
            File.SetAttributes(hidden, FileAttributes.Hidden);
            var folder = Directory.CreateDirectory(Path.Combine(root, "Zeta folder"));
            Directory.SetCreationTimeUtc(folder.FullName, start.AddMinutes(-5));
            Directory.SetLastWriteTimeUtc(folder.FullName, start.AddMinutes(-5));

            var newest = DockStacks.Read(root, StackSort.DateAdded);
            Assert.Equal(DockStacks.Shown, newest.Count);
            Assert.Equal("file14.png", newest[0].Name);
            Assert.Equal("file03.pdf", newest[^1].Name);
            Assert.DoesNotContain(newest, e => e.Name.Contains("arriving") || e.Name.Contains("partial") || e.Name == "hidden.txt");

            var byName = DockStacks.Read(root, StackSort.Name, 100);
            Assert.Equal(16, byName.Count);
            Assert.Equal("file00.pdf", byName[0].Name);
            Assert.Equal("Zeta folder", byName[^1].Name);

            var byKind = DockStacks.Read(root, StackSort.Kind, 100);
            Assert.True(byKind[0].IsFolder);
            Assert.Equal(".pdf", byKind[1].Extension);
            Assert.Equal(".png", byKind[^1].Extension);

            Assert.Empty(DockStacks.Read(Path.Combine(root, "gone"), StackSort.DateAdded));
            Assert.Equal(15 + 3 + 1, Directory.EnumerateFileSystemEntries(root).Count()); // reading changed nothing
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public void Sorting_reorders_the_newest_twelve_and_never_swaps_in_older_files()
    {
        string root = Directory.CreateTempSubdirectory("chippi-stack-").FullName;
        try
        {
            var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            Make(root, "A-oldest.txt", start); // the 13th: older than every other
            for (int i = 0; i < 12; i++)
                Make(root, $"Z{i:00}.{(i % 2 == 0 ? "pdf" : "png")}", start.AddHours(1 + i));
            var newest = DockStacks.Read(root, StackSort.DateAdded).Select(e => e.Name).ToHashSet();
            Assert.DoesNotContain("A-oldest.txt", newest);
            foreach (var sort in new[] { StackSort.Name, StackSort.Kind })
            {
                var shown = DockStacks.Read(root, sort);
                Assert.Equal(newest, shown.Select(e => e.Name).ToHashSet());
                Assert.Equal(DockStacks.Sort(shown, sort).Select(e => e.Name), shown.Select(e => e.Name));
            }
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    /// <summary>With CHIPPI_ISLAND_SHOTS: a press's work on a 5,000-item folder, reading it included, in dock-stacks.txt.</summary>
    [Fact]
    public void Time_reading_a_large_stack()
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        if (string.IsNullOrWhiteSpace(output))
            return;
        Directory.CreateDirectory(output);
        string root = Directory.CreateTempSubdirectory("chippi-stack-large-").FullName;
        try
        {
            var start = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < 5000; i++)
                Make(root, $"file{i:0000}.{(i % 4) switch { 0 => "pdf", 1 => "png", 2 => "zip", _ => "txt" }}", start.AddSeconds(i));
            var lines = new List<string>();
            foreach (var sort in Enum.GetValues<StackSort>())
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                var entries = DockStacks.Read(root, sort);
                double read = watch.Elapsed.TotalMilliseconds;
                double card = 0;
                IconStyleTests.OnSta(() =>
                {
                    var built = System.Diagnostics.Stopwatch.StartNew();
                    var view = new StackCard(new DockStack(root, sort), entries, PreviewPalette.For(false), "Open in Finder", (_, _) => null);
                    view.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                    view.Arrange(new Rect(view.DesiredSize));
                    card = built.Elapsed.TotalMilliseconds;
                });
                lines.Add($"5,000 items, {sort}: read {read:0.0} ms (off the UI thread), card {card:0.0} ms, total {read + card:0.0} ms");
            }
            File.AppendAllLines(Path.Combine(output, "dock-stacks.txt"), lines);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    [Fact]
    public async Task A_stack_dismissed_while_its_folder_is_read_lets_go_at_once_and_never_opens()
    {
        var request = new StackRequest();
        var read = new TaskCompletionSource<int>();
        int shown = 0;
        bool held = true;
        var opening = request.RunAsync(() => read.Task, _ => { shown++; return true; }, () => held = false);
        Assert.True(request.Pending);
        request.Dismiss(); // Esc, another app, a press elsewhere
        Assert.False(held); // let go now, not when the slow folder answers
        read.SetResult(12); // the slow folder answers late
        Assert.False(await opening);
        Assert.Equal(0, shown);
    }

    [Fact]
    public async Task A_newer_stack_replaces_one_still_reading_and_stays_dismissable_after_it_ends()
    {
        var request = new StackRequest();
        var slow = new TaskCompletionSource<string>();
        var fast = new TaskCompletionSource<string>();
        var shown = new List<string>();
        bool aHeld = true, bHeld = true;
        var a = request.RunAsync(() => slow.Task, s => { shown.Add(s); return true; }, () => aHeld = false);
        var b = request.RunAsync(() => fast.Task, s => { shown.Add(s); return true; }, () => bHeld = false);
        Assert.False(aHeld); // A's hold and watch ended as B began
        Assert.True(bHeld);
        slow.SetResult("Downloads"); // A answers late
        Assert.False(await a);
        Assert.True(bHeld); // A's late end leaves B's hold and watch alone
        Assert.True(request.Pending);
        request.Dismiss(); // B can still be dismissed
        Assert.False(bHeld);
        fast.SetResult("Shots");
        Assert.False(await b);
        Assert.Empty(shown);
    }

    [Fact]
    public async Task A_stack_read_in_time_shows_then_cleans_up_once()
    {
        var request = new StackRequest();
        int cleanups = 0;
        bool heldWhileShown = false;
        Assert.True(await request.RunAsync(() => Task.FromResult(1), _ => { heldWhileShown = cleanups == 0; return true; }, () => cleanups++));
        request.Dismiss();
        Assert.Equal(1, cleanups);
        Assert.True(heldWhileShown);
    }

    [Fact]
    public void Only_folders_dropped_on_the_right_side_become_stacks()
    {
        IReadOnlyList<DockStack> stacks = [new(@"C:\Downloads")];
        bool IsFolder(string p) => !p.EndsWith(".txt", StringComparison.Ordinal);
        Assert.Null(DockStacks.Addable([@"C:\Work", @"C:\notes.txt"], stacks, IsFolder));
        Assert.Null(DockStacks.Addable([], stacks, IsFolder));
        Assert.Equal([@"C:\Work"], DockStacks.Addable([@"C:\Work", @"c:\downloads\", @"C:\work"], stacks, IsFolder));
    }

    [Fact]
    public void A_press_counts_as_a_drag_only_past_windows_drag_distance()
    {
        Assert.False(StackCard.Dragged(new Point(10, 10), new Point(11, 11)));
        Assert.True(StackCard.Dragged(new Point(10, 10), new Point(10, 10 + SystemParameters.MinimumVerticalDragDistance)));
    }

    // ----- Show desktop -----

    [Fact]
    public void Show_desktop_takes_the_ends_outside_the_resting_icons_even_under_a_grown_one()
    {
        // Icons rest from 100 to 900 along the dock.
        Assert.True(DockLayout.ShowsDesktop(97, 100, 900, onIcon: true, magnified: true)); // a grown Start icon drawn over the end
        Assert.True(DockLayout.ShowsDesktop(903, 100, 900, onIcon: true, magnified: true));
        Assert.True(DockLayout.ShowsDesktop(97, 100, 900, onIcon: false, magnified: false));
        Assert.True(DockLayout.ShowsDesktop(300, 100, 900, onIcon: false, magnified: false)); // a gap between icons at rest
        Assert.False(DockLayout.ShowsDesktop(300, 100, 900, onIcon: false, magnified: true)); // just missed a grown icon
        Assert.False(DockLayout.ShowsDesktop(300, 100, 900, onIcon: true, magnified: false));
    }

    [Fact]
    public void An_end_press_let_go_off_the_dock_or_lost_never_finishes_on_a_later_press()
    {
        var press = new DockLayout.EndPress();
        press.Press();
        Assert.False(press.Release(atEnd: false)); // dragged off the dock and let go there
        Assert.False(press.Held);
        Assert.False(press.Release(atEnd: true)); // the next icon's release doesn't show the desktop

        press.Press();
        press.Cancel(); // another window took the mouse
        Assert.False(press.Release(atEnd: true));

        press.Press();
        Assert.True(press.Release(atEnd: true)); // pressed and let go on the end
        Assert.False(press.Held);
    }

    [Fact]
    public void A_release_dragged_off_the_dock_is_off_it_on_every_edge()
    {
        // A left dock's shelf: 64 wide, 400 tall, from y 300.
        var left = new Rect(8, 300, 64, 400);
        Assert.True(DockLayout.OnDock(new Point(40, 290), left, DockEdge.Left)); // its top end, a little past the shelf
        Assert.False(DockLayout.OnDock(new Point(600, 290), left, DockEdge.Left)); // dragged level into another app
        Assert.False(DockLayout.OnDock(new Point(40, 250), left, DockEdge.Left)); // well past the end
        var right = new Rect(1848, 300, 64, 400);
        Assert.False(DockLayout.OnDock(new Point(1200, 290), right, DockEdge.Right));
        // A bottom dock's shelf: dragged up off it at the end's x.
        var bottom = new Rect(800, 1000, 360, 64);
        Assert.True(DockLayout.OnDock(new Point(790, 1030), bottom, DockEdge.Bottom));
        Assert.False(DockLayout.OnDock(new Point(790, 700), bottom, DockEdge.Bottom));
        Assert.False(DockLayout.OnDock(new Point(400, 1030), bottom, DockEdge.Bottom));
    }

    // ----- Minimized windows -----

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(800, 1200)]
    [InlineData(0, 0)]
    public void A_minimized_windows_picture_fits_its_slot_clear_of_the_app_icon(double width, double height)
    {
        var picture = DockLayout.SlotPicture(width, height);
        var slot = new Rect(0, 0, DockLayout.Icon, DockLayout.Icon);
        Assert.True(slot.Contains(picture), $"{picture}");
        Assert.False(picture.IntersectsWith(DockLayout.SlotBadgeRect) && Rect.Intersect(picture, DockLayout.SlotBadgeRect) is { Width: > 0, Height: > 0 }, $"{picture}");
        if (width > 0)
            Assert.Equal(width / height, picture.Width / picture.Height, 3);
    }

    private static ListedWindow Window(nint handle, bool minimized) => new(handle, 1, "App", "Title " + handle, @"C:\App.exe", minimized, 0);

    [Fact]
    public void Minimized_slots_go_oldest_first_and_leave_once_restored()
    {
        var since = new Dictionary<nint, long>();
        DockApp App(params ListedWindow[] windows) => new(@"C:\APP.EXE", @"C:\App.exe", @"C:\App.exe", "App", false, windows);
        var first = DockApps.Minimized([App(Window(5, true), Window(6, false))], since, 1);
        Assert.Equal([5], first.Select(m => (int)m.Window.Handle));
        var second = DockApps.Minimized([App(Window(5, true), Window(3, true))], since, 2);
        Assert.Equal([5, 3], second.Select(m => (int)m.Window.Handle)); // 3 minimized later: right of 5
        var third = DockApps.Minimized([App(Window(5, false), Window(3, true))], since, 3);
        Assert.Equal([3], third.Select(m => (int)m.Window.Handle));
        Assert.False(since.ContainsKey(5));
    }

    // ----- Settings -----

    [Fact]
    public void Part_two_settings_default_validate_and_survive_a_save()
    {
        var fresh = new MacDesktopSettings();
        Assert.Equal(DockMinimize.AppIcon, fresh.MinimizeInto);
        Assert.True(fresh.ShowDesktop);
        Assert.Null(fresh.Stacks);
        Assert.Throws<ArgumentException>(() => (fresh with { Stacks = [new DockStack(" ")] }).Validate());
        var options = new JsonSerializerOptions { PropertyNamingPolicy = JsonNamingPolicy.CamelCase, Converters = { new JsonStringEnumConverter(JsonNamingPolicy.CamelCase) } };
        var settings = fresh with { MinimizeInto = DockMinimize.Dock, ShowDesktop = false, Stacks = [new(@"C:\Downloads"), new(@"C:\Shots", StackSort.Name, StackView.Fan)] };
        var back = JsonSerializer.Deserialize<MacDesktopSettings>(JsonSerializer.Serialize(settings, options), options)!;
        back.Validate();
        Assert.Equal(settings, back);
        Assert.NotEqual(settings, back with { Stacks = null });
    }

    // ----- Shots -----

    /// <summary>
    /// With CHIPPI_ISLAND_SHOTS: a stack of 12 fixture files as a grid, a fan and a list, dark and light, with Windows' own
    /// pictures of the files (read from a temp folder), and the time to build and lay out each card.
    /// </summary>
    [Fact]
    public void Render_stacks()
    {
        string? output = Environment.GetEnvironmentVariable("CHIPPI_ISLAND_SHOTS");
        if (string.IsNullOrWhiteSpace(output))
            return;
        Directory.CreateDirectory(output);
        string root = Directory.CreateTempSubdirectory("chippi-stack-shot-").FullName;
        try
        {
            string[] names = ["Invoice-1182.pdf", "chippi-0.1.24.zip", "Screenshot 12-03.png", "Setup.msi", "Brief v3.docx", "clip.mp4", "notch-dark.png", "export.csv", "notes.txt", "Lease.pdf", "IMG_2041.jpg", "tool.exe"];
            var start = new DateTime(2026, 12, 3, 9, 0, 0, DateTimeKind.Utc);
            for (int i = 0; i < names.Length; i++)
                Make(root, names[i], start.AddMinutes(-i * 37));
            var entries = DockStacks.Read(root, StackSort.DateAdded);
            var timings = new List<string>();
            IconStyleTests.OnSta(() =>
            {
                var pictures = entries.ToDictionary(e => e.Path, e => (ImageSource?)ShellPictures.Read(e.Path, 96, iconOnly: false));
                var page = new WrapPanel { Background = new SolidColorBrush(Color.FromRgb(0x50, 0x3A, 0x8C)), Width = 1300 };
                foreach (bool light in new[] { false, true })
                    foreach (var view in Enum.GetValues<StackView>())
                    {
                        var watch = System.Diagnostics.Stopwatch.StartNew();
                        var card = new StackCard(new DockStack(root, StackSort.DateAdded, view) , entries, PreviewPalette.For(light), "Open in Finder", (e, _) => pictures[e.Path]);
                        card.Margin = new Thickness(24);
                        card.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                        card.Arrange(new Rect(card.DesiredSize));
                        timings.Add($"{view} {(light ? "light" : "dark")}: build and lay out 12 in {watch.Elapsed.TotalMilliseconds:0.0} ms");
                        page.Children.Add(card);
                    }
                page.Measure(new Size(1300, double.PositiveInfinity));
                page.Arrange(new Rect(page.DesiredSize));
                page.UpdateLayout();
                const int zoom = 2;
                var bitmap = new RenderTargetBitmap((int)Math.Ceiling(page.ActualWidth * zoom), (int)Math.Ceiling(page.ActualHeight * zoom), 96 * zoom, 96 * zoom, PixelFormats.Pbgra32);
                bitmap.Render(page);
                var encoder = new PngBitmapEncoder();
                encoder.Frames.Add(BitmapFrame.Create(bitmap));
                using var file = File.Create(Path.Combine(output, "dock-stacks.png"));
                encoder.Save(file);
            });
            File.WriteAllLines(Path.Combine(output, "dock-stacks.txt"), timings);
        }
        finally { Directory.Delete(root, recursive: true); }
    }

    private static string Make(string folder, string name, DateTime at)
    {
        string path = Path.Combine(folder, name);
        File.WriteAllBytes(path, [1, 2, 3]);
        File.SetCreationTimeUtc(path, at);
        File.SetLastWriteTimeUtc(path, at);
        return path;
    }
}
