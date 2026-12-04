// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Clipboard;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Shell;

namespace Chippi.Features.Finder;

/// <summary>What a Finder window works with: the PC's places, Windows' pictures, kinds and file operations. Tests pass fakes.</summary>
public sealed record FinderServices(IPlaces Places, IThumbnails Thumbnails, IKinds Kinds, IFileOps Ops)
{
    /// <summary>Reads a folder; the real one reads the disk in one pass.</summary>
    public Func<string, bool, CancellationToken, Task<FolderListing>> Read { get; init; } = FolderReader.ReadAsync;

    public Func<string, long?> FreeSpace { get; init; } = WindowsPlaces.FreeSpace;

    public Func<DateTime> Now { get; init; } = () => DateTime.Now;

    /// <summary>The shell's clipboard: Copy, Cut and Paste of files, Copy as path. None in tests.</summary>
    public IClipboardHub? Clipboard { get; init; }

    /// <summary>Cut, shared by every Finder window over <see cref="Clipboard"/>.</summary>
    public CutBoard? Cut { get; init; }

    /// <summary>Opens a file (or a place Finder doesn't list) with Windows.</summary>
    public Action<string> Launch { get; init; } = _ => { };

    /// <summary>Shows a file selected in File Explorer.</summary>
    public Action<string> ShowInExplorer { get; init; } = _ => { };

    /// <summary>Windows' Open with dialog.</summary>
    public Action<string, nint> OpenWith { get; init; } = (_, _) => { };

    /// <summary>Ejects a removable drive; false when Windows refused.</summary>
    public Func<string, bool> Eject { get; init; } = _ => false;

    /// <summary>A shortcut's target (a Recents entry), or null.</summary>
    public Func<string, string?> ShortcutTarget { get; init; } = _ => null;

    /// <summary>Watches the folder that shows, so changes from anywhere refresh it.</summary>
    public bool Watch { get; init; }

    /// <summary>Search by name: Windows Search's index; tests stand in for it.</summary>
    public IFinderSearch Search { get; init; } = new WindowsSearch();
}

/// <summary>
/// One Finder window's state, without the window: the folder, its sorted items, the selection, the view, history and the
/// sidebar. Every file change goes through <see cref="FinderServices.Ops"/> (the Shell's own operation).
/// </summary>
public sealed class FinderModel : IDisposable
{
    private readonly FinderServices _services;
    private readonly Action<FinderSettings> _save;
    private readonly Func<FinderSettings> _load;
    private readonly SynchronizationContext? _ui = SynchronizationContext.Current;
    private readonly List<FinderItem> _selected = [];
    private CancellationTokenSource? _reading;
    private FileSystemWatcher? _watcher;
    private Timer? _reload;
    private List<FinderItem> _items = [];

    /// <param name="load">The settings as they are now: every window shares one section, so each change starts from it.</param>
    public FinderModel(FinderServices services, Func<FinderSettings> load, Action<FinderSettings> save)
    {
        _services = services;
        _save = save;
        _load = load;
        if (services.Cut is { } cut)
            cut.Changed += OnCut;
        Sidebar = Engine.Sidebar.Build(services.Places, Settings.Favorites);
    }

    public FinderServices Services => _services;

    public FinderSettings Settings => _load().Validated();

    private FinderSettings Change(Func<FinderSettings, FinderSettings> change)
    {
        var next = change(Settings).Validated();
        _save(next);
        return next;
    }

    public FinderHistory History { get; } = new();

    public string? Location => History.Current;

    /// <summary>The folder's name for the title; a drive by its label.</summary>
    public string Title => Location is null ? "Finder"
        : Engine.Sidebar.Lit(Sidebar, Location) is { } row && Engine.Sidebar.Same(row.Path, Location) ? row.Name
        : Engine.Sidebar.DisplayName(Location);

    public IReadOnlyList<SidebarEntry> Sidebar { get; private set; }

    public IReadOnlyList<FinderItem> Items => _items;

    public ViewMode View => Location is null ? Settings.DefaultView : Settings.ViewOf(Location);

    public SortColumn SortBy => Settings.SortBy;

    public bool SortAscending => Settings.SortAscending;

    public string? Error { get; private set; }

    /// <summary>A failed operation's line ("Recycle failed"), shown in the status line until the next change.</summary>
    public string? Notice { get; private set; }

    public long? Free { get; private set; }

    public bool Loading { get; private set; }

    public IReadOnlyList<FinderItem> Selected => _selected;

