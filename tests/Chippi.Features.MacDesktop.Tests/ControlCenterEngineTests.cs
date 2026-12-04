// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Modules;
using Chippi.Features.MacDesktop.ControlCenter;
using Xunit;

namespace Chippi.Features.MacDesktop.Tests;

public sealed class CcTilesTests
{
    private static bool All(string _) => true;

    [Fact]
    public void The_start_set_is_the_mock()
    {
        Assert.Equal(["wifi", "bluetooth", "keep-awake", "dark-mode", "display", "sound", "now-playing", "mic", "capture", "record", "displays"],
            CcTiles.Shown(null, All));
        Assert.Equal(["pick-color", "copy-text", "clipboard", "shelf"], CcTiles.CanAdd(CcTiles.Shown(null, All), All));
    }

    [Fact]
    public void A_tile_whose_feature_is_off_is_neither_shown_nor_offered()
    {
        bool running(string feature) => feature != "shelf" && feature != "keep-awake";
        bool available(string id) => CcTiles.Available(id, running);
        Assert.DoesNotContain("keep-awake", CcTiles.Shown(null, available));
        Assert.DoesNotContain("shelf", CcTiles.CanAdd(CcTiles.Shown(null, available), available));
        Assert.True(CcTiles.Available("dark-mode", running)); // Windows' own need no feature
    }

    [Fact]
    public void Unknown_and_repeated_tiles_are_dropped()
    {
        Assert.Equal(["mic", "wifi"], CcTiles.Shown(["mic", "nope", "wifi", "mic"], All));
    }

    [Fact]
    public void An_edit_keeps_a_tile_whose_feature_is_off_where_it_was()
    {
        IReadOnlyList<string> saved = ["wifi", "keep-awake", "dark-mode", "mic"];
        IReadOnlyList<string> before = ["wifi", "dark-mode", "mic"]; // Keep awake isn't running
        var after = ItemOrder.Moved(before, "mic", 0);
        Assert.Equal(["mic", "wifi", "keep-awake", "dark-mode"], CcTiles.Kept(saved, before, after));
        Assert.Equal(["wifi", "keep-awake", "mic"], CcTiles.Kept(saved, before, ItemOrder.Removed(before, "dark-mode")));
        Assert.Equal(["wifi", "keep-awake", "dark-mode", "mic", "shelf"], CcTiles.Kept(saved, before, CcTiles.Added(before, "shelf")));
    }

    [Fact]
    public void Every_chippi_tile_runs_something()
    {
        foreach (var tile in CcTiles.All.Where(t => t.Feature is not null && t.Id is not ("display")))
            Assert.NotNull(CcTiles.Runs(tile.Id));
    }
}

public sealed class CcLayoutTests
{
    private static IReadOnlyList<int> Spans(IEnumerable<string> ids) => [.. ids.Select(id => CcTiles.Find(id)!.Span)];

    [Fact]
    public void The_mock_lays_out_in_six_rows()
    {
        var cells = CcLayout.Place(Spans(CcTiles.Start));
        Assert.Equal(
        [
            new(0, 0, 2), new(0, 2, 2), // Wi-Fi, Bluetooth
            new(1, 0, 2), new(1, 2, 2), // Keep awake, Dark mode
            new(2, 0, 4), new(3, 0, 4), new(4, 0, 4), // Display, Sound, Now Playing
            new(5, 0, 1), new(5, 1, 1), new(5, 2, 1), new(5, 3, 1), // the squares
        ], cells);
        Assert.Equal(6, CcLayout.Rows(cells));
    }

    [Fact]
    public void A_tile_that_does_not_fit_starts_the_next_row()
    {
        var cells = CcLayout.Place([1, 1, 1, 2, 4, 2, 1]);
        Assert.Equal([new(0, 0, 1), new(0, 1, 1), new(0, 2, 1), new(1, 0, 2), new(2, 0, 4), new(3, 0, 2), new(3, 2, 1)], cells);
    }

