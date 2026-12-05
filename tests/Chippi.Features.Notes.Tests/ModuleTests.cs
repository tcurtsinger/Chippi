// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Core.Modules;
using Chippi.Features.Notes.Engine;
using Chippi.Features.Scratchpad;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Features.Notes.Tests;

/// <summary>Notes and Scratchpad started on one store share a session: an edit in one is the other's, and the last to stop saves.</summary>
public sealed class ModuleTests
{
    [Fact]
    public async Task Notes_and_Scratchpad_share_one_session_and_the_window_opens_on_it()
    {
        var store = new ModelTests.MemoryStore(ScratchpadDocument.Empty().Loaded(DateTimeOffset.UnixEpoch));
        var sessions = new ScratchpadSessions();
        var scratchpad = new ScratchpadModule(_ => store, sessions);
        var notes = new NotesModule(_ => store, sessions);
        var root = Path.Combine(Path.GetTempPath(), "chippi-notes-module", Guid.NewGuid().ToString("N"));
        ModuleContext Context(string id) => new(id, new Settings(), NullLogger.Instance, new Chippi.Core.Island.IslandActivityHub().CreatePublisher(id), new Ui())
        {
            DataDirectory = Path.Combine(root, id),
        };
        await notes.StartAsync(Context("notes"), default);
        Assert.Equal(ScratchpadSessions.StorePath(Context("scratchpad")), ScratchpadSessions.StorePath(Context("notes")));
        NotesModel? shown = null;
        notes.ShowForTests = m => shown = m;
        notes.Open();
        Assert.NotNull(shown);
        await shown!.Edit(1, "From Notes");
        await notes.StopAsync(default);
        Assert.Equal("From Notes", store.Saved.Notes[0].Text);
    }

    private sealed class Settings : IModuleSettings
    {
        public T Get<T>() where T : class, new() => new();
        public void Save<T>(T value) where T : class { }
    }

    private sealed class Ui : IModuleUi
    {
        public void AddCommands(Func<IReadOnlyList<ChippiCommand>> commands) { }
        public IIslandTile AddIslandTile(IslandTileSpec spec) => throw new NotSupportedException();
        public void SetSettingsPage(Func<string?, object> createView) { }
    }
}
