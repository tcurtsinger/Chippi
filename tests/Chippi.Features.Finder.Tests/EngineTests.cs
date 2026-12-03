// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Features.Finder.Engine;

namespace Chippi.Features.Finder.Tests;

public sealed class EngineTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("finder-engine-").FullName;

    public void Dispose()
    {
        foreach (var file in Directory.EnumerateFiles(_root, "*", SearchOption.AllDirectories))
            System.IO.File.SetAttributes(file, FileAttributes.Normal);
        Directory.Delete(_root, recursive: true);
    }

    private static FinderItem File(string name, long size = 0, int day = 1) =>
        new($@"C:\f\{name}", name, false, size, new DateTime(2026, 1, day), FileAttributes.Normal);

    private static FinderItem Folder(string name) => new($@"C:\f\{name}", name, true, 0, new DateTime(2026, 1, 1), FileAttributes.Directory);

    private static string Kind(FinderItem item) => item.IsFolder ? "Folder" : item.Extension.TrimStart('.').ToUpperInvariant() + " File";

    [Fact]
    public void Reading_lists_files_and_folders_and_skips_hidden_unless_asked()
    {
        System.IO.File.WriteAllBytes(Path.Combine(_root, "a.txt"), new byte[12]);
        Directory.CreateDirectory(Path.Combine(_root, "sub"));
        string hidden = Path.Combine(_root, "h.txt");
        System.IO.File.WriteAllText(hidden, "x");
        System.IO.File.SetAttributes(hidden, FileAttributes.Hidden);

        var listing = FolderReader.Read(_root, showHidden: false);
        Assert.Null(listing.Error);
        Assert.Equal(["a.txt", "sub"], listing.Items.Select(i => i.Name).Order());
        Assert.Equal(12, listing.Items.Single(i => i.Name == "a.txt").Size);
        Assert.True(listing.Items.Single(i => i.Name == "sub").IsFolder);

        Assert.Contains(FolderReader.Read(_root, showHidden: true).Items, i => i.Name == "h.txt" && i.IsHidden);
    }

    [Fact]
    public void A_missing_folder_reads_as_failed_not_a_throw()
    {
        var listing = FolderReader.Read(Path.Combine(_root, "gone"), showHidden: false);
        Assert.Empty(listing.Items);
        Assert.Equal("Read failed", listing.Error);
    }

    [Fact]
    public void Five_thousand_items_read_and_sort_quickly()
    {
        for (int i = 0; i < 5000; i++)
            System.IO.File.WriteAllBytes(Path.Combine(_root, $"File {i}.txt"), []);
        var clock = System.Diagnostics.Stopwatch.StartNew();
        var listing = FolderReader.Read(_root, showHidden: false);
        var sorted = FinderSort.Sort(listing.Items, SortColumn.Name, true, Kind);
        clock.Stop();
        Assert.Equal(5000, sorted.Count);
        Assert.Equal("File 0.txt", sorted[0].Name);
        Assert.Equal("File 10.txt", sorted[10].Name);
        Assert.True(clock.ElapsedMilliseconds < 2000, $"{clock.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void Folders_come_first_and_names_sort_as_numbers_either_way()
    {
        var items = new[] { File("File 10.txt"), Folder("b"), File("File 2.txt"), Folder("a") };
        Assert.Equal(["a", "b", "File 2.txt", "File 10.txt"], FinderSort.Sort(items, SortColumn.Name, true, Kind).Select(i => i.Name));
        Assert.Equal(["b", "a", "File 10.txt", "File 2.txt"], FinderSort.Sort(items, SortColumn.Name, false, Kind).Select(i => i.Name));
    }

    [Fact]
    public void Columns_sort_with_name_breaking_ties()
    {
        var items = new[] { File("c.png", 5, 3), File("a.txt", 5, 1), File("b.png", 9, 2) };
        Assert.Equal(["a.txt", "c.png", "b.png"], FinderSort.Sort(items, SortColumn.Size, true, Kind).Select(i => i.Name));
        Assert.Equal(["a.txt", "b.png", "c.png"], FinderSort.Sort(items, SortColumn.Modified, true, Kind).Select(i => i.Name));
        Assert.Equal(["b.png", "c.png", "a.txt"], FinderSort.Sort(items, SortColumn.Kind, true, Kind).Select(i => i.Name));
    }

    [Fact]
    public void Shortcuts_show_without_their_extension()
    {
        Assert.Equal("Report", File("Report.lnk").DisplayName);
        Assert.Equal("x.lnk", Folder("x.lnk").DisplayName);
        Assert.Equal(".png", File("A.PNG").Extension);
    }

    [Fact]
    public void History_goes_back_and_forward_and_a_new_folder_drops_forward()
    {
        var history = new FinderHistory();
        history.Go("a");
        history.Go("b");
        history.Go("B"); // the same folder
        history.Go("c");
        Assert.Equal("b", history.Back());
        Assert.Equal("a", history.Back());
        Assert.False(history.CanGoBack);
        Assert.Null(history.Back());
        Assert.Equal("b", history.Forward());
        history.Go("d");
        Assert.False(history.CanGoForward);
        Assert.Equal("b", history.Back());
    }

    [Fact]
    public void The_status_line_counts_and_shows_space()
    {
        Assert.Equal("1 item", FinderFormat.Status(1, 0, null));
        Assert.StartsWith("14 items, ", FinderFormat.Status(14, 0, 412L << 30));
        Assert.EndsWith(" available", FinderFormat.Status(14, 0, 412L << 30));
        Assert.StartsWith("2 of 14 selected", FinderFormat.Status(14, 2, null));
        Assert.Equal("412 GB", FinderFormat.Size(412L << 30));
    }

    [Fact]
    public void Dates_say_today_and_yesterday()
    {
        var now = new DateTime(2026, 12, 3, 15, 0, 0);
        Assert.StartsWith("Today at ", FinderFormat.Date(now.AddHours(-2), now));
        Assert.StartsWith("Yesterday at ", FinderFormat.Date(now.AddDays(-1), now));
        Assert.StartsWith("1 Nov 2026 at ", FinderFormat.Date(new DateTime(2026, 11, 1, 9, 0, 0), now));
    }

    private sealed class Places(bool oneDrive) : IPlaces
    {
        public string? Folder(SidebarKind kind) => kind switch
        {
            SidebarKind.Home => @"C:\Users\me",
            SidebarKind.Downloads => @"C:\Users\me\Downloads",
            SidebarKind.OneDrive when oneDrive => @"C:\Users\me\OneDrive",
            _ => null,
        };

        public IReadOnlyList<DriveSummary> Drives() =>
            [new(@"C:\", "Local Disk (C:)", false, 100), new(@"E:\", "USB Drive (E:)", true, 5)];
    }

    [Fact]
    public void The_sidebar_lists_favorites_onedrive_and_locations()
    {
        var rows = Sidebar.Build(new Places(oneDrive: true), [@"X:\code"]);
        Assert.Equal(["Home", "Downloads", "code", "OneDrive", "Local Disk (C:)", "USB Drive (E:)", "Network"], rows.Select(r => r.Name));
        Assert.True(rows.Single(r => r.Name == "code").CanRemove);
        Assert.True(rows.Single(r => r.Path == @"E:\").CanEject);
        Assert.False(rows.Single(r => r.Path == @"C:\").CanEject);
        Assert.True(rows.Last().OpensInExplorer);
        Assert.DoesNotContain(Sidebar.Build(new Places(oneDrive: false), []), r => r.Kind == SidebarKind.OneDrive);
    }

    [Fact]
    public void Added_folders_go_in_once_and_come_out()
    {
        var rows = Sidebar.Build(new Places(oneDrive: false), []);
        IReadOnlyList<string> added = Sidebar.Add([], @"X:\code", rows);
        Assert.Equal([@"X:\code"], added);
        Assert.Same(added, Sidebar.Add(added, @"C:\Users\me\Downloads\", rows)); // already a favorite
        rows = Sidebar.Build(new Places(oneDrive: false), added);
        Assert.Same(added, Sidebar.Add(added, @"x:\CODE", rows));
        Assert.Empty(Sidebar.Remove(added, @"X:\code\"));
    }

    [Fact]
    public void The_lit_row_is_the_folder_else_its_drive()
    {
        var rows = Sidebar.Build(new Places(oneDrive: false), []);
        Assert.Equal("Downloads", Sidebar.Lit(rows, @"C:\Users\me\Downloads\")!.Name);
        Assert.Equal("USB Drive (E:)", Sidebar.Lit(rows, @"E:\photos")!.Name);
        Assert.Null(Sidebar.Lit(rows, @"\\server\share"));
        Assert.Null(Sidebar.Lit(rows, null));
    }

    [Fact]
    public void Settings_remember_each_folders_view_and_cap_them()
    {
        var settings = new FinderSettings().WithView(@"C:\a", FinderView.List).WithView(@"C:\b", FinderView.Gallery).WithView(@"c:\A\", FinderView.Columns);
        Assert.Equal(FinderView.Columns, settings.ViewOf(@"C:\a"));
        Assert.Equal(FinderView.Gallery, settings.ViewOf(@"C:\b"));
        Assert.Equal(FinderView.Columns, settings.ViewOf(@"C:\new")); // the last one chosen
        Assert.Equal(2, settings.Views.Count);
        for (int i = 0; i < FinderSettings.MaxRememberedViews + 10; i++)
            settings = settings.WithView($@"C:\f{i}", FinderView.Icons);
        Assert.Equal(FinderSettings.MaxRememberedViews, settings.Views.Count);
        Assert.Equal(FinderView.Icons, settings.ViewOf(@"C:\b") == FinderView.Icons ? FinderView.Icons : FinderView.List); // dropped: the default
    }

    [Fact]
    public void Broken_settings_are_fixed()
    {
        var broken = new FinderSettings
        {
            Width = double.NaN, Height = 5, SidebarWidth = 900, Left = double.PositiveInfinity,
            DefaultView = (FinderView)42, SortBy = (SortColumn)9, Views = null!, Favorites = ["", @"C:\x"],
        }.Validated();
        Assert.Equal(FinderSettings.DefaultWidth, broken.Width);
        Assert.Equal(320, broken.Height);
        Assert.Equal(FinderSettings.MaxSidebar, broken.SidebarWidth);
        Assert.Null(broken.Left);
        Assert.Equal(FinderView.Icons, broken.DefaultView);
        Assert.Equal(SortColumn.Name, broken.SortBy);
        Assert.Empty(broken.Views);
        Assert.Equal([@"C:\x"], broken.Favorites);
    }
}
