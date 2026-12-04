// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Text.Json;
using Chippi.Core.Diagnostics;
using Microsoft.Win32;

namespace Chippi.Features.Finder.Shell;

/// <summary>
/// The user's folder classes the switch changes (HKCU\Software\Classes). The real one is <see cref="WindowsFolderKeys"/>,
/// which only the real profile's Chippi.exe uses; dev profiles and tests get <see cref="MemoryFolderKeys"/>.
/// </summary>
public interface IFolderKeys
{
    /// <summary>The key's default value; null when the key or its value is absent.</summary>
    string? Default(string key);

    /// <summary>Sets the key's default value, making the key; null deletes the value.</summary>
    void SetDefault(string key, string? value);

    /// <summary>Makes a verb: its menu name and its command.</summary>
    void SetVerb(string key, string name, string command);

    void DeleteTree(string key);
}

/// <summary>
/// The folder classes' default verbs as they were before Chippi first changed them, saved before the change and deleted
/// only once they're put back: a crash and restart never mistakes Finder's verb for the user's own.
/// </summary>
public sealed class FolderJournal(string path)
{
    public string Path { get; } = path;

    /// <summary>
    /// Whether a journal is there. Only "not found" counts as absent: a file Windows won't let us look at (access denied,
    /// held open) counts as there, so nothing takes it for a clean slate.
    /// </summary>
    public bool Exists
    {
        get
        {
            try
            {
                File.GetAttributes(Path);
                return true;
            }
            catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return false; }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return true; }
        }
    }

    /// <summary>
    /// Each shell key's saved default verb (null for none); null when nothing is saved. Throws <see cref="IOException"/>
    /// when a journal is there but can't be read, or lacks a shell key: then nothing may be changed, and it's kept.
    /// </summary>
    public IReadOnlyDictionary<string, string?>? Read()
    {
        string text;
        try { text = File.ReadAllText(Path); }
        catch (Exception ex) when (ex is FileNotFoundException or DirectoryNotFoundException) { return null; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { throw new IOException("The folder journal can't be read", ex); }
        Dictionary<string, string?>? saved;
        try { saved = JsonSerializer.Deserialize<Dictionary<string, string?>>(text); }
        catch (JsonException ex) { throw new IOException("The folder journal can't be read", ex); }
        if (saved is null || FolderTakeover.ShellKeys.Any(k => !saved.ContainsKey(k)))
            throw new IOException("The folder journal is incomplete");
        return saved;
    }

    /// <summary>Saves the originals. Throws when it can't, and then nothing is changed.</summary>
    public void Write(IReadOnlyDictionary<string, string?> originals)
    {
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        string temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(originals));
        File.Move(temp, Path, overwrite: true);
    }

    public void Delete()
    {
        try { File.Delete(Path); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Log.Warn("Finder: deleting the folder journal failed", ex); }
    }

    /// <summary>Where the real profile keeps it, for <c>--restore</c>, uninstall and the next start, which run without Finder.</summary>
    public static string DefaultPath => System.IO.Path.Combine(Chippi.Core.Modules.ModuleServices.DefaultDataRoot, FinderModule.Id, "folder-verbs.json");
}

/// <summary>
/// Open folders in Finder: folders and drives opened with Windows (from the desktop, Run, another app) open in Finder.
/// Adds Finder's verb to the user's Directory and Drive classes and makes it their default; special shell folders
/// (Control Panel, Recycle Bin) aren't directories and keep opening in Explorer. Idempotent.
/// </summary>
public sealed class FolderTakeover(IFolderKeys keys, FolderJournal journal, string executable)
{
    public const string Verb = "ChippiFinder";

    /// <summary>The shell keys whose default verb Finder takes, under HKCU\Software\Classes.</summary>
    public static readonly IReadOnlyList<string> ShellKeys = [@"Directory\shell", @"Drive\shell"];

    /// <summary>
    /// The verb's command line for a shell key: <c>"Chippi.exe" --finder "%1"</c>. A drive's %1 is its root (<c>C:\</c>),
    /// whose trailing backslash would escape a closing quote, so it goes unquoted: a root has no spaces.
    /// </summary>
    public static string CommandFor(string executable, string shell) =>
        shell.StartsWith("Drive", StringComparison.OrdinalIgnoreCase)
            ? $"\"{executable}\" --{FinderModule.OpenVerb} %1"
            : $"\"{executable}\" --{FinderModule.OpenVerb} \"%1\"";

    /// <summary>Whether a restore may change the real classes: the real profile's Chippi.exe only, never a dev profile or a test host.</summary>
    public static bool MayChangeReal(string? devProfile, string? processPath) =>
        string.IsNullOrWhiteSpace(devProfile) && Chippi.Core.SystemIntegration.ExplorerRegistration.IsApp(processPath);

    /// <summary>A journal is there: the folders are taken, or a take or give-back didn't finish.</summary>
    public bool Pending => journal.Exists;