    /// <summary>The item the keyboard moves from: the last one clicked or moved to.</summary>
    public int Focus { get; private set; } = -1;

    private int _anchor = -1;

    /// <summary>The item being renamed in place, if any.</summary>
    public FinderItem? Renaming { get; private set; }

    /// <summary>The window's handle, for the Shell's progress and questions.</summary>
    public Func<nint> Owner { get; set; } = () => 0;

    /// <summary>The folder, its items, the view or the sort changed.</summary>
    public event Action? Changed;

    public event Action? SelectionChanged;

    public string Status => Notice ?? Error ?? FinderFormat.Status(_items.Count, _selected.Count, Free);

    public string Kind(FinderItem item) => _services.Kinds.Of(item);

    public bool IsSelected(FinderItem item) => _selected.Contains(item);

    public bool IsCut(FinderItem item) => _services.Cut?.Holds(item.Path) == true;

    /// <summary>
    /// Whether Move to Recycle Bin is offered. On since the away-session check on disposable fixtures (2026-12-03,
    /// Shared/away-finder-live/recycle.txt): on a volume with a Recycle Bin the item went there and came back intact; where
    /// the bin couldn't take it, "Recycle failed" with the file kept. A network volume with no bin is still unchecked.
    /// </summary>
    public static bool RecycleOffered => true;

    // ----- Going places -----

    public Task OpenAsync(string folder) => GoAsync(folder, record: true);

    public async Task BackAsync()
    {
        if (History.Back() is { } folder)
            await LoadAsync(folder, select: null);
    }

    public async Task ForwardAsync()
    {
        if (History.Forward() is { } folder)
            await LoadAsync(folder, select: null);
    }

    /// <summary>Up a level: the parent, with the folder it came from selected.</summary>
    public async Task UpAsync()
    {
        if (Location is not { } here || Path.GetDirectoryName(here.TrimEnd('\\')) is not { Length: > 0 } parent)
            return;
        if (!parent.EndsWith('\\') && parent.Length == 2)
            parent += "\\";
        History.Go(parent);
        await LoadAsync(parent, select: here);
    }

    private async Task GoAsync(string folder, bool record)
    {
        if (record)
            History.Go(folder);
        await LoadAsync(folder, select: null);
    }

    public Task ReloadAsync() => Query is { } query ? SearchAsync(query)
        : Location is { } here ? LoadAsync(here, select: null, keep: true) : Task.CompletedTask;

    // ----- Search -----

    private CancellationTokenSource? _searching;

    /// <summary>What's searched for, while the window shows a search's results instead of its folder.</summary>
    public string? Query { get; private set; }

    /// <summary>The search covers This PC; otherwise the folder and below it.</summary>
    public bool SearchesThisPc { get; private set; }

    /// <summary>
    /// Shows the items whose names contain <paramref name="text"/>, in this folder and below or across This PC
    /// (<paramref name="thisPc"/>, else as the last search did), sorted as the folder is. Empty text ends the search.
    /// </summary>
    public async Task SearchAsync(string text, bool? thisPc = null)
    {
        if (string.IsNullOrWhiteSpace(text))
        {
            await EndSearchAsync();
            return;
        }
        if (thisPc is { } scope)
            SearchesThisPc = scope;
        Query = text;
        _reading?.Cancel();
        _searching?.Cancel();
        var cancel = _searching = new CancellationTokenSource();
        Loading = true;
        Changed?.Invoke(); // the scope bar shows at once
        SearchResult result;
        try { result = await _services.Search.SearchAsync(text, SearchesThisPc ? null : Location, cancel.Token); }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested || Query != text)
            return;
        Loading = false;
        Error = result.Error;
        Notice = null;
        Free = null;
        _items = FinderSort.Sort(result.Items, Settings.SortBy, Settings.SortAscending, Kind);
        _selected.Clear();
        Focus = _anchor = -1;
        Renaming = null;
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    /// <summary>Back to the folder the search started in.</summary>
    public async Task EndSearchAsync()
    {
        if (Query is null)
            return;
        Query = null;
        _searching?.Cancel();
        if (Location is { } here)
            await LoadAsync(here, select: null);
        else
            Changed?.Invoke();
    }

