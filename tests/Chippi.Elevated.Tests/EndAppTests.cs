// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors
using System.Net.Sockets;
using Chippi.Core.Admin;
using Chippi.Elevated.Protocol;
using Chippi.UI.Admin;
using Microsoft.Extensions.Logging.Abstractions;

namespace Chippi.Elevated.Tests;

/// <summary>
/// Force Quit's EndApp: the request's shape, the helper's checks on a fake system and the client's round trip on a fake helper. Nothing here
/// launches the helper, shows UAC or ends a real process.
/// </summary>
public sealed class EndAppTests
{
    private const long Start = 133_000_000_000_000_000;
    private const int Self = 9000, Peer = 9001, App = 7120;
    private const string Exe = @"C:\Program Files\Fixture\fixture.exe";

    private static AdminRequest Request(int pid = App, long start = Start, string path = Exe) =>
        new(Guid.NewGuid(), Messages.EndApp, Pid: pid, StartTime: start, ImagePath: path);

    // ----- The request -----

    [Fact]
    public void Only_a_pid_a_start_time_and_a_full_path_ride_on_EndApp()
    {
        Assert.True(Messages.RequestAllowed(Request()));
        Assert.True(Messages.RequestAllowed(Request(path: @"D:\a.exe")));
        Assert.False(Messages.RequestAllowed(Request(pid: 4)));
        Assert.False(Messages.RequestAllowed(Request(pid: 0)));
        Assert.False(Messages.RequestAllowed(Request() with { Pid = null }));
        Assert.False(Messages.RequestAllowed(Request(start: 0)));
        Assert.False(Messages.RequestAllowed(Request() with { ImagePath = null }));
        Assert.False(Messages.RequestAllowed(Request() with { LocalPort = 80 }));
        Assert.False(Messages.RequestAllowed(Request() with { Protocol = "Tcp" }));
        Assert.False(Messages.RequestAllowed(Request() with { ServiceName = "Spooler" }));
        Assert.False(Messages.RequestAllowed(Request() with { PackageId = "a.b" }));
        Assert.False(Messages.RequestAllowed(Request() with { Category = Messages.WindowsTemp }));
        // The path rides on nothing else.
        Assert.False(Messages.RequestAllowed(new AdminRequest(Guid.NewGuid(), Messages.EndProcess, Protocol: "Tcp", LocalAddress: "::1", LocalPort: 3000,
            Pid: App, StartTime: Start, ImagePath: Exe)));
        Assert.False(Messages.RequestAllowed(new AdminRequest(Guid.NewGuid(), "Done", ImagePath: Exe)));
    }

    [Theory]
    [InlineData("fixture.exe")] [InlineData(@"\\server\share\a.exe")] [InlineData(@"\\?\C:\a.exe")] [InlineData(@"C:a.exe")]
    [InlineData(@"C:\a\..\b.exe")] [InlineData(@"C:\a\.\b.exe")] [InlineData(@"C:\a\\b.exe")] [InlineData("C:/a.exe")]
    [InlineData("C:\\a\tb.exe")] [InlineData(@"C:\a:stream.exe")] [InlineData(@"C:\a*.exe")] [InlineData("C:\\\"a\".exe")]
    public void Anything_but_a_plain_full_local_path_is_refused(string path) => Assert.False(Messages.ImagePathAllowed(path));

    [Fact]
    public void A_path_at_the_limit_passes_and_one_past_it_does_not()
    {
        string at = @"C:\" + new string('a', 1017) + ".exe";
        Assert.Equal(1024, at.Length);
        Assert.True(Messages.ImagePathAllowed(at));
        Assert.False(Messages.ImagePathAllowed(at[..^4] + "a.exe"));
    }