    /// <summary>
    /// Makes Finder the folders' default. False when it couldn't, and then everything it changed is put back (or, when even
    /// that failed, the journal stays for the next give-back).
    /// </summary>
    public bool TakeOver()
    {
        IReadOnlyDictionary<string, string?>? saved;
        try { saved = journal.Read(); }
        catch (IOException ex)
        {
            // A journal that's there but won't read: its originals can't be trusted or replaced, so nothing changes.
            Log.Warn("Finder: the folder journal can't be read; leaving the folders as they are", ex);
            return false;
        }
        if (saved is null)
        {
            var originals = ShellKeys.ToDictionary(k => k, k => keys.Default(k) is { } verb && verb != Verb ? verb : null);
            try { journal.Write(originals); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                // Never change the folders without a way to put them back after a crash.
                Log.Warn("Finder: saving the folders' verbs failed; leaving them as they are", ex);
                return false;
            }
        }
        try
        {
            foreach (var shell in ShellKeys)
            {
                keys.SetVerb(shell + "\\" + Verb, "Open in Finder", CommandFor(executable, shell));
                keys.SetDefault(shell, Verb);
            }
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            Log.Warn("Finder: taking the folders failed; putting them back", ex);
            try { GiveBack(); }
            catch (Exception back) when (back is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                Log.Warn("Finder: putting the folders back failed; the journal stays", back);
            }
            return false;
        }
    }

    /// <summary>
    /// Puts the folders' default verbs back as they were and removes Finder's verb, then deletes the journal. A default the
    /// user changed since is kept. With no journal it still removes Finder's verb. Throws, changing nothing and keeping the
    /// journal, when the journal is there but can't be read.
    /// </summary>
    public void GiveBack()
    {
        var originals = journal.Read(); // first: an unreadable journal stops everything
        foreach (var shell in ShellKeys)
        {
            if (keys.Default(shell) == Verb)
                keys.SetDefault(shell, originals?.GetValueOrDefault(shell));
            keys.DeleteTree(shell + "\\" + Verb);
        }
        if (journal.Exists)
            journal.Delete();
    }

    /// <summary>
    /// <c>Chippi.exe --restore</c>, uninstall and a start without the switch: the real profile's folders open in Explorer
    /// again. Safe when nothing was taken; does nothing in a dev profile or outside Chippi.exe.
    /// </summary>
    public static void Restore()
    {
        string? profile;
        try { profile = Chippi.Core.SystemIntegration.ExplorerRegistration.EnvironmentProfile(); }
        catch (ArgumentException) { return; } // a malformed profile is still a dev run
        if (!MayChangeReal(profile, Environment.ProcessPath))
            return;
        try { new FolderTakeover(new WindowsFolderKeys(), new FolderJournal(FolderJournal.DefaultPath), "").GiveBack(); }
        catch (Exception ex) { Log.Warn("Finder: putting the folders back failed", ex); }
    }
}

/// <summary>The user's real classes, HKCU\Software\Classes.</summary>
public sealed class WindowsFolderKeys : IFolderKeys
{
    private const string Root = @"Software\Classes\";

    public string? Default(string key)
    {
        using var open = Registry.CurrentUser.OpenSubKey(Root + key);
        return open?.GetValue("") as string;
    }

    public void SetDefault(string key, string? value)
    {
        if (value is null)
        {
            using var open = Registry.CurrentUser.OpenSubKey(Root + key, writable: true);
            open?.DeleteValue("", throwOnMissingValue: false);
            return;
        }
        using var made = Registry.CurrentUser.CreateSubKey(Root + key);
        made.SetValue("", value, RegistryValueKind.String);
    }

    public void SetVerb(string key, string name, string command)
    {
        using var verb = Registry.CurrentUser.CreateSubKey(Root + key);
        verb.SetValue("", name, RegistryValueKind.String);
        using var line = verb.CreateSubKey("command");
        line.SetValue("", command, RegistryValueKind.String);
    }

    public void DeleteTree(string key) => Registry.CurrentUser.DeleteSubKeyTree(Root + key, throwOnMissingSubKey: false);
}

/// <summary>Folder classes in memory: dev profiles and tests.</summary>
public sealed class MemoryFolderKeys : IFolderKeys
{
    private readonly Dictionary<string, string?> _defaults = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string> Commands { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? Default(string key) => _defaults.GetValueOrDefault(key);

    public void SetDefault(string key, string? value) => _defaults[key] = value;

    public void SetVerb(string key, string name, string command) => Commands[key] = command;

    public void DeleteTree(string key)
    {
        foreach (var gone in Commands.Keys.Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase) || k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            Commands.Remove(gone);
        foreach (var gone in _defaults.Keys.Where(k => k.Equals(key, StringComparison.OrdinalIgnoreCase) || k.StartsWith(key + "\\", StringComparison.OrdinalIgnoreCase)).ToList())
            _defaults.Remove(gone);
    }
}
