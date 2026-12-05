// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Island;
using Chippi.Core.Modules;
using Chippi.Features.ActivityMonitor.Engine;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Features.ActivityMonitor.Tests;

/// <summary>The module over fake readers: the reader's life across opening, stopping and starting again. Nothing shows or reads the PC.</summary>
public sealed class ModuleTests
{
    private sealed class Ui : IModuleUi
    {
        public IIslandTile AddIslandTile(IslandTileSpec spec) => new IslandTileContribution(ActivityMonitorModule.Id, spec);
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
    { public void Publish(IslandActivity activity) { } public void Clear(string key) { } public void ReportSuccess(string? message = null) { } }

    /// <summary>A reader whose read can be held mid-way; it notes whether it was ended while a read ran.</summary>
    private sealed class HeldPc : IActivityPc, IDisposable
    {
        private int _inside;
        public ManualResetEventSlim Hold { get; } = new(true);
        public ManualResetEventSlim Entered { get; } = new(false);
        public int Disposed, Reads;
        public bool DisposedDuringRead, ReadAfterDispose;

        public AmSnapshot Read()
        {
            if (Volatile.Read(ref Disposed) > 0)
            {
                ReadAfterDispose = true;
                throw new ObjectDisposedException(nameof(HeldPc));
            }
            Interlocked.Increment(ref _inside);
            Interlocked.Increment(ref Reads);
            Entered.Set();
            Hold.Wait(TimeSpan.FromSeconds(10));
            Interlocked.Decrement(ref _inside);
            return new([EngineTests.P(20, "Code.exe")], new(), DateTimeOffset.Now);
        }

        public AmEndOutcome End(int pid, long startTime) => AmEndOutcome.Done;

        public void Dispose()
        {
            DisposedDuringRead |= Volatile.Read(ref _inside) > 0;
            Interlocked.Increment(ref Disposed);
        }
    }

    [Fact]
    public async Task Stopping_mid_read_ends_the_reader_once_after_the_read_and_an_old_open_never_shows_after_a_restart()
    {
        var shown = new List<AmModel>();
        var context = new ModuleContext(ActivityMonitorModule.Id, new Settings(), NullLogger.Instance, new Island(), new Ui());

        // The first open's read, held.
        var first = new HeldPc();
        var module2 = new ActivityMonitorModule(() => first) { ShowForTests = shown.Add };
        await module2.StartAsync(context, default);
        first.Hold.Reset();
        var open = module2.OpenAsync();
        Assert.True(first.Entered.Wait(TimeSpan.FromSeconds(10)));

        // The feature is turned off mid-read: the reader stays until the read is done.
        var stop = module2.StopAsync(default);
        await Task.Delay(50);
        Assert.False(stop.IsCompleted);
        Assert.Equal(0, first.Disposed);

        // ...and on again before that read finishes.
        await module2.StartAsync(context, default);
        first.Hold.Set();
        await Task.WhenAll(open, stop);
        Assert.Equal(1, first.Disposed);
        Assert.False(first.DisposedDuringRead);
        Assert.False(first.ReadAfterDispose);
        Assert.Empty(shown); // the old open showed nothing

        await module2.StopAsync(default);
        Assert.Equal(1, first.Disposed); // ended once, never again
    }

    [Fact]
    public async Task After_a_restart_an_open_reads_a_new_reader_and_shows()
    {
        var readers = new List<HeldPc>();
        var module = new ActivityMonitorModule(() => { var pc = new HeldPc(); readers.Add(pc); return pc; });
        var shown = new List<AmModel>();
        module.ShowForTests = shown.Add;
        var context = new ModuleContext(ActivityMonitorModule.Id, new Settings(), NullLogger.Instance, new Island(), new Ui());
        await module.StartAsync(context, default);
        await module.OpenAsync();
        Assert.Single(shown);
        Assert.Equal(20, shown[0].Last.Processes.Single().Pid); // opened filled
        await module.StopAsync(default);
        Assert.Equal(1, readers[0].Disposed);
        await module.StartAsync(context, default);
        await module.OpenAsync();
        Assert.Equal(2, shown.Count);
        Assert.Equal(2, readers.Count);
        Assert.Equal(0, readers[1].Disposed);
        await module.StopAsync(default);
        Assert.Equal(1, readers[1].Disposed);
    }
}
