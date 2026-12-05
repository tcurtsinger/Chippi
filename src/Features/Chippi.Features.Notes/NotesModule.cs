// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Windows;
using System.Windows.Interop;
using Chippi.Core.Actions;
using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;
using Chippi.Features.Notes.Editor;
using Chippi.Features.Notes.Engine;
using Chippi.Features.Notes.Views;
using Chippi.Features.Scratchpad;
using Chippi.UI.Controls;

namespace Chippi.Features.Notes;

/// <summary>
/// Notes: the macOS shell's notes app (Shared/notes-brief.md), a window on Scratchpad's notes. It holds the same session as
/// Scratchpad's island page and Settings (<see cref="ScratchpadSessions"/>), so an edit in one shows in the others. A bundled app opened
/// from Launchpad, Spotlight and the dock (its one command).
/// </summary>
public sealed class NotesModule : IFeatureModule
{
    public const string Id = "notes";

    /// <summary>Brings the window to the front, or opens it.</summary>
    public const string OpenCommand = "notes/open";

    /// <summary>The window's AppUserModelID: the taskbar and the dock's Notes tile group it apart from Chippi's own windows.</summary>
    public const string AppId = "Chippi.Notes";

    private readonly Func<ModuleContext, IScratchpadStore> _open;
    private readonly ScratchpadSessions _sessions;
    private ModuleContext? _context;
    private ScratchpadSessions.Lease? _lease;
    private NotesSettings _settings = new();
    private NotesWindow? _window;

    public NotesModule() : this(ScratchpadModule.Open, ScratchpadSessions.Shared) { }

    /// <param name="open">The store; tests pass a temp or memory one.</param>
    /// <param name="sessions">Where Scratchpad's session is shared; tests pass their own.</param>
    public NotesModule(Func<ModuleContext, IScratchpadStore> open, ScratchpadSessions? sessions = null)
    {
        _open = open;
        _sessions = sessions ?? new ScratchpadSessions();
    }

    public FeatureDescriptor Descriptor { get; } = new(Id, "Notes", "Your notes, in folders", FeatureGroup.Desktop)
    {
        Icon = nameof(LucideIcons.NotebookPen),
        Presets = PresetMembership.PowerUser,
    };

    public bool IsRunning => _context is not null;

    internal NotesWindow? Window => _window;

    internal ScratchpadSession? Session => _lease?.Session;

    /// <summary>Stands in for the window (tests): called with the model where the window would show.</summary>
    internal Action<NotesModel>? ShowForTests { get; set; }

    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _context = context;
        _settings = context.Settings.Get<NotesSettings>().Validated();
        _lease = _sessions.Acquire(ScratchpadSessions.StorePath(context), () => _open(context));
        context.Ui.AddCommands(() =>
        [
            new ChippiCommand(OpenCommand, "Notes", nameof(LucideIcons.NotebookPen), () => { Open(); return Task.CompletedTask; })
                { Words = "notes scratchpad write checklist", Detail = "App" },
        ]);
        return _lease.Session.LoadAsync();
    }

    /// <summary>Closes the window; the session saves and closes once Scratchpad lets go of it too.</summary>
    public async Task StopAsync(CancellationToken ct)
    {
        _window?.Close();
        _window = null;
        _context = null;
        if (_lease is { } lease)
        {
            _lease = null;
            await lease.DisposeAsync();
        }
    }

    /// <summary>The command: the window to the front, or a new one, opened already filled.</summary>
    public void Open()
    {
        if (_context is not { } context || _lease is not { } lease)
            return;
        if (_window is { } shown)
        {
            if (shown.WindowState == WindowState.Minimized)
                shown.WindowState = WindowState.Normal;
            shown.Activate();
            return;
        }
        var model = new NotesModel(lease.Session);
        if (ShowForTests is { } show)
        {
            show(model);
            return;
        }
        var window = _window = new NotesWindow(model, () => _settings, Save)
        {
            OpenLink = address => OpenLink(context, address),
        };
        window.SourceInitialized += (_, _) => WindowAppId.Set(new WindowInteropHelper(window).Handle, AppId);
        window.Closed += (_, _) =>
        {
            if (_window == window)
                _window = null;
            _ = lease.Session.FlushAsync(); // closing saves what was typed
        };
        window.Show();
        window.Activate();
    }

    // Only web and mail addresses, through the shell's one PC.
    private static void OpenLink(ModuleContext context, string address)
    {
        if (!NoteMarkdown.IsAddress(address) || context.Actions is not { } pc)
            return;
        try { pc.Open(address); }
        catch (ActionFailure ex) { Log.Warn("Notes: opening a link failed", ex); }
    }

    private void Save(NotesSettings settings)
    {
        _settings = settings;
        try { _context?.Settings.Save(settings); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            Log.Warn("Notes: saving settings failed", ex);
        }
    }
}