    [Fact]
    public void Arrows_move_through_the_grid_and_stop_at_its_edges()
    {
        var cells = CcLayout.Place(Spans(CcTiles.Start));
        Assert.Equal(1, CcLayout.Move(cells, 0, CcArrow.Right));
        Assert.Equal(0, CcLayout.Move(cells, 0, CcArrow.Left));
        Assert.Equal(0, CcLayout.Move(cells, 0, CcArrow.Up));
        Assert.Equal(3, CcLayout.Move(cells, 1, CcArrow.Down)); // Bluetooth to Dark mode
        Assert.Equal(4, CcLayout.Move(cells, 3, CcArrow.Down)); // to Display, the whole row
        Assert.Equal(7, CcLayout.Move(cells, 6, CcArrow.Down)); // Now Playing to the first square
        Assert.Equal(6, CcLayout.Move(cells, 10, CcArrow.Up)); // the last square up to Now Playing
        Assert.Equal(10, CcLayout.Move(cells, 10, CcArrow.Down));
        Assert.Equal(10, CcLayout.Move(cells, 10, CcArrow.Right));
        Assert.Equal(-1, CcLayout.Move([], 0, CcArrow.Down));
    }
}

public sealed class CcModelTests
{
    private sealed record Rig(CcModel Model, FakeRadios Radios, FakeWifi Wifi, FakeBluetooth Bluetooth, MemoryTheme Theme, List<string> Ran, List<string> Opened);

    private static Rig Make(IReadOnlyList<string>? saved = null, Func<string, bool>? running = null, bool awake = true, bool muted = false)
    {
        var radios = new FakeRadios();
        var wifi = new FakeWifi();
        var bluetooth = new FakeBluetooth();
        var theme = new MemoryTheme();
        var ran = new List<string>();
        var opened = new List<string>();
        bool isAwake = awake, isMuted = muted;
        var sources = new CcSources
        {
            KeepAwake = () => new CcSwitch(isAwake, isAwake ? "1 hr left" : null, () => { isAwake = !isAwake; return Task.CompletedTask; }),
            Mic = () => new CcSwitch(!isMuted, null, () => { isMuted = !isMuted; return Task.CompletedTask; }),
            Sound = () => new IslandTileVolume(() => 0.55, _ => { }),
            Display = () => new IslandTileVolume(() => 0.7, _ => { }),
            NowPlaying = () => null,
        };
        var model = new CcModel(new CcSystem(radios, wifi, bluetooth, theme), sources, running ?? (_ => true), () => saved)
        {
            RunCommand = key => { ran.Add(key); return Task.CompletedTask; },
            OpenPage = key => ran.Add("page:" + key),
            OpenAddress = opened.Add,
        };
        return new Rig(model, radios, wifi, bluetooth, theme, ran, opened);
    }

    private static CcTile Tile(IReadOnlyList<CcTile> tiles, string id) => tiles.Single(t => t.Id == id);

    [Fact]
    public async Task The_tiles_read_as_the_mock_draws_them()
    {
        var rig = Make();
        var tiles = await rig.Model.ReadAsync();
        Assert.Equal(CcTiles.Start, tiles.Select(t => t.Id));
        Assert.Equal(("Home 5G", true), (Tile(tiles, "wifi").Caption, Tile(tiles, "wifi").On));
        Assert.Equal("2 devices", Tile(tiles, "bluetooth").Caption);
        Assert.Equal("1 hr left", Tile(tiles, "keep-awake").Caption);
        Assert.Equal(("On", true), (Tile(tiles, "dark-mode").Caption, Tile(tiles, "dark-mode").On));
        Assert.False(Tile(tiles, "mic").Alert);
        Assert.True(Tile(tiles, "wifi").HasList);
        Assert.False(Tile(tiles, "sound").HasList); // no Audio routing
    }