    [Fact]
    public async Task An_EndApp_frame_round_trips_and_an_extra_field_ends_the_session()
    {
        var stream = new MemoryStream();
        var request = Request();
        await Messages.WriteAsync(stream, request); stream.Position = 0;
        Assert.Equal(request, await Messages.ReadRequestAsync(stream));
        var bytes = System.Text.Encoding.UTF8.GetBytes(
            $"{{\"Id\":\"{Guid.NewGuid()}\",\"Verb\":\"EndApp\",\"Pid\":7120,\"StartTime\":5,\"ImagePath\":\"C:\\\\a.exe\",\"Command\":\"x\"}}");
        var frame = new MemoryStream();
        frame.Write(BitConverter.GetBytes(bytes.Length)); frame.Write(bytes); frame.Position = 0;
        var error = await Record.ExceptionAsync(() => Messages.ReadRequestAsync(frame));
        Assert.True(error is InvalidDataException or System.Text.Json.JsonException, error?.ToString());
    }

    // ----- The helper's checks -----

    [Fact]
    public void A_matching_process_is_ended_on_a_handle_checked_for_its_start_time()
    {
        var fake = new Fake();
        Assert.Equal(Messages.PortDone, Run(fake, Request()).State);
        Assert.Equal([$"End {App}@{Start}"], fake.Actions);
    }

    [Fact]
    public void The_path_is_compared_whole_and_without_case()
    {
        var fake = new Fake();
        Assert.Equal(Messages.PortDone, Run(fake, Request(path: @"c:\program files\FIXTURE\Fixture.EXE")).State);
    }

    [Theory] [InlineData(Self)] [InlineData(Peer)]
    public void The_helper_and_chippi_are_kept_without_reading_anything(int pid)
    {
        var fake = new Fake();
        var reply = Run(fake, Request(pid: pid));
        Assert.Equal((Messages.PortKept, PortActions.ProtectedReason), (reply.State, reply.Reason));
        Assert.Equal(0, fake.Reads);
        Assert.Empty(fake.Actions);
    }

    [Fact]
    public void A_reused_pid_another_start_time_or_another_program_is_changed()
    {
        foreach (var process in new[]
        {
            new ProcessIdentity(Start + 1, "fixture", Exe),
            new ProcessIdentity(Start, "other", @"C:\Program Files\Other\other.exe"),
            new ProcessIdentity(Start, "fixture", @"C:\Program Files\Fixture2\fixture.exe"),
            new ProcessIdentity(Start, "fixture", null),
        })
        {
            var fake = new Fake { Process = process };
            var reply = Run(fake, Request());
            Assert.Equal((Messages.PortChanged, PortActions.AppChangedReason), (reply.State, reply.Reason));
            Assert.Empty(fake.Actions);
        }
    }

    [Fact]
    public void A_process_gone_is_gone()
    {
        var fake = new Fake { Process = null };
        Assert.Equal(Messages.PortGone, Run(fake, Request()).State);
        Assert.Empty(fake.Actions);
    }

    [Theory]
    [InlineData("csrss")] [InlineData("lsass")] [InlineData("winlogon")] [InlineData("svchost")] [InlineData("MsMpEng")] [InlineData("dwm")]
    public void Windows_own_processes_are_kept(string name)
    {
        string path = @"C:\Windows\System32\" + name + ".exe";
        var fake = new Fake { Process = new ProcessIdentity(Start, name, path) };
        var reply = Run(fake, Request(path: path));
        Assert.Equal((Messages.PortKept, PortActions.ProtectedReason), (reply.State, reply.Reason));
        Assert.Empty(fake.Actions);
    }

    [Fact]
    public void Protected_unreadable_chippi_and_service_hosts_are_kept()
    {
        var protectedOne = new Fake { Process = new ProcessIdentity(Start, "fixture", Exe, Protected: true) };
        Assert.Equal(Messages.PortKept, Run(protectedOne, Request()).State);
        var unreadable = new Fake { Process = new ProcessIdentity(0, null, null, Unreadable: true) };
        Assert.Equal(Messages.PortKept, Run(unreadable, Request()).State);
        var chippi = new Fake { Process = new ProcessIdentity(Start, "Chippi", @"C:\App\Chippi.exe") };
        Assert.Equal(Messages.PortKept, Run(chippi, Request(path: @"C:\App\Chippi.exe"), chippiPath: @"C:\App\Chippi.exe").State);
        var host = new Fake { Services = [new ServiceEntry("Fixture", 0x10, 4, 1, App)] };
        var reply = Run(host, Request());
        Assert.Equal((Messages.PortKept, PortActions.ServiceHostReason), (reply.State, reply.Reason));
        Assert.Empty(protectedOne.Actions.Concat(unreadable.Actions).Concat(chippi.Actions).Concat(host.Actions));
    }

