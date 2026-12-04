// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Island;
using Chippi.Core.Modules;
using System.Runtime.InteropServices;
using Chippi.Core.SystemIntegration;
using Chippi.Features.Finder.Shell;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Features.Finder.Tests;

/// <summary>
/// Open folders in Finder over folder classes in memory and a journal in a temp folder: nothing touches the real
/// registry.
/// </summary>
public sealed class FolderTests : IDisposable
{
    private const string Exe = @"C:\Chippi\Chippi.exe";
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
        var takeover = new FolderTakeover(keys, journal, Exe);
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
        var takeover = new FolderTakeover(keys, new FolderJournal(JournalPath), Exe);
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
        var takeover = new FolderTakeover(keys, new FolderJournal(Path.Combine(_temp, "blocked", "folder-verbs.json")), Exe);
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
        new FolderTakeover(keys, new FolderJournal(JournalPath), Exe).GiveBack();
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Empty(keys.Commands);
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint CommandLineToArgvW(string line, out int count);

    [DllImport("kernel32.dll")]
    private static extern nint LocalFree(nint memory);

    /// <summary>A command line split as Windows hands it to a program (and .NET reads its arguments).</summary>
    private static string[] Argv(string line)
    {
        nint argv = CommandLineToArgvW(line, out int count);
        Assert.NotEqual(0, argv);
        try { return [.. Enumerable.Range(0, count).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * nint.Size))!)]; }
        finally { LocalFree(argv); }
    }

    [Theory]
    [InlineData(@"Drive\shell", @"C:\")]
    [InlineData(@"Drive\shell", @"E:\")]
    [InlineData(@"Directory\shell", @"C:\Users\me\My Folder")]
    [InlineData(@"Directory\shell", @"D:\Games and stuff\Saves")]
    public void The_expanded_command_hands_Finder_the_path(string shell, string path)
    {
        string line = FolderTakeover.CommandFor(@"C:\Program Files\Chippi\Chippi.exe", shell).Replace("%1", path);
        Assert.Equal([@"C:\Program Files\Chippi\Chippi.exe", "--finder", path], Argv(line));
    }

    [Fact]
    public void A_quoted_drive_root_would_arrive_with_a_quote() =>
        // Why the drive's %1 goes unquoted, and why Finder still reads C:" as the root.
        Assert.Equal("C:\"", Argv("\"C:\\Chippi.exe\" --finder \"C:\\\"")[2]);

    // ---- reading the journal ----

    [Theory]
    [InlineData("{not json")]
    [InlineData("{\"Directory\\\\shell\": null}")]
    [InlineData("null")]
    public void An_unreadable_journal_is_kept_and_nothing_changes(string text)
    {
        var keys = new MemoryFolderKeys();
        var takeover = new FolderTakeover(keys, new FolderJournal(JournalPath), Exe);
        keys.SetDefault(@"Drive\shell", "find");
        Assert.True(takeover.TakeOver());
        File.WriteAllText(JournalPath, text);
        Assert.Throws<IOException>(takeover.GiveBack);
        Assert.Equal(FolderTakeover.Verb, keys.Default(@"Directory\shell"));
        Assert.Equal(FolderTakeover.Verb, keys.Default(@"Drive\shell"));
        Assert.Equal(2, keys.Commands.Count);
        Assert.Equal(text, File.ReadAllText(JournalPath));
    }

    /// <summary>Folder classes that count every write.</summary>
    private sealed class CountingKeys(MemoryFolderKeys inner) : IFolderKeys
    {
        public int Writes { get; private set; }
        public string? Default(string key) => inner.Default(key);
        public void SetDefault(string key, string? value) { Writes++; inner.SetDefault(key, value); }
        public void SetVerb(string key, string name, string command) { Writes++; inner.SetVerb(key, name, command); }
        public void DeleteTree(string key) { Writes++; inner.DeleteTree(key); }
    }

    [Fact]
    public void Turning_on_over_an_unreadable_journal_writes_nothing()
    {
        var memory = new MemoryFolderKeys();
        memory.SetDefault(@"Directory\shell", "opus");
        memory.SetDefault(@"Drive\shell", "find");
        var keys = new CountingKeys(memory);
        File.WriteAllText(JournalPath, "{not json");
        var module = new FinderModule(folderKeys: () => keys) { ShellOn = () => true };
        var context = new ModuleContext(FinderModule.Id, new Settings(), NullLogger.Instance, new Island(), new Ui()) { DataDirectory = _temp };
        Assert.True(module.StartAsync(context, default).IsCompletedSuccessfully);
        Assert.Equal("Change failed", module.SetOpensFolders(true));
        Assert.Equal(0, keys.Writes);
        Assert.Equal("opus", memory.Default(@"Directory\shell"));
        Assert.Equal("find", memory.Default(@"Drive\shell"));
        Assert.Equal("{not json", File.ReadAllText(JournalPath));
        Assert.False(module.OpensFolders);
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
        Assert.Equal(0, keys.Writes);
    }

    [Fact]
    public void A_journal_Windows_wont_open_counts_as_there_and_nothing_changes()
    {
        // Held open with no sharing, as an access error or another program would: neither absent nor readable.
        var memory = new MemoryFolderKeys();
        var keys = new CountingKeys(memory);
        var takeover = new FolderTakeover(keys, new FolderJournal(JournalPath), Exe);
        Assert.True(takeover.TakeOver());
        int writes = keys.Writes;
        string saved = File.ReadAllText(JournalPath);
        using (new FileStream(JournalPath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.True(takeover.Pending);
            Assert.Throws<IOException>(takeover.GiveBack);
            Assert.False(new FolderTakeover(keys, new FolderJournal(JournalPath), Exe).TakeOver());
            Assert.Equal(writes, keys.Writes);
        }
        Assert.Equal(FolderTakeover.Verb, memory.Default(@"Directory\shell"));
        Assert.Equal(saved, File.ReadAllText(JournalPath));
    }

    // ---- a take that fails halfway ----

    /// <summary>Folder classes that refuse to write one shell key, as a locked or denied key does.</summary>
    private sealed class RefusingKeys(MemoryFolderKeys inner, string refused) : IFolderKeys
    {
        public string? Default(string key) => inner.Default(key);

        public void SetDefault(string key, string? value)
        {
            if (key.StartsWith(refused, StringComparison.OrdinalIgnoreCase) && value == FolderTakeover.Verb)
                throw new UnauthorizedAccessException("refused");
            inner.SetDefault(key, value);
        }

        public void SetVerb(string key, string name, string command) => inner.SetVerb(key, name, command);

        public void DeleteTree(string key) => inner.DeleteTree(key);
    }

    [Fact]
    public void A_take_that_fails_on_the_second_class_puts_the_first_back()
    {
        var memory = new MemoryFolderKeys();
        memory.SetDefault(@"Directory\shell", "opus");
        memory.SetDefault(@"Drive\shell", "find");
        var takeover = new FolderTakeover(new RefusingKeys(memory, "Drive"), new FolderJournal(JournalPath), Exe);
        Assert.False(takeover.TakeOver());
        Assert.Equal("opus", memory.Default(@"Directory\shell"));
        Assert.Equal("find", memory.Default(@"Drive\shell"));
        Assert.Empty(memory.Commands);
        Assert.False(File.Exists(JournalPath));
    }

    // ---- who may change the real classes ----

    [Fact]
    public void Only_the_real_profiles_Chippi_exe_may_restore_the_real_classes()
    {
        Assert.True(FolderTakeover.MayChangeReal(null, @"C:\Users\me\AppData\Local\ChippiApp\current\Chippi.exe"));
        Assert.False(FolderTakeover.MayChangeReal("review", @"C:\Users\me\AppData\Local\ChippiApp\current\Chippi.exe"));
        Assert.False(FolderTakeover.MayChangeReal(null, @"C:\Program Files\dotnet\dotnet.exe"));
        Assert.False(FolderTakeover.MayChangeReal(null, @"C:\work\testhost.exe"));
        Assert.False(FolderTakeover.MayChangeReal(null, null));
        Assert.False(FolderTakeover.MayChangeReal(null, Environment.ProcessPath)); // this test host
    }

    [Fact]
    public void A_dev_profile_given_only_on_the_command_line_counts()
    {
        // Chippi.exe --dev-profile review --restore, with no CHIPPI_DEV_PROFILE set: Program resolves the argument into the
        // environment before any restore, and Restore reads it from there.
        string? before = Environment.GetEnvironmentVariable("CHIPPI_DEV_PROFILE");
        try
        {
            Environment.SetEnvironmentVariable("CHIPPI_DEV_PROFILE", null);
            Assert.Equal("review", ExplorerRegistration.ResolveDevProfile(["--dev-profile", "review", "--restore"]));
            Assert.False(FolderTakeover.MayChangeReal(ExplorerRegistration.EnvironmentProfile(), @"C:\ChippiApp\current\Chippi.exe"));
        }
        finally { Environment.SetEnvironmentVariable("CHIPPI_DEV_PROFILE", before); }
    }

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
        new FolderTakeover(keys, new FolderJournal(JournalPath), Exe).TakeOver(); // the crashed run
        var module = new FinderModule(folderKeys: () => keys) { ShellOn = () => true };
        var context = new ModuleContext(FinderModule.Id, new Settings(), NullLogger.Instance, new Island(), new Ui()) { DataDirectory = _temp };
        Assert.True(module.StartAsync(context, default).IsCompletedSuccessfully);
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Empty(keys.Commands);
        Assert.False(File.Exists(JournalPath));
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
    }

    [Fact]
    public void A_take_that_fails_reports_and_leaves_the_switch_off()
    {
        var memory = new MemoryFolderKeys();
        memory.SetDefault(@"Drive\shell", "find");
        var module = new FinderModule(folderKeys: () => new RefusingKeys(memory, "Drive")) { ShellOn = () => true };
        var settings = new Settings();
        var context = new ModuleContext(FinderModule.Id, settings, NullLogger.Instance, new Island(), new Ui()) { DataDirectory = _temp };
        Assert.True(module.StartAsync(context, default).IsCompletedSuccessfully);
        Assert.Equal("Change failed", module.SetOpensFolders(true));
        Assert.False(module.OpensFolders);
        Assert.False(module.HoldsFolders);
        Assert.False(((FinderSettings)settings.Stored!).OpensFolders);
        Assert.Null(memory.Default(@"Directory\shell"));
        Assert.Equal("find", memory.Default(@"Drive\shell"));
        Assert.Empty(memory.Commands);
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
    }

    [Fact]
    public void A_journal_left_by_a_partial_run_is_given_back_when_the_switch_is_off()
    {
        // A take whose second write never happened (a killed process): only the journal says the folders are out.
        var keys = new MemoryFolderKeys();
        keys.SetDefault(@"Drive\shell", "find");
        new FolderJournal(JournalPath).Write(new Dictionary<string, string?> { [@"Directory\shell"] = null, [@"Drive\shell"] = "find" });
        keys.SetVerb(@"Directory\shell\ChippiFinder", "Open in Finder", Command);
        keys.SetDefault(@"Directory\shell", FolderTakeover.Verb);
        var module = new FinderModule(folderKeys: () => keys) { ShellOn = () => true };
        var context = new ModuleContext(FinderModule.Id, new Settings(), NullLogger.Instance, new Island(), new Ui()) { DataDirectory = _temp };
        Assert.True(module.StartAsync(context, default).IsCompletedSuccessfully);
        Assert.Null(keys.Default(@"Directory\shell"));
        Assert.Equal("find", keys.Default(@"Drive\shell"));
        Assert.Empty(keys.Commands);
        Assert.False(File.Exists(JournalPath));
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
    }

    [Fact]
    public void An_unreadable_journal_at_start_is_kept_and_the_classes_untouched()
    {
        var keys = new MemoryFolderKeys();
        keys.SetVerb(@"Directory\shell\ChippiFinder", "Open in Finder", Command);
        keys.SetDefault(@"Directory\shell", FolderTakeover.Verb);
        File.WriteAllText(JournalPath, "{not json");
        var module = new FinderModule(folderKeys: () => keys) { ShellOn = () => true };
        var context = new ModuleContext(FinderModule.Id, new Settings(), NullLogger.Instance, new Island(), new Ui()) { DataDirectory = _temp };
        Assert.True(module.StartAsync(context, default).IsCompletedSuccessfully);
        Assert.Equal(FolderTakeover.Verb, keys.Default(@"Directory\shell"));
        Assert.True(File.Exists(JournalPath));
        Assert.True(module.StopAsync(default).IsCompletedSuccessfully);
        Assert.True(File.Exists(JournalPath));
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
