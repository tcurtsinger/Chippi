// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors
using System.IO;
using Chippi.Clipboard.Storage;
using Chippi.Core.Modules;

namespace Chippi.Features.Scratchpad;

public sealed class ScratchpadModule : IFeatureModule
{
    private readonly Func<ModuleContext, IScratchpadStore> _open;
    private readonly ScratchpadSessions _sessions;
    private ScratchpadSessions.Lease? _lease;
    private ScratchpadSession? _session;
    private ScratchpadPage? _page;
    private IIslandTile? _tile;
    public ScratchpadModule() : this(Open, ScratchpadSessions.Shared) { }
    /// <param name="sessions">Where the session is shared with Notes; tests that pass their own store get one of their own.</param>
    public ScratchpadModule(Func<ModuleContext, IScratchpadStore> open, ScratchpadSessions? sessions = null)
    {
        _open = open;
        _sessions = sessions ?? new ScratchpadSessions();
    }
    /// <summary>The real store, in Scratchpad's data folder (Notes opens the same one).</summary>
    public static IScratchpadStore Open(ModuleContext context)
    {
        var path = ScratchpadSessions.StorePath(context);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        return new ScratchpadStore(path, DpapiKeyProtector.Instance);
    }
    public FeatureDescriptor Descriptor { get; } = new("scratchpad", "Scratchpad", "A quick notes pad that saves as you type", FeatureGroup.ClipboardText)
    {
        Icon = "NotebookPen", Presets = PresetMembership.PowerUser,
    };
    public Task StartAsync(ModuleContext context, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        _lease = _sessions.Acquire(ScratchpadSessions.StorePath(context), () => _open(context));
        _session = _lease.Session;
        ScratchpadPage Page() => _page ??= new ScratchpadPage(_session, context.HoldIslandOpen);
        _tile = context.Ui.AddIslandTile(new IslandTileSpec("scratchpad", "Scratchpad", "NotebookPen", 80, 0, () => Page())
        {
            CreateHeader = () => Page().Header, InitialFocus = () => Page().InitialFocus, HandleEscape = () => _page?.HandleEscape() == true,
        });
        var shared = _session; // Settings and the island page edit the same notes
        context.Ui.SetSettingsPage(() => new ScratchpadSettingsPage(shared));
        _session.Changed += UpdateTile;
        return _session.LoadAsync();
    }
    private void UpdateTile(ScratchpadState state)
    {
        var count = state.Document?.Notes.Count;
        _tile?.SetStatus(count is null ? "" : count == 1 ? "1 note" : $"{count} notes");
    }
    public async Task StopAsync(CancellationToken ct)
    {
        if (_session is { } active) active.Changed -= UpdateTile;
        _tile?.SetStatus(""); _tile = null;
        _page?.Dispose(); _page = null;
        _session = null;
        if (_lease is { } lease) await lease.DisposeAsync().ConfigureAwait(false);
        _lease = null;
    }
}