    [Theory]
    [InlineData(CcRadioState.Off, "Off", false)]
    [InlineData(CcRadioState.Blocked, "Blocked", false)]
    public async Task A_radio_reads_off_or_blocked(CcRadioState state, string caption, bool on)
    {
        var rig = Make();
        rig.Radios.States[CcRadio.WiFi] = state;
        rig.Radios.States[CcRadio.Bluetooth] = state;
        var tiles = await rig.Model.ReadAsync();
        Assert.Equal((caption, on), (Tile(tiles, "wifi").Caption, Tile(tiles, "wifi").On));
        Assert.Equal((caption, on), (Tile(tiles, "bluetooth").Caption, Tile(tiles, "bluetooth").On));
    }

    [Fact]
    public async Task A_pc_without_a_radio_shows_no_tile_for_it()
    {
        var rig = Make();
        rig.Radios.States[CcRadio.WiFi] = CcRadioState.Missing;
        var tiles = await rig.Model.ReadAsync();
        Assert.DoesNotContain(tiles, t => t.Id == "wifi");
        Assert.False(rig.Model.Available("wifi"));
    }

    [Fact]
    public async Task The_disc_switches_the_radio()
    {
        var rig = Make();
        await rig.Model.ReadAsync();
        Assert.True(await rig.Model.PressAsync("bluetooth"));
        Assert.Equal(CcRadioState.Off, rig.Radios.States[CcRadio.Bluetooth]);
        Assert.Equal("Off", Tile(await rig.Model.ReadAsync(), "bluetooth").Caption);
    }

    [Fact]
    public async Task A_refusal_reads_failed_until_the_next_change_works()
    {
        var rig = Make();
        await rig.Model.ReadAsync();
        rig.Radios.Refuse = true;
        Assert.False(await rig.Model.PressAsync("wifi"));
        Assert.Equal("Switch failed", Tile(await rig.Model.ReadAsync(), "wifi").Caption);
        Assert.Equal("Switch failed", Tile(await rig.Model.ReadAsync(), "wifi").Caption); // a read alone keeps it
        rig.Radios.Refuse = false;
        Assert.True(await rig.Model.PressAsync("wifi"));
        Assert.Equal("Off", Tile(await rig.Model.ReadAsync(), "wifi").Caption);
    }

    [Fact]
    public async Task Dark_mode_switches_the_theme_and_says_when_windows_refused()
    {
        var rig = Make();
        await rig.Model.ReadAsync();
        Assert.True(await rig.Model.PressAsync("dark-mode"));
        Assert.False(rig.Theme.Dark);
        Assert.Equal("Off", Tile(await rig.Model.ReadAsync(), "dark-mode").Caption);
        rig.Theme.Refuse = true;
        await rig.Model.PressAsync("dark-mode");
        Assert.Equal("Change failed", Tile(await rig.Model.ReadAsync(), "dark-mode").Caption);
    }

    [Fact]
    public async Task A_muted_mic_is_the_alert_tile()
    {
        var rig = Make(muted: true);
        var tiles = await rig.Model.ReadAsync();
        Assert.True(Tile(tiles, "mic").Alert);
        await rig.Model.PressAsync("mic");
        Assert.False(Tile(await rig.Model.ReadAsync(), "mic").Alert);
    }

    [Fact]
    public async Task Chippi_tiles_run_their_command_or_page()
    {
        var rig = Make(saved: ["capture", "record", "displays", "pick-color", "copy-text", "clipboard", "shelf"]);
        foreach (var tile in await rig.Model.ReadAsync())
            await rig.Model.PressAsync(tile.Id);
        Assert.Equal(["screen-capture/region", "page:recording", "page:displays", "color-picker/pick", "screen-text/copy", "page:clipboard", "page:shelf"], rig.Ran);
    }

    [Fact]
    public async Task A_saved_network_connects_and_a_new_one_needs_its_password()
    {
        var rig = Make();
        var list = await rig.Model.NetworksAsync(scan: false);
        Assert.Equal(["Home 5G", "Home", "Neighbor-2G", "Coffee guest"], list.Networks.Select(n => n.Name));
        Assert.True(await rig.Model.ConnectAsync(list.Networks[1], null));
        Assert.Equal("Home", Tile(await rig.Model.ReadAsync(), "wifi").Caption);
        Assert.False(await rig.Model.ConnectAsync(list.Networks[2], "wrong"));
        Assert.Equal("Connect failed", Tile(await rig.Model.ReadAsync(), "wifi").Caption);
        Assert.True(await rig.Model.ConnectAsync(list.Networks[2], rig.Wifi.Password));
        Assert.Equal("Neighbor-2G", Tile(await rig.Model.ReadAsync(), "wifi").Caption);
    }

