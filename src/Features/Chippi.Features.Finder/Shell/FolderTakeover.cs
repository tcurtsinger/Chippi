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

    public bool Exists => File.Exists(Path);

    /// <summary>Each shell key's default verb (null for none), or null when nothing is saved or it can't be read.</summary>
    public IReadOnlyDictionary<string, string?>? Read()
    {
        try
        {
            return File.Exists(Path) ? JsonSerializer.Deserialize<Dictionary<string, string?>>(File.ReadAllText(Path)) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException) { return null; }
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
public sealed class FolderTakeover(IFolderKeys keys, FolderJournal journal, string command)
{
    public const string Verb = "ChippiFinder";

    /// <summary>The shell keys whose default verb Finder takes, under HKCU\Software\Classes.</summary>
    public static readonly IReadOnlyList<string> ShellKeys = [@"Directory\shell", @"Drive\shell"];

    /// <summary>The verb's command line: <c>"Chippi.exe" --finder "%1"</c>.</summary>
    public static string CommandFor(string executable) => $"\"{executable}\" --{FinderModule.OpenVerb} \"%1\"";

    /// <summary>Makes Finder the folders' default. False when it couldn't save the originals, and then nothing changed.</summary>
    public bool TakeOver()
    {
        if (!journal.Exists)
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
        foreach (var shell in ShellKeys)
        {
            keys.SetVerb(shell + "\\" + Verb, "Open in Finder", command);
            keys.SetDefault(shell, Verb);
        }
        return true;
    }

    /// <summary>
    /// Puts the folders' default verbs back as they were and removes Finder's verb, then deletes the journal. A default the
    /// user changed since is kept. With no journal it still removes Finder's verb.
    /// </summary>
    public void GiveBack()
    {
        var originals = journal.Read();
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
    /// again. Safe when nothing was taken.
    /// </summary>
    public static void Restore()
    {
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
