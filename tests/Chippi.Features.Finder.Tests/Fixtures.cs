// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Chippi.Core.Clipboard;
using Chippi.Features.Finder.Engine;
using Chippi.Features.Finder.Shell;

namespace Chippi.Features.Finder.Tests;

/// <summary>A made-up PC for Finder: its places, a Downloads of thousands of items, pictures and kinds. Nothing real is read.</summary>
internal static class Fixture
{
    public const string Home = @"C:\Users\Travis", Downloads = @"C:\Users\Travis\Downloads", Documents = @"C:\Users\Travis\Documents";

    public static readonly DateTime Now = new(2026, 12, 3, 14, 0, 0);

    private static readonly string[] Stems = ["Golden hour", "Q4 report", "Wallpaper", "Budget 2027", "notes", "Demo", "Setup", "Brand kit", "Lease", "IMG", "Invoice", "Screenshot", "Trip photos", "Draft"];
    private static readonly string[] Extensions = [".jpg", ".pdf", ".png", ".xlsx", ".md", ".mp4", ".exe", ".zip", ".docx", ".heic", ".pdf", ".png", ".jpg", ".docx"];

    /// <summary><paramref name="count"/> items: 24 folders first, then files of a dozen kinds, newest first.</summary>
    public static List<FinderItem> Items(string folder, int count)
    {
        var items = new List<FinderItem>(count);
        string[] folders = ["Projects", "Screenshots", "Installers", "Old stuff", "Receipts", "Music exports", "Fonts", "Drivers"];
        for (int i = 0; i < Math.Min(24, count); i++)
        {
            string name = i < folders.Length ? folders[i] : $"Folder {i - folders.Length + 1}";
            items.Add(new(Path.Combine(folder, name), name, true, 0, Now.AddHours(-i * 7), FileAttributes.Directory));
        }
        for (int i = items.Count; i < count; i++)
        {
            int kind = i % Stems.Length;
            string name = i < 40 ? Stems[kind] + Extensions[kind] : $"{Stems[kind]} {i}{Extensions[kind]}";
            items.Add(new(Path.Combine(folder, name), name, false, 1000L * (i * 7919 % 50000 + 12), Now.AddMinutes(-i * 13), FileAttributes.Normal));
        }
        return items;
    }

    public static FinderServices Services(Func<string, IReadOnlyList<FinderItem>>? listing = null, FakeOps? ops = null, IClipboardHub? clipboard = null)
    {
        listing ??= folder => folder switch
        {
            Downloads => Items(Downloads, 5000),
            Home => [.. new[] { "Desktop", "Documents", "Downloads", "Music", "Pictures", "Videos" }.Select(n => new FinderItem(Path.Combine(Home, n), n, true, 0, Now, FileAttributes.Directory))],
            _ => Items(folder, 14),
        };
        return new(new Places(), new Pictures(), new Kinds(), ops ?? new FakeOps())
        {
            Read = (folder, _, _) => Task.FromResult(new FolderListing(folder, listing(folder))),
            FreeSpace = _ => 412L << 30,
            Now = () => Now,
            Clipboard = clipboard,
            Cut = clipboard is null ? null : new CutBoard(clipboard),
            Search = new FakeSearch(listing),
        };
    }

    /// <summary>
    /// Windows Search over the fixture folders: a folder search finds names in that folder's listing, This PC in
    /// Downloads and Documents. A held search waits for <see cref="Release"/>.
    /// </summary>
    public sealed class FakeSearch(Func<string, IReadOnlyList<FinderItem>> listing) : IFinderSearch
    {
        private TaskCompletionSource? _hold;

        public List<(string Text, string? Folder)> Asked { get; } = [];

        public string? Error { get; set; }

        public void Hold() => _hold = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void Release() => _hold?.TrySetResult();

        public async Task<SearchResult> SearchAsync(string text, string? folder, CancellationToken cancel)
        {
            Asked.Add((text, folder));
            if (_hold is { } hold)
                await hold.Task.WaitAsync(cancel);
            if (Error is { } error)
                return new SearchResult([], error);
            var places = folder is null ? new[] { Downloads, Documents } : new[] { folder };
            return new SearchResult([.. places.SelectMany(listing).Where(i => i.Name.Contains(text, StringComparison.OrdinalIgnoreCase)).Take(WindowsSearch.Most)]);
        }
    }

