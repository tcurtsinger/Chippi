// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using Chippi.Features.Finder.Shell;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Features.Finder.Tests;

/// <summary>
/// Open folders in Finder over folder classes in memory and a journal in a temp folder: nothing touches the real
/// registry.
/// </summary>
public sealed class FolderTests : IDisposable
{
    private const string Command = "\"C:\\Chippi\\Chippi.exe\" --finder \"%1\"";
    private readonly string _temp = Directory.CreateTempSubdirectory("chippi-finder-folders-").FullName;

    public void Dispose()
    {
        try { Directory.Delete(_temp, recursive: true); } catch (IOException) { }
    }

    private string JournalPath => Path.Combine(_temp, "folder-verbs.json");

    [Fact]
    public void Taking_saves_the_originals_first_and_giving_back_restores_them()
    {
        var keys = new MemoryFolderKeys();
        keys.SetDefault(@"Drive\shell", "find");
        var journal = new FolderJournal(JournalPath);
        var takeover = new FolderTakeover(keys, journal, Command);
        Assert.True(takeover.TakeOver());
        Assert.Equal(FolderTakeover.Verb, keys.Default(@"Directory\shell"));
        Assert.Equal(FolderTakeover.Verb, keys.Default(@"Drive\shell"));
        Assert.Equal(Command, keys.Commands[@"Directory\shell\ChippiFinder"]);
        Assert.Equal(new Dictionary<string, string?> { [@"Directory\shell"] = null, [@"Drive\shell"] = "find" }, journal.Read());

        Assert.True(takeover.TakeOver()); // again (a restart after a crash): the originals stay the user's
        Assert.Equal("find", journal.Read()![@"Drive\shell"]);

        takeover.GiveBack();
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Equal("find", keys.Default(@"Drive\shell"));
        Assert.Empty(keys.Commands);
        Assert.False(journal.Exists);
    }

    [Fact]
    public void A_default_the_user_changed_since_is_kept()
    {
        var keys = new MemoryFolderKeys();
        var takeover = new FolderTakeover(keys, new FolderJournal(JournalPath), Command);
        takeover.TakeOver();
        keys.SetDefault(@"Directory\shell", "opus");
        takeover.GiveBack();
        Assert.Equal("opus", keys.Default(@"Directory\shell"));
        Assert.Empty(keys.Commands);
    }

    [Fact]
    public void Nothing_changes_without_a_journal()
    {
        File.WriteAllText(Path.Combine(_temp, "blocked"), "");
        var keys = new MemoryFolderKeys();
        var takeover = new FolderTakeover(keys, new FolderJournal(Path.Combine(_temp, "blocked", "folder-verbs.json")), Command);
        Assert.False(takeover.TakeOver());
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Empty(keys.Commands);
    }

    [Fact]
    public void Giving_back_with_no_journal_still_removes_the_verb()
    {
        var keys = new MemoryFolderKeys();
        keys.SetVerb(@"Directory\shell\ChippiFinder", "Open in Finder", Command);
        keys.SetDefault(@"Directory\shell", FolderTakeover.Verb);
        new FolderTakeover(keys, new FolderJournal(JournalPath), Command).GiveBack();
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Empty(keys.Commands);
    }

    [Fact]
    public void The_command_opens_the_folder_with_the_finder_verb() =>
        Assert.Equal("\"C:\\Chippi\\Chippi.exe\" --finder \"%1\"", FolderTakeover.CommandFor(@"C:\Chippi\Chippi.exe"));

    // ---- the module ----

    private sealed class Ui : IModuleUi
    {
        public IIslandTile AddIslandTile(IslandTileSpec spec) => new IslandTileContribution(FinderModule.Id, spec);
        public void SetSettingsPage(Func<string?, object> createView) { }
        public void AddCommands(Func<IReadOnlyList<ChippiCommand>> commands) { }
    }

    private sealed class Settings : IModuleSettings
    {
        public object? Stored;
        public T Get<T>() where T : class, new() => Stored as T ?? new();
        public void Save<T>(T value) where T : class => Stored = value;
    }

    private sealed class Island : IIslandPublisher
    {
        public void Publish(IslandActivity activity) { }
        public void Clear(string key) { }
        public void ReportSuccess(string? message = null) { }
    }

    private (FinderModule Module, MemoryFolderKeys Keys, ModuleContext Context) Start(bool on, Func<bool> shellOn)
    {
        var keys = new MemoryFolderKeys();
        var module = new FinderModule(folderKeys: () => keys) { ShellOn = shellOn };
        var context = new ModuleContext(FinderModule.Id, new Settings { Stored = new FinderSettings { OpensFolders = on } }, NullLogger.Instance, new Island(), new Ui())
        {
            DataDirectory = _temp,
        };
        Assert.True(module.StartAsync(context, default).IsCompletedSuccessfully);
        return (module, keys, context);
    }

    [Fact]
    public void The_switch_holds_the_folders_only_while_the_shell_is_on_and_quitting_gives_them_back()
    {
        bool shell = true;
        var (module, keys, _) = Start(on: true, () => shell);
        Assert.True(module.HoldsFolders);
        Assert.Equal(FolderTakeover.Verb, keys.Default(@"Directory\shell"));
        Assert.Contains("--finder \"%1\"", keys.Commands[@"Directory\shell\ChippiFinder"]);

        shell = false;
        module.ShellChanged();
        Assert.False(module.HoldsFolders);
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.False(File.Exists(JournalPath));

        shell = true;
        module.ShellChanged();
        Assert.True(module.HoldsFolders);
        Assert.True(File.Exists(JournalPath));
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Empty(keys.Commands);
        Assert.False(File.Exists(JournalPath));
    }

    [Fact]
    public void Turning_the_switch_off_gives_the_folders_back_and_saves_it()
    {
        var (module, keys, context) = Start(on: false, () => true);
        Assert.False(module.HoldsFolders);
        Assert.Empty(keys.Commands);
        int changes = 0;
        module.Changed += () => changes++;
        Assert.Null(module.SetOpensFolders(true));
        Assert.True(module.HoldsFolders);
        Assert.True(context.Settings.Get<FinderSettings>().OpensFolders);
        Assert.Null(module.SetOpensFolders(false));
        Assert.False(module.HoldsFolders);
        Assert.Empty(keys.Commands);
        Assert.Equal(2, changes);
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
    }

    [Fact]
    public void A_start_after_a_crash_with_the_switch_off_gives_the_folders_back()
    {
        var keys = new MemoryFolderKeys();
        new FolderTakeover(keys, new FolderJournal(JournalPath), Command).TakeOver(); // the crashed run
        var module = new FinderModule(folderKeys: () => keys) { ShellOn = () => true };
        var context = new ModuleContext(FinderModule.Id, new Settings(), NullLogger.Instance, new Island(), new Ui()) { DataDirectory = _temp };
        Assert.True(module.StartAsync(context, default).IsCompletedSuccessfully);
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Empty(keys.Commands);
        Assert.False(File.Exists(JournalPath));
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
    }

    [Fact]
    public void The_Finder_shortcut_is_listed_unset()
    {
        var (module, _, context) = Start(on: false, () => true);
        var entry = Assert.Single(context.Shortcuts.List, s => s.Owner == FinderModule.Id);
        Assert.Equal(FinderModule.ShortcutName, entry.Name);
        Assert.Null(entry.Shortcut);
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
        Assert.DoesNotContain(context.Shortcuts.List, s => s.Owner == FinderModule.Id);
    }
}