    private async Task LoadAsync(string folder, string? select, bool keep = false)
    {
        _reading?.Cancel();
        var cancel = _reading = new CancellationTokenSource();
        if (!keep)
        {
            // Going somewhere ends a search.
            Query = null;
            _searching?.Cancel();
        }
        var kept = keep ? _selected.Select(s => s.Path).ToHashSet(StringComparer.OrdinalIgnoreCase) : null;
        Loading = true;
        FolderListing listing;
        long? free;
        try
        {
            var read = _services.Read(folder, Settings.ShowHidden, cancel.Token);
            var space = Task.Run(() => _services.FreeSpace(folder));
            listing = await read;
            free = await space;
        }
        catch (OperationCanceledException) { return; }
        if (cancel.IsCancellationRequested)
            return;
        Loading = false;
        Error = listing.Error;
        Free = free;
        if (!keep)
            Notice = null;
        _items = FinderSort.Sort(listing.Items, Settings.SortBy, Settings.SortAscending, Kind);
        _selected.Clear();
        Focus = _anchor = -1;
        Renaming = null;
        if (kept is not null)
            _selected.AddRange(_items.Where(i => kept.Contains(i.Path)));
        if (select is not null && _items.FindIndex(i => Engine.Sidebar.Same(i.Path, select)) is int at and >= 0)
        {
            _selected.Add(_items[at]);
            Focus = _anchor = at;
        }
        else if (_selected.Count > 0)
            Focus = _anchor = _items.IndexOf(_selected[^1]);
        if (!keep)
            WatchFolder(folder);
        Changed?.Invoke();
        SelectionChanged?.Invoke();
    }

    /// <summary>Opens an item: a folder here, a shortcut to a folder here, anything else with Windows.</summary>
    public async Task OpenItemAsync(FinderItem item)
    {
        if (item.IsFolder)
        {
            await OpenAsync(item.Path);
            return;
        }
        if (item.Extension == ".lnk" && _services.ShortcutTarget(item.Path) is { } target && Directory.Exists(target))
        {
            await OpenAsync(target);
            return;
        }
        _services.Launch(item.Path);
    }

    /// <summary>A sidebar row: its place, or Explorer for one Finder doesn't list.</summary>
    public async Task OpenPlaceAsync(SidebarEntry row)
    {
        if (row.OpensInExplorer)
            _services.Launch(row.Path);
        else
            await OpenAsync(row.Path);
    }

    // ----- View and sort -----

    public void SetView(ViewMode view)
    {
        if (Location is null || view == View)
            return;
        string here = Location;
        Change(s => s.WithView(here, view));
        Changed?.Invoke();
    }

    /// <summary>A column header: sorts by it, or turns the order around when it's already the one.</summary>
    public void Sort(SortColumn column)
    {
        Change(s => column == s.SortBy
            ? s with { SortAscending = !s.SortAscending }
            : s with { SortBy = column, SortAscending = true });
        _items = FinderSort.Sort(_items, Settings.SortBy, Settings.SortAscending, Kind);
        Focus = _selected.Count > 0 ? _items.IndexOf(_selected[^1]) : -1;
        _anchor = Focus;
        Changed?.Invoke();
    }

    public void SetShowHidden(bool show)
    {
        Change(s => s with { ShowHidden = show });
        _ = ReloadAsync();
    }

    public void SetSidebarWidth(double width)
    {
        Change(s => (s with { SidebarWidth = width }).Validated());
    }

    /// <summary>Saves the window's place and size.</summary>
    public void SetBounds(double left, double top, double width, double height, bool maximized)
    {
        Change(s => (s with { Left = left, Top = top, Width = width, Height = height, Maximized = maximized }).Validated());
    }

    // ----- The sidebar -----

    public bool AddFavorite(string folder)
    {
        if (!Directory.Exists(folder))
            return false;
        var before = Settings.Favorites;
        var favorites = Engine.Sidebar.Add(before, folder, Sidebar);
        if (favorites.Count == before.Count)
            return false;
        SetFavorites(favorites);
        return true;
    }

    public void RemoveFavorite(string folder) => SetFavorites(Engine.Sidebar.Remove(Settings.Favorites, folder));

    private void SetFavorites(IReadOnlyList<string> favorites)
    {
        Change(s => s with { Favorites = favorites });
        RefreshSidebar();
    }

    /// <summary>Reads the drives again: one came or went.</summary>
    public void RefreshSidebar()
    {
        Sidebar = Engine.Sidebar.Build(_services.Places, Settings.Favorites);
        Changed?.Invoke();
    }

    public void Eject(SidebarEntry drive)
    {
        if (!drive.CanEject)
            return;
        if (!_services.Eject(drive.Path))
            Say("Eject failed");
        RefreshSidebar();
    }

    // ----- Selection -----