    public sealed class Places : IPlaces
    {
        public string? Folder(SidebarKind kind) => kind switch
        {
            SidebarKind.Recents => Home + @"\Recent",
            SidebarKind.Home => Home,
            SidebarKind.Desktop => Home + @"\Desktop",
            SidebarKind.Documents => Documents,
            SidebarKind.Downloads => Downloads,
            SidebarKind.Pictures => Home + @"\Pictures",
            SidebarKind.Music => Home + @"\Music",
            SidebarKind.Videos => Home + @"\Videos",
            SidebarKind.OneDrive => Home + @"\OneDrive",
            _ => null,
        };

        public IReadOnlyList<DriveSummary> Drives() =>
        [
            new(@"C:\", "Windows (C:)", false, 412L << 30),
            new(@"D:\", "Games (D:)", false, 1200L << 30),
            new(@"E:\", "USB Drive (E:)", true, 28L << 30),
        ];
    }

    public sealed class Kinds : IKinds
    {
        public string Of(FinderItem item) => item.IsFolder ? "Folder" : item.Extension switch
        {
            ".jpg" or ".heic" => "JPEG image",
            ".png" => "PNG image",
            ".pdf" => "PDF document",
            ".xlsx" => "Excel workbook",
            ".docx" => "Word document",
            ".md" => "Markdown",
            ".mp4" => "MP4 video",
            ".exe" => "Application",
            ".zip" => "Compressed folder",
            _ => "File",
        };
    }

    /// <summary>
    /// Pictures as Windows would give them: the mock's gradients for photos and videos, ready at once (as a scroll back to
    /// items already seen); nothing for the rest, which draw their glyph.
    /// </summary>
    public sealed class Pictures : IThumbnails
    {
        private static readonly (Color From, Color Mid, Color To)[] Gradients =
        [
            (Color.FromRgb(0xFF, 0xB3, 0x6B), Color.FromRgb(0xE0, 0x51, 0x7B), Color.FromRgb(0x3B, 0x2A, 0x6E)),
            (Color.FromRgb(0x4C, 0xC2, 0xFF), Color.FromRgb(0x3A, 0x80, 0xD8), Color.FromRgb(0x2A, 0x3F, 0xB0)),
            (Color.FromRgb(0x8F, 0xD1, 0x6F), Color.FromRgb(0x5A, 0xA6, 0x5C), Color.FromRgb(0x2B, 0x7A, 0x4B)),
            (Color.FromRgb(0x3A, 0x3A, 0x48), Color.FromRgb(0x26, 0x26, 0x30), Color.FromRgb(0x14, 0x14, 0x18)),
        ];

        private readonly Dictionary<(int, int), ImageSource> _made = [];

        public int Requests { get; private set; }

        public ImageSource? Cached(FinderItem item, int pixels) => Make(item, pixels);

        public Task<ImageSource?> GetAsync(FinderItem item, int pixels, CancellationToken cancel)
        {
            Requests++;
            return Task.FromResult(Make(item, pixels));
        }

        private ImageSource? Make(FinderItem item, int pixels)
        {
            if (item.Extension is not (".jpg" or ".png" or ".heic" or ".mp4"))
                return null;
            int which = item.Extension == ".mp4" ? 3 : Math.Abs(item.Name.GetHashCode(StringComparison.Ordinal)) % 3;
            if (_made.TryGetValue((which, pixels), out var made))
                return made;
            var (from, mid, to) = Gradients[which];
            double w = pixels, h = Math.Round(pixels * 0.72);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var brush = new LinearGradientBrush(new GradientStopCollection { new(from, 0), new(mid, 0.6), new(to, 1) }, new Point(0.2, 0), new Point(0.8, 1));
                dc.DrawRoundedRectangle(brush, null, new Rect(0, 0, w, h), pixels / 16.0, pixels / 16.0);
            }
            var bitmap = new RenderTargetBitmap((int)w, (int)h, 96, 96, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            bitmap.Freeze();
            return _made[(which, pixels)] = bitmap;
        }
    }

    /// <summary>Records each operation and answers as told; nothing touches a disk.</summary>
    public sealed class FakeOps : IFileOps
    {
        public List<string> Calls { get; } = [];

        public FileOpResult Answer { get; set; } = FileOpResult.Done;

        public string? Made { get; set; }

        private Task<FileOpResult> Record(string call)
        {
            Calls.Add(call);
            return Task.FromResult(Answer.Outcome == FileOpOutcome.Done && Made is not null ? Answer with { Made = Made } : Answer);
        }

        public Task<FileOpResult> CopyAsync(IReadOnlyList<string> items, string folder, nint owner) => Record($"copy {string.Join("|", items)} > {folder}");
        /// <summary>Holds each move until set, as the Shell's conflict question would.</summary>
        public TaskCompletionSource? Hold { get; set; }

        public async Task<FileOpResult> MoveAsync(IReadOnlyList<string> items, string folder, nint owner)
        {
            var result = Record($"move {string.Join("|", items)} > {folder}");
            if (Hold is { } hold)
                await hold.Task;
            return await result;
        }
        public Task<FileOpResult> RenameAsync(string item, string name, nint owner) => Record($"rename {item} > {name}");
        public Task<FileOpResult> NewFolderAsync(string folder, nint owner) => Record($"new {folder}");
        public Task<FileOpResult> RecycleAsync(IReadOnlyList<string> items, nint owner) => Record($"recycle {string.Join("|", items)}");
        public Task<FileOpResult> CompressAsync(IReadOnlyList<string> items, nint owner) => Record($"compress {string.Join("|", items)}");
    }

    /// <summary>
    /// A clipboard that's only a variable: the owner's real one is never read or written. Like the hub, it tells its
    /// listeners about copies made elsewhere (<see cref="CopyElsewhere"/>), never about its own writes.
    /// </summary>
    public sealed class FakeClipboard : IClipboardHub
    {
        private readonly List<Action<ClipCopy>> _listeners = [];
        private uint _sequence;

        public ClipContent? Content { get; set; }

        public int Listening => _listeners.Count;

        public IDisposable Listen(Action<ClipCopy> copied, Func<string, bool>? skip = null)
        {
            _listeners.Add(copied);
            return new Lease(() => _listeners.Remove(copied));
        }

        /// <summary>Another Chippi feature (Shelf, Clipboard history) writes: like Finder's own writes, listeners don't hear it.</summary>
        public void WriteFromChippi(ClipContent content)
        {
            Content = content;
            _sequence++;
        }

        /// <summary>Another app (Explorer) copies.</summary>
        public void CopyElsewhere(ClipContent content)
        {
            Content = content;
            foreach (var listener in _listeners.ToList())
                listener(new ClipCopy(++_sequence, DateTimeOffset.Now, content, ClipPrivacy.None));
        }

        public uint Sequence => _sequence;

        public Task<ClipRead> ReadAsync(CancellationToken cancel = default) =>
            Task.FromResult(Content is null || Content.IsEmpty ? new ClipRead(ClipStatus.Empty) { Sequence = _sequence } : new ClipRead(ClipStatus.Ok, Content) { Sequence = _sequence });

        /// <summary>The next guarded writes answer Busy, as when another app holds the clipboard open.</summary>
        public int BusyWrites { get; set; }

        public Task<ClipStatus> WriteIfCurrentAsync(ClipContent content, uint sequence, CancellationToken cancel = default)
        {
            if (BusyWrites > 0)
            {
                BusyWrites--;
                return Task.FromResult(ClipStatus.Busy);
            }
            if (sequence != _sequence)
                return Task.FromResult(ClipStatus.Empty);
            Content = content;
            _sequence++;
            return Task.FromResult(ClipStatus.Ok);
        }

        public Task<ClipStatus> WriteAsync(ClipContent content, CancellationToken cancel = default)
        {
            Content = content;
            _sequence++;
            return Task.FromResult(ClipStatus.Ok);
        }

        public PasteTarget? CaptureTarget() => null;

        public Task<PasteOutcome> PasteAsync(ClipContent content, PasteTarget target, CancellationToken cancel = default) => throw new NotSupportedException();

        public Task<PasteOutcome> PastePlainTextAsync(CancellationToken cancel = default) => throw new NotSupportedException();

        public void Beep() { }

        private sealed class Lease(Action end) : IDisposable { public void Dispose() => end(); }
    }

    /// <summary>One settings section shared by the windows, as the module's is.</summary>
    public sealed class SettingsStore
    {
        public FinderSettings Value { get; set; } = new();

        public int Saves { get; private set; }

        public void Save(FinderSettings settings)
        {
            Value = settings;
            Saves++;
        }
    }

    public static FinderModel Model(SettingsStore? store = null, FinderServices? services = null)
    {
        store ??= new SettingsStore();
        return new FinderModel(services ?? Services(), () => store.Value, store.Save);
    }
}