    [Fact]
    public void A_pid_reused_between_the_check_and_the_end_is_changed_and_windows_refusal_is_failed()
    {
        var raced = new Fake { Native = new NativeResult(NativeOutcome.Changed) };
        var reply = Run(raced, Request());
        Assert.Equal((Messages.PortChanged, PortActions.AppChangedReason), (reply.State, reply.Reason));
        var refused = new Fake { Native = new NativeResult(NativeOutcome.Failed, 5) };
        Assert.Equal((Messages.PortFailed, "Windows error 5"), (Run(refused, Request()).State, Run(refused, Request()).Reason));
    }

    // ----- The client -----

    [Fact]
    public async Task The_confirmed_process_reaches_the_helper_exactly_and_shares_the_short_session()
    {
        await using var factory = new PortSessionTests.Factory((_, r) => new AdminReply(r.Id, "Done"));
        using var helper = new AdminHelper(factory, NullLogger.Instance);
        var result = await helper.EndAppAsync(new AdminApp(App, Start, Exe));
        Assert.Equal(new AdminPortResult(AdminPortVerb.End, AdminPortState.Freed), result);
        var seen = Assert.Single(factory.Seen);
        Assert.Equal(new AdminRequest(seen.Id, Messages.EndApp, Pid: App, StartTime: Start, ImagePath: Exe), seen);
        Assert.Equal(AdminPortState.Freed, (await helper.EndAppAsync(new AdminApp(App + 1, Start, Exe))).State);
        Assert.Equal(1, factory.Opens); // one prompt for both
        await helper.EndSessionAsync();
        await factory.Finished.WaitAsync(TimeSpan.FromSeconds(5));
    }

    [Fact]
    public async Task A_bad_process_is_refused_before_any_session_starts()
    {
        await using var factory = new PortSessionTests.Factory((_, r) => new AdminReply(r.Id, "Done"));
        using var helper = new AdminHelper(factory, NullLogger.Instance);
        await Assert.ThrowsAsync<ArgumentException>(() => helper.EndAppAsync(new AdminApp(App, Start, "fixture.exe")));
        await Assert.ThrowsAsync<ArgumentException>(() => helper.EndAppAsync(new AdminApp(4, Start, Exe)));
        Assert.Equal(0, factory.Opens);
    }

    private static AdminReply Run(Fake fake, AdminRequest request, string? chippiPath = null) => new PortActions(fake, [Self, Peer], chippiPath).Run(request);

    private sealed class Fake : IPortSystem
    {
        public ProcessIdentity? Process = new(Start, "fixture", Exe);
        public IReadOnlyList<ServiceEntry> Services = [];
        public NativeResult Native = new(NativeOutcome.Done);
        public int Reads;
        public List<string> Actions { get; } = [];
        public IReadOnlyList<PortEntry> ReadEndpoints(PortProtocol protocol, AddressFamily family) => throw new InvalidOperationException("EndApp reads no ports");
        public string? OwnerModule(PortEntry entry) => null;
        public ProcessIdentity? Identify(int pid) { Reads++; return Process; }
        public NativeResult PostClose(int pid, long startTime) { Actions.Add("Close " + pid); return Native; }
        public NativeResult Terminate(int pid, long startTime) { Actions.Add($"End {pid}@{startTime}"); return Native; }
        public IReadOnlyList<ServiceEntry> RunningServices() => Services;
        public NativeResult StopService(string name) { Actions.Add("Stop " + name); return Native; }
    }
}