    /// <summary>A click on the item at <paramref name="index"/>: alone, added or taken out (Ctrl), or a range (Shift).</summary>
    public void Click(int index, bool ctrl, bool shift)
    {
        if (index < 0 || index >= _items.Count)
        {
            if (!ctrl && !shift)
                ClearSelection();
            return;
        }
        var item = _items[index];
        if (shift && _anchor >= 0)
        {
            int from = Math.Min(_anchor, index), to = Math.Max(_anchor, index);
            if (!ctrl)
                _selected.Clear();
            for (int i = from; i <= to; i++)
                if (!_selected.Contains(_items[i]))
                    _selected.Add(_items[i]);
        }
        else if (ctrl)
        {
            if (!_selected.Remove(item))
                _selected.Add(item);
            _anchor = index;
        }
        else
        {
            _selected.Clear();
            _selected.Add(item);
            _anchor = index;
        }
        Focus = index;
        Renaming = null;
        SelectionChanged?.Invoke();
    }

    /// <summary>A right click: keeps a selection that holds the item, else selects it alone.</summary>
    public void Press(int index)
    {
        if (index >= 0 && index < _items.Count && !_selected.Contains(_items[index]))
            Click(index, false, false);
    }

    /// <summary>Moves the focus by <paramref name="delta"/> items (a row of icons is several), selecting it.</summary>
    public void Move(int delta, bool shift)
    {
        if (_items.Count == 0)
            return;
        int to = Focus < 0 ? (delta > 0 ? 0 : _items.Count - 1) : Math.Clamp(Focus + delta, 0, _items.Count - 1);
        if (shift)
        {
            if (_anchor < 0)
                _anchor = Math.Max(0, Focus);
            int anchor = _anchor;
            Click(to, false, true);
            _anchor = anchor;
        }
        else
            Click(to, false, false);
    }

    public void SelectAll()
    {
        _selected.Clear();
        _selected.AddRange(_items);
        SelectionChanged?.Invoke();
    }

    public void ClearSelection()
    {
        if (_selected.Count == 0 && Renaming is null)
            return;
        _selected.Clear();
        Renaming = null;
        SelectionChanged?.Invoke();
    }

