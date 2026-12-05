// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.Diagnostics;
using Chippi.Features.ActivityMonitor.Engine;

namespace Chippi.Features.ActivityMonitor.Tests;

/// <summary>The real reader, read-only: it reads this test process twice. Nothing is ended.</summary>
public sealed class WindowsActivityPcTests
{
    [Fact]
    public void Reads_this_process_as_the_owners_own()
    {
        using var pc = new WindowsActivityPc();
        pc.Read();
        var snapshot = pc.Read();

        var me = Assert.Single(snapshot.Processes, p => p.Pid == Environment.ProcessId);
        Assert.True(me.Mine);
        Assert.False(me.Protected);
        Assert.False(string.IsNullOrEmpty(me.User));
        Assert.True(me.Threads > 0);
        Assert.True(me.Handles > 0);
        Assert.True(me.Memory > 0);
        Assert.NotNull(me.ReadRate);
        Assert.Equal(Process.GetCurrentProcess().StartTime.ToFileTimeUtc(), me.StartTime);
        Assert.True(snapshot.Totals.MemoryTotal > snapshot.Totals.MemoryUsed);
        Assert.Contains(snapshot.Processes, p => p.Exe.Equals("csrss.exe", StringComparison.OrdinalIgnoreCase) && p.Protected);
        Assert.Contains("testhost", ((IActivityPc)pc).CommandLine(me.Pid, me.StartTime) ?? "", StringComparison.OrdinalIgnoreCase);
        Assert.Null(((IActivityPc)pc).CommandLine(me.Pid, me.StartTime + 1));
    }
}
