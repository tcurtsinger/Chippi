// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Features.MacDesktop.ControlCenter;

namespace Chippi.Features.MacDesktop.Tests;

/// <summary>
/// Joining a Wi-Fi network over a stand-in WLAN client (nothing reaches the real one): a saved profile is never written
/// over or deleted, and one join runs at a time.
/// </summary>
public sealed class WifiJoinTests
{
    private static readonly Guid Iface = Guid.NewGuid();

    private sealed class FakeWlan : IWlanClient
    {
        public WlanProfileWrite Write = WlanProfileWrite.Made;
        public string? ConnectsTo;
        public TaskCompletionSource? HoldConnect;
        public readonly List<string> Calls = [];
        public readonly List<WlanNetwork> Networks =
        [
            new("", "Neighbor-2G"u8.ToArray(), 46, true, Profiles.RsnaPsk, Profiles.Ccmp, 0),
        ];

        public FakeWlan With(string name)
        {
            Networks.Add(new("", System.Text.Encoding.UTF8.GetBytes(name), 30, true, Profiles.RsnaPsk, Profiles.Ccmp, 0));
            return this;
        }

        public Guid? Interface => Iface;
        public void Scan(Guid iface) => Calls.Add("scan");
        public (List<WlanNetwork> Networks, bool Denied) Available(Guid iface) => (Networks, false);
        public string? ConnectedSsid(Guid iface) => ConnectsTo;

        public WlanProfileWrite AddProfile(Guid iface, string xml)
        {
            Calls.Add("add");
            return Write;
        }

        public void DeleteProfile(Guid iface, string name) => Calls.Add("delete " + name);

        public bool Connect(Guid iface, string profile)
        {
            Calls.Add("connect " + profile);
            HoldConnect?.Task.GetAwaiter().GetResult();
            return true;
        }

        public void Dispose() { }
    }

    private static async Task<(WindowsWifi Wifi, CcNetwork Network)> Listed(FakeWlan wlan)
    {
        var wifi = new WindowsWifi(() => wlan, _ => Task.CompletedTask);
        var list = await wifi.ListAsync(scan: false);
        var network = list.Networks.First(n => n.Name == "Neighbor-2G");
        Assert.False(network.Saved);
        return (wifi, network);
    }

    [Fact]
    public async Task A_profile_saved_since_the_scan_is_joined_with_and_never_deleted()
    {
        var wlan = new FakeWlan { Write = WlanProfileWrite.Exists }; // Windows or another join saved it after the list was read
        var (wifi, network) = await Listed(wlan);
        Assert.False(await wifi.ConnectAsync(network, "correct horse")); // and the connection doesn't take
        Assert.Equal(["add", "connect Neighbor-2G"], wlan.Calls);
    }

    [Fact]
    public async Task Only_a_profile_this_join_made_is_removed_when_it_fails()
    {
        var wlan = new FakeWlan();
        var (wifi, network) = await Listed(wlan);
        Assert.False(await wifi.ConnectAsync(network, "wrong password"));
        Assert.Equal(["add", "connect Neighbor-2G", "delete Neighbor-2G"], wlan.Calls);
    }

    [Fact]
    public async Task A_join_that_takes_keeps_its_profile()
    {
        var wlan = new FakeWlan { ConnectsTo = "Neighbor-2G" };
        var (wifi, network) = await Listed(wlan);
        Assert.True(await wifi.ConnectAsync(network, "correct horse"));
        Assert.Equal(["add", "connect Neighbor-2G"], wlan.Calls);
    }

    [Fact]
    public async Task A_second_join_press_waits_for_the_first()
    {
        var wlan = new FakeWlan { HoldConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), ConnectsTo = "Neighbor-2G" };
        var (wifi, network) = await Listed(wlan);
        var first = wifi.ConnectAsync(network, "correct horse");
        var second = wifi.ConnectAsync(network, "correct horse");
        Assert.Same(first, second);
        wlan.HoldConnect.SetResult();
        Assert.True(await first);
        Assert.Equal(["add", "connect Neighbor-2G"], wlan.Calls);
        // Once it's done, a new press joins again.
        wlan.Write = WlanProfileWrite.Exists;
        Assert.True(await wifi.ConnectAsync(network, "correct horse"));
        Assert.Equal(2, wlan.Calls.Count(c => c == "add"));
    }
    [Fact]
    public async Task Another_networks_join_is_declined_while_one_runs_and_never_takes_its_result()
    {
        var wlan = new FakeWlan { HoldConnect = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously), ConnectsTo = "Neighbor-2G" }.With("Coffee guest");
        var (wifi, a) = await Listed(wlan);
        var b = (await wifi.ListAsync(scan: false)).Networks.Single(n => n.Name == "Coffee guest");
        var first = wifi.ConnectAsync(a, "correct horse");
        var other = wifi.ConnectAsync(b, "another pass");
        Assert.NotSame(first, other);
        Assert.False(await other); // declined at once, before A finishes
        wlan.HoldConnect!.SetResult();
        Assert.True(await first);
        Assert.DoesNotContain(wlan.Calls, c => c.Contains("Coffee guest"));
    }
}

/// <summary>Control Center's open and close over delayed reads: a dismissal ends a pending open.</summary>
public sealed class CcOpeningTests
{
    [Fact]
    public async Task Pressing_twice_during_the_first_read_leaves_it_closed()
    {
        var opening = new CcOpening();
        var read = new TaskCompletionSource();
        int shown = 0;
        var open = opening.OpenAsync(filled: false, () => read.Task, () => shown++, () => { });
        Assert.True(opening.IsOpen); // open from the press: the second press closes it
        Assert.True(opening.Close());
        read.SetResult();
        Assert.False(await open);
        Assert.Equal(0, shown);
        Assert.False(opening.IsOpen);
    }

    [Fact]
    public async Task A_warmed_panel_shows_at_once_and_reads_again_behind_it()
    {
        var opening = new CcOpening();
        var read = new TaskCompletionSource();
        int shown = 0, relaid = 0;
        Assert.True(await opening.OpenAsync(filled: true, () => read.Task, () => shown++, () => relaid++));
        Assert.Equal(1, shown);
        Assert.Equal(0, relaid);
        read.SetResult();
        await Task.Yield();
        Assert.Equal(1, relaid);
    }

    [Fact]
    public async Task A_read_behind_a_dismissed_open_changes_nothing()
    {
        // No test context to post continuations to: each read's continuation runs as its result is set, so nothing here
        // waits on a Yield racing it.
        SynchronizationContext.SetSynchronizationContext(null);
        var opening = new CcOpening();
        var first = new TaskCompletionSource();
        int relaid = 0;
        await opening.OpenAsync(filled: true, () => first.Task, () => { }, () => relaid++);
        opening.Close();
        // Opened again before the old read came in: only the new open's read lays out.
        var second = new TaskCompletionSource();
        await opening.OpenAsync(filled: true, () => second.Task, () => { }, () => relaid++);
        first.SetResult();
        await Task.Yield();
        Assert.Equal(0, relaid);
        second.SetResult();
        await Task.Yield();
        Assert.Equal(1, relaid);
        Assert.False(new CcOpening().Close()); // closing what isn't open does nothing
    }
}