    /// <summary>Selects the item at a path (a new folder, a pasted file), if it's listed.</summary>
    public void SelectPath(string path)
    {
        int at = _items.FindIndex(i => string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase));
        if (at >= 0)
            Click(at, false, false);
    }

    // ----- Changing files -----

    public void BeginRename()
    {
        if (_selected.Count != 1)
            return;
        Renaming = _selected[0];
        SelectionChanged?.Invoke();
    }

    public void CancelRename()
    {
        if (Renaming is null)
            return;
        Renaming = null;
        SelectionChanged?.Invoke();
    }

    public async Task RenameAsync(FinderItem item, string name)
    {
        Renaming = null;
        name = name.Trim();
        if (name.Length == 0 || name == item.Name)
        {
            SelectionChanged?.Invoke();
            return;
        }
        var result = await _services.Ops.RenameAsync(item.Path, name, Owner());
        await AfterAsync(result, "Rename failed", Path.Combine(Path.GetDirectoryName(item.Path)!, name));
    }

    public async Task NewFolderAsync()
    {
        if (Location is not { } here)
            return;
        var result = await _services.Ops.NewFolderAsync(here, Owner());
        await AfterAsync(result, "New folder failed", result.Made);
        if (result.Outcome == FileOpOutcome.Done && result.Made is not null)
            BeginRename();
    }

    /// <summary>Moves the selection to the Recycle Bin; never deletes outright.</summary>
    public async Task RecycleAsync()
    {
        if (!RecycleOffered || _selected.Count == 0)
            return;
        var result = await _services.Ops.RecycleAsync([.. _selected.Select(s => s.Path)], Owner());
        await AfterAsync(result, "Recycle failed", null);
    }

    public async Task CompressAsync()
    {
        if (_selected.Count == 0)
            return;
        var result = await _services.Ops.CompressAsync([.. _selected.Select(s => s.Path)], Owner());
        await AfterAsync(result, "Compress failed", result.Made);
    }

    /// <summary>
    /// Items dropped or pasted into <paramref name="folder"/>: moved when <paramref name="move"/>, else copied.
    /// </summary>
    public async Task TransferAsync(IReadOnlyList<string> items, string folder, bool move) => await TransferCoreAsync(items, folder, move);

    private async Task<FileOpResult?> TransferCoreAsync(IReadOnlyList<string> items, string folder, bool move)
    {
        // Never onto itself, and a move to where it already is moves nothing.
        items = [.. items.Where(i => !Engine.Sidebar.Same(i, folder)
            && !(move && Engine.Sidebar.Same(Path.GetDirectoryName(i.TrimEnd('\\')) ?? "", folder)))];
        if (items.Count == 0)
            return null;
        var result = move
            ? await _services.Ops.MoveAsync(items, folder, Owner())
            : await _services.Ops.CopyAsync(items, folder, Owner());
        await AfterAsync(result, move ? "Move failed" : "Copy failed", null);
        return result;
    }

    /// <summary>Whether a drop moves (the same drive) or copies (another drive), as Explorer decides.</summary>
    public static bool DropMoves(IReadOnlyList<string> items, string folder) =>
        items.Count > 0 && string.Equals(Path.GetPathRoot(items[0]), Path.GetPathRoot(folder), StringComparison.OrdinalIgnoreCase);

    public async Task CopyAsync(bool cut)
    {
        if (_selected.Count == 0 || _services.Cut is not { } board)
            return;
        var paths = _selected.Select(s => s.Path).ToList();
        var status = cut ? await board.CutAsync(paths) : await board.CopyAsync(paths);
        if (status != ClipStatus.Ok)
            Say(cut ? "Cut failed" : "Copy failed");
        SelectionChanged?.Invoke();
    }

    public async Task CopyPathAsync()
    {
        if (_selected.Count == 0 || _services.Clipboard is not { } clipboard)
            return;
        string text = string.Join(Environment.NewLine, _selected.Select(s => $"\"{s.Path}\""));
        if (await clipboard.WriteAsync(ClipContent.FromText(text)) != ClipStatus.Ok)
            Say("Copy failed");
    }

    /// <summary>
    /// Pastes files from the clipboard here: moved when the clipboard says they were cut ("Preferred DropEffect" is move,
    /// from Finder's Cut or Explorer's), else copied.
    /// </summary>
    public async Task PasteAsync()
    {
        if (Location is not { } here || _services.Clipboard is not { } clipboard)
            return;
        var read = await clipboard.ReadAsync();
        if (read.Content is not { Files: { Count: > 0 } files } content)
            return;
        if (content.Cut && _services.Cut is { } used && used.UsedUp(read.Sequence))
        {
            await used.MovedAsync(read.Sequence); // its files moved already: only try the clear again
            return;
        }
        var result = await TransferCoreAsync(files, here, content.Cut);
        if (content.Cut && result?.Outcome == FileOpOutcome.Done && _services.Cut is { } board)
            await board.MovedAsync(read.Sequence);
    }

    private async Task AfterAsync(FileOpResult result, string failed, string? select)
    {
        if (result.Outcome == FileOpOutcome.Failed)
            Say(failed);
        else
            Notice = null;
        await ReloadAsync();
        if (result.Outcome == FileOpOutcome.Done && select is not null)
            SelectPath(select);
    }

    private void Say(string notice)
    {
        Notice = notice;
        Changed?.Invoke();
    }

    // ----- Watching -----

    private void WatchFolder(string folder)
    {
        _watcher?.Dispose();
        _watcher = null;
        if (!_services.Watch || !Directory.Exists(folder))
            return;
        try
        {
            _watcher = new FileSystemWatcher(folder)
            {
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
                IncludeSubdirectories = false,
            };
            _watcher.Created += OnDisk;
            _watcher.Deleted += OnDisk;
            _watcher.Renamed += OnDisk;
            _watcher.Changed += OnDisk;
            _watcher.EnableRaisingEvents = true;
        }
        catch (Exception ex) when (ex is IOException or ArgumentException or UnauthorizedAccessException)
        {
            _watcher = null;
        }
    }

    // A burst of changes (a copy of 500 files) reloads once, a quarter second after the last.
    private void OnDisk(object sender, FileSystemEventArgs e)
    {
        _reload?.Dispose();
        _reload = new Timer(_ =>
        {
            if (_ui is null)
                return;
            _ui.Post(_ => { if (Renaming is null) _ = ReloadAsync(); }, null);
        }, null, 250, Timeout.Infinite);
    }

    // The cut can end on the clipboard's thread (a copy in another app): the items undim on this one.
    private void OnCut()
    {
        if (_ui is null)
            SelectionChanged?.Invoke();
        else
            _ui.Post(_ => SelectionChanged?.Invoke(), null);
    }

    public void Dispose()
    {
        if (_services.Cut is { } cut)
            cut.Changed -= OnCut;
        _reading?.Cancel();
        _searching?.Cancel();
        _watcher?.Dispose();
        _reload?.Dispose();
    }
}