    [Fact]
    public async Task Without_location_access_the_list_asks_for_it()
    {
        var rig = Make();
        rig.Wifi.LocationNeeded = true;
        var list = await rig.Model.NetworksAsync(scan: true);
        Assert.True(list.LocationNeeded);
        Assert.Empty(list.Networks);
    }

    [Fact]
    public async Task A_device_windows_will_not_switch_opens_bluetooth_settings()
    {
        var rig = Make();
        var devices = await rig.Model.DevicesAsync();
        Assert.Equal(["INZONE Buds", "MX Master 3S", "Pixel Buds Pro"], devices.Select(d => d.Name));
        Assert.True(await rig.Model.ToggleDeviceAsync(devices[2]));
        Assert.Empty(rig.Opened);
        rig.Bluetooth.Refuse = true;
        Assert.False(await rig.Model.ToggleDeviceAsync(devices[0]));
        Assert.Equal([CcModel.BluetoothSettings], rig.Opened);
        Assert.Equal("3 devices", Tile(await rig.Model.ReadAsync(), "bluetooth").Caption);
    }

    [Fact]
    public async Task A_tile_without_its_source_does_not_show()
    {
        var rig = Make(running: f => f != "displays");
        var tiles = await rig.Model.ReadAsync();
        Assert.DoesNotContain(tiles, t => t.Id is "display" or "displays");
    }
}

public sealed class ProfilesTests
{
    private static readonly byte[] Ssid = "Café"u8.ToArray();

    [Fact]
    public void A_wpa2_profile_carries_the_passphrase_and_the_ssid_in_hex()
    {
        string xml = Profiles.Xml("Café & co", Ssid, Profiles.RsnaPsk, Profiles.Ccmp, "pass<word>1")!;
        Assert.Contains("<authentication>WPA2PSK</authentication>", xml);
        Assert.Contains("<encryption>AES</encryption>", xml);
        Assert.Contains("<keyMaterial>pass&lt;word&gt;1</keyMaterial>", xml);
        Assert.Contains($"<hex>{Convert.ToHexString(Ssid)}</hex>", xml);
        Assert.Contains("<name>Café &amp; co</name>", xml);
        System.Xml.Linq.XDocument.Parse(xml); // well formed
    }

    [Fact]
    public void An_open_network_needs_no_key()
    {
        string xml = Profiles.Xml("Coffee", Ssid, Profiles.Open, Profiles.CipherNone, null)!;
        Assert.Contains("<authentication>open</authentication>", xml);
        Assert.DoesNotContain("sharedKey", xml);
        System.Xml.Linq.XDocument.Parse(xml);
    }

    [Theory]
    [InlineData(Profiles.RsnaPsk, "short")] // under 8
    [InlineData(Profiles.Wpa3Sae, null)]
    [InlineData(Profiles.Open, "x")] // WEP: open with a cipher
    [InlineData(Profiles.Rsna, "longenough")] // enterprise
    public void Security_it_cannot_set_up_is_left_to_network_settings(uint auth, string? password)
    {
        Assert.Null(Profiles.Xml("Net", Ssid, auth, auth == Profiles.Open ? Profiles.Wep : Profiles.Ccmp, password));
    }

    [Fact]
    public void A_64_digit_key_is_a_network_key()
    {
        string key = new('a', 64);
        Assert.Contains("<keyType>networkKey</keyType>", Profiles.Xml("Net", Ssid, Profiles.Wpa3Sae, Profiles.Ccmp, key));
        Assert.False(Profiles.ValidKey(new string('g', 64)));
    }
}
