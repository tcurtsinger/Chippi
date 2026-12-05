// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Calculation;
using Chippi.Core.Modules;

namespace Chippi.Features.CommandBar.Search;

/// <summary>
/// What the field's text finds, in the order the rows show it (docs/phase-5.5/command-bar.md, What it finds): values and
/// answers first, then matches, the ones you pick most for the same letters higher, then names that start with what you
/// typed, then by kind (Chippi, apps, windows, Settings, files, clipboard, emoji); the web row always last. Hidden results
/// and the kinds switched off never show.
/// </summary>
/// <summary>One heading of Spotlight's results and its rows.</summary>
public sealed record ResultGroup(string Title, IReadOnlyList<Result> Rows);

internal sealed class CommandSearch(
    IPc pc,
    Func<IReadOnlyList<ChippiCommand>> commands,
    Func<string, IReadOnlyList<ChippiCommand>> searchCommands,
    Func<CommandBarSettings> settings,
    Uses uses,
    Func<string, Task> copy)
{
    /// <summary>Whole rows only, never scrolling: 8 at most.</summary>
    public const int Rows = 8;

    private IReadOnlyList<StartApp>? _appsFrom;
    private List<Candidate> _apps = [];
    private static readonly Lazy<List<Candidate>> Fixed = new(() =>
    [
        .. SettingsPages.All.Select(p => new Candidate(new Result("settings:" + p.Uri, ResultKind.Settings, p.Name, "Windows Settings", () => Task.CompletedTask) { Words = p.Words, Icon = "Settings" })),
        .. EmojiList.All.Select(e => new Candidate(new Result("emoji:" + e.Text, ResultKind.Emoji, e.Name, "Emoji", () => Task.CompletedTask) { Words = e.Words, Emoji = e.Text })),
    ]);

    /// <summary>
    /// The rows for <paramref name="text"/>, given the windows open when the page did and the files Windows Search has
    /// found for this text so far.
    /// </summary>
    public IReadOnlyList<Result> Find(string text, IReadOnlyList<OpenWindow> windows, IReadOnlyList<FoundFile> files)
    {
        text = text.Trim();
        if (text.Length == 0)
            return MostUsed(windows);
        var (first, matches, web) = Rank(text, windows, files, null);
        var rows = first.Take(web is not null ? Rows - 1 : Rows).ToList();
        rows.AddRange(matches.Take((web is not null ? Rows - 1 : Rows) - rows.Count));
        if (web is not null)
            rows.Add(web);
        return Live(rows);
    }

    /// <summary>
    /// Spotlight's results (docs: Shared/spotlight-launchpad-brief.md): the same ranking as <see cref="Find"/>, under small
    /// headings, <see cref="Rows"/> at most in each. The best is the Top hit (a value or an answer first); the other
    /// headings follow in the order their best row ranks; the web row is last. <paramref name="only"/> is a mode's kinds
    /// (no Top hit and no web row then); Apps lists every match, for its grid.
    /// </summary>
    public IReadOnlyList<ResultGroup> Groups(string text, IReadOnlyList<OpenWindow> windows, IReadOnlyList<FoundFile> files, IReadOnlySet<ResultSwitch>? only = null)
    {
        text = text.Trim();
        bool apps = only is { Count: 1 } && only.Contains(ResultSwitch.Apps);
        if (text.Length == 0)
            return apps ? AllApps() : Empty(windows, only);
        var (first, matches, web) = Rank(text, windows, files, only);
        var groups = new List<ResultGroup>();
        if (apps)
        {
            if (matches.Count > 0)
                groups.Add(new ResultGroup("Applications", Live([.. matches])));
            return groups;
        }
        var top = only is null ? (first.Count > 0 ? first.Take(Rows).ToList() : matches.Take(1).ToList()) : [];
        if (top.Count > 0)
            groups.Add(new ResultGroup("Top hit", Live(top)));
        var rest = only is null ? first.Skip(top.Count).Concat(matches) : first.Concat(matches);
        foreach (var group in rest.Where(r => !top.Contains(r)).GroupBy(r => Heading(r.Kind)))
            groups.Add(new ResultGroup(group.Key, Live([.. group.Take(Rows)])));
        if (web is not null)
            groups.Add(new ResultGroup("Web", Live([web])));
        return groups;
    }

    /// <summary>A kind's heading in Spotlight.</summary>
    internal static string Heading(ResultKind kind) => kind switch
    {
        ResultKind.App => "Apps",
        ResultKind.Window => "Windows",
        ResultKind.Settings => "Settings",
        ResultKind.File => "Files",
        ResultKind.Clipboard => "Clipboard",
        ResultKind.Emoji => "Emoji",
        ResultKind.Answer => "Math",
        ResultKind.Web => "Web",
        _ => "Chippi",
    };

    /// <summary>Every app, A to Z: the Apps mode with nothing typed.</summary>
    private IReadOnlyList<ResultGroup> AllApps()
    {
        var now = settings();
        var hidden = now.Hidden.Select(h => h.Key).ToHashSet(StringComparer.Ordinal);
        if (now.Off.Contains(ResultSwitch.Apps))
            return [];
        var apps = Apps().Select(a => a.Result).Where(r => !hidden.Contains(r.Key))
            .OrderBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase).DistinctBy(r => r.Key).ToList();
        return apps.Count == 0 ? [] : [new ResultGroup("Applications", Live(apps))];
    }

    /// <summary>Values and answers, the ranked matches (no duplicates) and the web row, for the text.</summary>
    private (List<Result> First, List<Result> Matches, Result? Web) Rank(string text, IReadOnlyList<OpenWindow> windows, IReadOnlyList<FoundFile> files, IReadOnlySet<ResultSwitch>? only)
    {
        var now = settings();
        var hidden = now.Hidden.Select(h => h.Key).ToHashSet(StringComparer.Ordinal);
        bool On(ResultSwitch kind) => !now.Off.Contains(kind) && (only is null || only.Contains(kind));
        string query = text.ToLowerInvariant();
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        var first = new List<Result>();
        var matches = new List<(Result Result, int Picks, int Tier)>();
        void Add(Result result, int tier)
        {
            if (tier >= 0 && On(result.Switch) && !hidden.Contains(result.Key))
                matches.Add((result, uses.For(text, result.Key), tier));
        }

        // Values typed in come first, then a sum or a conversion.
        if (On(ResultSwitch.Chippi) || On(ResultSwitch.Clipboard))
        {
            foreach (var command in searchCommands(text))
            {
                var result = From(command);
                if (result.Kind == ResultKind.Value)
                {
                    if (On(ResultSwitch.Chippi))
                        first.Add(result);
                }
                else
                    Add(result, Tier(new Candidate(result), query, words) is 0 ? 0 : 1); // the feature matched it already
            }
        }
        if (On(ResultSwitch.Math) && Calculator.Solve(text) is { } answer)
            first.Add(new Result("answer", ResultKind.Answer, answer.Name, answer.Detail, () => copy(answer.Copy)) { Icon = "Equal", Preview = answer.Name });

        if (On(ResultSwitch.Chippi))
            foreach (var command in commands())
            {
                var candidate = new Candidate(From(command));
                Add(candidate.Result, Tier(candidate, query, words));
            }
        if (On(ResultSwitch.Apps))
            foreach (var app in Apps())
                Add(app.Result, Tier(app, query, words));
        if (On(ResultSwitch.Windows))
            foreach (var window in windows)
            {
                var candidate = new Candidate(Window(window));
                Add(candidate.Result, Tier(candidate, query, words));
            }
        foreach (var candidate in Fixed.Value)
        {
            if (On(candidate.Result.Switch))
                Add(candidate.Result, Tier(candidate, query, words));
        }
        if (On(ResultSwitch.Files))
            foreach (var file in files)
            {
                var result = File(file);
                Add(result, Tier(new Candidate(result), query, words) is 0 ? 0 : 1); // Windows Search matched it already
            }

        // Files, copies and emoji are the long tail: after Chippi, apps, windows and Settings, even when their names start
        // with the text (Travis's live check, 2026-11-02: seven chrome… files hid Chrome and its windows).
        var ordered = matches
            .OrderByDescending(m => m.Picks)
            .ThenBy(m => m.Result.Kind >= ResultKind.File ? 1 : 0)
            .ThenBy(m => m.Tier)
            .ThenBy(m => m.Result.Kind)
            .ThenBy(m => m.Result.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(m => m.Result)
            .DistinctBy(r => r.Key)
            .ToList();
        return (first, ordered, On(ResultSwitch.Web) ? Web(text, now.WebSearch) : null);
    }

    /// <summary>The empty field: your most used, then Chippi's pages to fill the rows.</summary>
    public IReadOnlyList<Result> MostUsed(IReadOnlyList<OpenWindow> windows)
    {
        var (used, pages) = Usual(windows, null);
        return Live([.. used, .. pages]);
    }

    /// <summary>Spotlight's empty field: Most used, then Chippi's pages, each under its heading.</summary>
    private IReadOnlyList<ResultGroup> Empty(IReadOnlyList<OpenWindow> windows, IReadOnlySet<ResultSwitch>? only)
    {
        var (used, pages) = Usual(windows, only);
        var groups = new List<ResultGroup>();
        if (used.Count > 0)
            groups.Add(new ResultGroup("Most used", Live(used)));
        if (pages.Count > 0)
            groups.Add(new ResultGroup("Chippi", Live(pages)));
        return groups;
    }

    private (List<Result> Used, List<Result> Pages) Usual(IReadOnlyList<OpenWindow> windows, IReadOnlySet<ResultSwitch>? only)
    {
        var now = settings();
        var hidden = now.Hidden.Select(h => h.Key).ToHashSet(StringComparer.Ordinal);
        bool Shows(Result r) => !now.Off.Contains(r.Switch) && (only is null || only.Contains(r.Switch)) && !hidden.Contains(r.Key);
        var chippi = commands().Select(From).Where(r => r.Kind == ResultKind.Chippi).ToList();
        var known = new Dictionary<string, Result>(StringComparer.Ordinal);
        foreach (var result in chippi
            .Concat(Apps().Select(a => a.Result))
            .Concat(windows.Select(Window))
            .Concat(Fixed.Value.Select(c => c.Result)))
            known.TryAdd(result.Key, result);
        var used = new List<Result>();
        foreach (var key in uses.MostUsed())
        {
            if (used.Count == Rows)
                break;
            var result = known.GetValueOrDefault(key) ?? FileFromKey(key);
            if (result is not null && Shows(result))
                used.Add(result);
        }
        var pages = new List<Result>();
        foreach (var page in chippi.Where(r => r.Opens))
        {
            if (used.Count + pages.Count == Rows)
                break;
            if (Shows(page) && !used.Exists(r => r.Key == page.Key))
                pages.Add(page);
        }
        return (used, pages);
    }

    /// <summary>Each row's Run as called: the pick counts for the letters typed.</summary>
    public void Picked(string text, Result result) => uses.Picked(text, result.Key);

    // The fixed lists' rows run nothing until here, where the PC is at hand.
    private IReadOnlyList<Result> Live(List<Result> rows)
    {
        // A bare parent name is useful until two equally named files share it. Keep their identity visible.
        var details = rows.Where(r => r.Kind == ResultKind.File)
            .GroupBy(r => r.Name + "\0" + r.Detail, StringComparer.CurrentCultureIgnoreCase)
            .Where(group => group.Count() > 1)
            .SelectMany(group => group.Select(r => (r.Key, Detail: FileDetail(r, group))))
            .ToDictionary(r => r.Key, r => r.Detail, StringComparer.Ordinal);
        return [.. rows.Select(r => r.Kind switch
        {
            ResultKind.Settings => r with { Run = Open(r.Key["settings:".Length..]) },
            ResultKind.Emoji => r with { Run = () => copy(r.Emoji!) },
            ResultKind.File when details.TryGetValue(r.Key, out string? detail) => r with { Detail = detail },
            _ => r,
        })];
    }

    private static string FileDetail(Result file, IEnumerable<Result> peers)
    {
        static string Parent(Result row) => row.FullPath is { } path
            ? Path.GetDirectoryName(path.TrimEnd('\\', '/')) ?? row.Detail : row.Detail;
        string parent = Parent(file);
        string[] parts = parent.Split(['\\', '/'], StringSplitOptions.RemoveEmptyEntries);
        string[] otherParents = [.. peers.Where(r => r.Key != file.Key).Select(Parent)];
        for (int count = 2; count <= parts.Length; count++)
        {
            string detail = string.Join("\\", parts[^count..]);
            if (otherParents.All(other => !other.Equals(detail, StringComparison.OrdinalIgnoreCase)
                && !other.EndsWith("\\" + detail, StringComparison.OrdinalIgnoreCase)))
                return detail;
        }
        return parent;
    }

    private List<Candidate> Apps()
    {
        var apps = pc.Apps;
        if (!ReferenceEquals(apps, _appsFrom))
        {
            _apps = [.. apps.Select(a => new Candidate(new Result("app:" + a.ParsingName, ResultKind.App, a.Name, "App", Open(@"shell:AppsFolder\" + a.ParsingName)) { App = a.ParsingName }))];
            _appsFrom = apps;
        }
        return _apps;
    }

    private Func<Task> Open(string target) => () =>
    {
        pc.Open(target);
        return Task.CompletedTask;
    };

    private static Result From(ChippiCommand command) => new("chippi:" + command.Key, command.Kind switch
    {
        ChippiCommandKind.Value => ResultKind.Value,
        ChippiCommandKind.Paste => ResultKind.Clipboard,
        _ => ResultKind.Chippi,
    }, command.Name, command.Detail, command.Run)
    {
        Words = command.Words,
        Icon = command.Kind == ChippiCommandKind.Paste ? "Clipboard" : command.Icon,
        Level = command.Level,
        Opens = command.Kind == ChippiCommandKind.Page,
        Inserts = command.Kind == ChippiCommandKind.Insert,
        Launches = command.Kind == ChippiCommandKind.Launch,
        VerbText = command.Verb,
        NeedsAdmin = command.NeedsAdmin,
        IconPath = command.IconPath,
        Preview = command.Preview,
    };

    private Result Window(OpenWindow window) =>
        new($"window:{window.App}|{window.Title}", ResultKind.Window, window.Title, window.App, () =>
        {
            pc.Switch(window.Handle);
            return Task.CompletedTask;
        })
        { Words = window.App, Window = window };

    private Result File(FoundFile file) =>
        new("file:" + file.Path, ResultKind.File, file.Name, file.Folder, Open(file.Path))
        { Icon = file.IsFolder ? "Folder" : "File", FullPath = file.Path };

    /// <summary>A file from your most used, while it's still there.</summary>
    private Result? FileFromKey(string key)
    {
        if (!key.StartsWith("file:", StringComparison.Ordinal))
            return null;
        string path = key["file:".Length..];
        bool isFolder = Directory.Exists(path);
        if (!isFolder && !System.IO.File.Exists(path))
            return null;
        var folder = Path.GetFileName(Path.GetDirectoryName(path.TrimEnd('\\'))) ?? "";
        return File(new FoundFile(path, Path.GetFileName(path.TrimEnd('\\')), folder, isFolder));
    }

    private Result Web(string text, WebEngine engine)
    {
        string url = engine.SearchUrl(text);
        return new Result("web", ResultKind.Web, $"Search the web for “{text}”", engine switch
        {
            WebEngine.Bing => "Bing",
            WebEngine.DuckDuckGo => "DuckDuckGo",
            _ => "Google",
        }, Open(url)) { Icon = "Globe" };
    }

    /// <summary>
    /// 0 when the name starts with the text, or its initials do ("vsc" for Visual Studio Code); 1 when every word typed
    /// starts a word of the name or its other words, or sits inside the name; -1 for no match.
    /// </summary>
    internal static int Tier(Candidate candidate, string query, string[] words)
    {
        if (candidate.Name.StartsWith(query, StringComparison.Ordinal))
            return 0;
        if (words.Length == 1 && query.Length >= 2 && candidate.Initials.StartsWith(query, StringComparison.Ordinal))
            return 0;
        foreach (var word in words)
        {
            if (!candidate.Words.Any(w => w.StartsWith(word, StringComparison.Ordinal))
                && !(word.Length >= 3 && candidate.Name.Contains(word, StringComparison.Ordinal)))
                return -1;
        }
        return 1;
    }

    /// <summary>A result with its name and words lowered and split once, for matching as you type.</summary>
    internal sealed class Candidate
    {
        private static readonly char[] Breaks = [' ', '-', '_', '.', '&', '(', ')', ',', ':', '/', '\\', '|', '·'];

        public Candidate(Result result)
        {
            Result = result;
            Name = result.Name.ToLowerInvariant();
            Words = [.. (Name + " " + result.Words.ToLowerInvariant()).Split(Breaks, StringSplitOptions.RemoveEmptyEntries)];
            Initials = new string([.. Name.Split(Breaks, StringSplitOptions.RemoveEmptyEntries).Select(w => w[0])]);
        }

        public Result Result { get; }

        public string Name { get; }

        public string[] Words { get; }

        public string Initials { get; }
    }
}
