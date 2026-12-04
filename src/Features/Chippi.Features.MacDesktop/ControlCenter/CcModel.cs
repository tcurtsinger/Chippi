// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using Chippi.Core.Diagnostics;
using Chippi.Core.Modules;

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>A Chippi switch the panel shows (Keep awake, the mic): on, its caption ("1 hr left"), and what a press does.</summary>
public sealed record CcSwitch(bool On, string? Caption, Func<Task> Toggle);

/// <summary>An audio output Sound's chevron lists.</summary>
public sealed record CcOutput(string Id, string Name, bool InUse);

/// <summary>
/// What the island's side gives Control Center: Chippi's own switches and levels, the media row and the outputs. Set by
/// Chippi.App, which owns them; each is null while its feature isn't installed.
/// </summary>
public sealed class CcSources
{
    public Func<CcSwitch?>? KeepAwake { get; set; }

    /// <summary>The microphone: on while live.</summary>
    public Func<CcSwitch?>? Mic { get; set; }

    public Func<IslandTileVolume?>? Sound { get; set; }

    public Func<IslandTileVolume?>? Display { get; set; }

    /// <summary>A fresh Now Playing row (the notch's), or null.</summary>
    public Func<System.Windows.FrameworkElement?>? NowPlaying { get; set; }

    /// <summary>The outputs Audio routing offers; null without it.</summary>
    public Func<IReadOnlyList<CcOutput>>? Outputs { get; set; }

    public Func<string, Task<bool>>? UseOutput { get; set; }
}

/// <summary>A tile as it shows now. <paramref name="Alert"/>: the muted mic's Critical disc.</summary>
public sealed record CcTile(string Id, string Name, int Span, bool On, string? Caption, bool Alert = false, bool HasList = false);

/// <summary>
/// Control Center's tiles and what they do, over <see cref="CcSystem"/> (Windows) and <see cref="CcSources"/> (Chippi). A
/// setting Windows refuses shows "… failed" in its tile's caption until the next change on that tile works.
/// </summary>
public sealed class CcModel(CcSystem system, CcSources sources, Func<string, bool> running, Func<IReadOnlyList<string>?> saved)
{
    private readonly Dictionary<string, string> _failed = [];
    private readonly Dictionary<CcRadio, CcRadioState> _radios = [];

    public CcSystem System => system;

    public CcSources Sources => sources;

    /// <summary>Runs a Chippi command by key; set by the shell.</summary>
    public Func<string, Task>? RunCommand { get; set; }

    /// <summary>Opens an island page by key; set by the shell.</summary>
    public Action<string>? OpenPage { get; set; }

    /// <summary>Opens a Windows Settings address; set by the shell.</summary>
    public Action<string>? OpenAddress { get; set; }

    /// <summary>The feature whose outputs Sound's chevron lists.</summary>
    public const string AudioRouting = "audio-routing";

    public const string NetworkSettings = "ms-settings:network-wifi", BluetoothSettings = "ms-settings:bluetooth",
        LocationSettings = "ms-settings:privacy-location", SoundSettings = "ms-settings:sound";

    /// <summary>Whether a tile can show now: its feature runs, its radio exists, its source is there.</summary>
    public bool Available(string id) => CcTiles.Available(id, running) && id switch
    {
        CcTiles.WiFi => _radios.GetValueOrDefault(CcRadio.WiFi, CcRadioState.Missing) != CcRadioState.Missing,
        CcTiles.Bluetooth => _radios.GetValueOrDefault(CcRadio.Bluetooth, CcRadioState.Missing) != CcRadioState.Missing,
        CcTiles.KeepAwake => sources.KeepAwake?.Invoke() is not null,
        CcTiles.Mic => sources.Mic?.Invoke() is not null,
        CcTiles.Sound => sources.Sound?.Invoke() is not null,
        CcTiles.Display => sources.Display?.Invoke() is not null,
        CcTiles.NowPlaying => sources.NowPlaying is not null,
        _ => true,
    };

    private int _reads;

    /// <summary>
    /// The tiles in the panel now, in order. Reads the radios, the network and the devices first. Only the newest read
    /// sets the radios' state: an older one that comes in after it leaves it as the newer one read it.
    /// </summary>
    public async Task<IReadOnlyList<CcTile>> ReadAsync()
    {
        int read = ++_reads;
        var radios = new Dictionary<CcRadio, CcRadioState>();
        foreach (var radio in new[] { CcRadio.WiFi, CcRadio.Bluetooth })
        {
            try { radios[radio] = await system.Radios.ReadAsync(radio); }
            catch (Exception ex)
            {
                Log.Warn($"Control Center: reading {radio} failed", ex);
                radios[radio] = CcRadioState.Missing;
            }
        }
        string? network = null;
        int devices = 0;
        if (radios[CcRadio.WiFi] == CcRadioState.On)
        {
            try { network = await system.Wifi.ConnectedAsync(); }
            catch (Exception ex) { Log.Warn("Control Center: reading Wi-Fi failed", ex); }
        }
        if (radios[CcRadio.Bluetooth] == CcRadioState.On)
        {
            try { devices = (await system.Bluetooth.PairedAsync()).Count(d => d.Connected); }
            catch (Exception ex) { Log.Warn("Control Center: reading Bluetooth failed", ex); }
        }
        if (read == _reads)
            foreach (var (radio, state) in radios)
                _radios[radio] = state;
        var tiles = new List<CcTile>();
        foreach (string id in CcTiles.Shown(saved(), Available))
        {
            var info = CcTiles.Find(id)!;
            tiles.Add(Tile(info, network, devices));
        }
        return tiles;
    }

    private CcTile Tile(CcTileInfo info, string? network, int devices)
    {
        string? failed = _failed.GetValueOrDefault(info.Id);
        switch (info.Id)
        {
            case CcTiles.WiFi:
            case CcTiles.Bluetooth:
            {
                var state = _radios[info.Id == CcTiles.WiFi ? CcRadio.WiFi : CcRadio.Bluetooth];
                string caption = state switch
                {
                    CcRadioState.Blocked => "Blocked",
                    CcRadioState.Off => "Off",
                    _ when info.Id == CcTiles.WiFi => network ?? "Not connected",
                    _ => devices switch { 0 => "On", 1 => "1 device", _ => $"{devices} devices" },
                };
                return new CcTile(info.Id, info.Name, info.Span, state == CcRadioState.On, failed ?? caption, HasList: true);
            }
            case CcTiles.DarkMode:
            {
                bool dark = system.Theme.Dark;
                return new CcTile(info.Id, info.Name, info.Span, dark, failed ?? (dark ? "On" : "Off"));
            }
            case CcTiles.KeepAwake:
            {
                var awake = sources.KeepAwake?.Invoke();
                return new CcTile(info.Id, info.Name, info.Span, awake?.On == true, failed ?? awake?.Caption ?? (awake?.On == true ? "On" : "Off"));
            }
            case CcTiles.Mic:
            {
                var mic = sources.Mic?.Invoke();
                bool muted = mic?.On == false;
                return new CcTile(info.Id, info.Name, info.Span, !muted, failed, Alert: muted);
            }
            case CcTiles.Sound:
                return new CcTile(info.Id, info.Name, info.Span, false, failed, HasList: sources.Outputs is not null && running(AudioRouting));
            default:
                return new CcTile(info.Id, info.Name, info.Span, false, failed);
        }
    }

    /// <summary>
    /// A press on a tile's disc, or on a square tile: switches the radio or the theme, runs Chippi's switch or command, or
    /// opens its page. True when it worked; a refusal is the tile's caption until the next change works.
    /// </summary>
    public async Task<bool> PressAsync(string id)
    {
        bool done;
        string verb = "Switch";
        try
        {
            switch (id)
            {
                case CcTiles.WiFi:
                case CcTiles.Bluetooth:
                {
                    var radio = id == CcTiles.WiFi ? CcRadio.WiFi : CcRadio.Bluetooth;
                    var state = _radios.GetValueOrDefault(radio, CcRadioState.Missing);
                    if (state is CcRadioState.Missing)
                        return false;
                    done = await system.Radios.SetAsync(radio, state != CcRadioState.On);
                    if (done)
                        _radios[radio] = state == CcRadioState.On ? CcRadioState.Off : CcRadioState.On;
                    break;
                }
                case CcTiles.DarkMode:
                    verb = "Change";
                    done = system.Theme.Set(!system.Theme.Dark);
                    break;
                case CcTiles.KeepAwake:
                    done = await Toggle(sources.KeepAwake?.Invoke());
                    break;
                case CcTiles.Mic:
                    done = await Toggle(sources.Mic?.Invoke());
                    break;
                default:
                    verb = "Open";
                    done = await Run(id);
                    break;
            }
        }
        catch (Exception ex)
        {
            Log.Warn($"Control Center: {id} failed", ex);
            done = false;
        }
        Mark(id, done, $"{verb} failed");
        return done;
    }

    private static async Task<bool> Toggle(CcSwitch? item)
    {
        if (item is null)
            return false;
        await item.Toggle();
        return true;
    }

    private async Task<bool> Run(string id)
    {
        if (CcTiles.Runs(id) is not { } runs)
            return false;
        if (runs.Page)
        {
            if (OpenPage is not { } open)
                return false;
            open(runs.Key);
            return true;
        }
        if (RunCommand is not { } run)
            return false;
        await run(runs.Key);
        return true;
    }

    /// <summary>The tile's caption reads "… failed" until the next change on it works.</summary>
    private void Mark(string id, bool done, string failed)
    {
        if (done)
            _failed.Remove(id);
        else
            _failed[id] = failed;
    }

    /// <summary>The Wi-Fi list: what Windows knows (<paramref name="scan"/> false), then after a scan.</summary>
    public async Task<CcNetworks> NetworksAsync(bool scan)
    {
        try { return await system.Wifi.ListAsync(scan); }
        catch (Exception ex)
        {
            Log.Warn("Control Center: listing Wi-Fi failed", ex);
            return new CcNetworks([]);
        }
    }

    /// <summary>Connects to a network from the list; a refusal shows "Connect failed" on the Wi-Fi tile.</summary>
    public async Task<bool> ConnectAsync(CcNetwork network, string? password)
    {
        bool done;
        try { done = await system.Wifi.ConnectAsync(network, password); }
        catch (Exception ex)
        {
            Log.Warn("Control Center: connecting Wi-Fi failed", ex);
            done = false;
        }
        Mark(CcTiles.WiFi, done, "Connect failed");
        return done;
    }

    /// <summary>The paired devices, connected first.</summary>
    public async Task<IReadOnlyList<CcDevice>> DevicesAsync()
    {
        try { return await system.Bluetooth.PairedAsync(); }
        catch (Exception ex)
        {
            Log.Warn("Control Center: listing Bluetooth failed", ex);
            return [];
        }
    }

    /// <summary>
    /// A press on a device: connects or disconnects it. Where Windows doesn't allow that, Bluetooth settings open instead,
    /// and nothing is marked failed.
    /// </summary>
    public async Task<bool> ToggleDeviceAsync(CcDevice device)
    {
        bool done;
        try { done = await system.Bluetooth.SetConnectedAsync(device, !device.Connected); }
        catch (Exception ex)
        {
            Log.Warn("Control Center: switching a device failed", ex);
            done = false;
        }
        if (!done)
            OpenAddress?.Invoke(BluetoothSettings);
        return done;
    }

    /// <summary>The outputs Audio routing lists, or none.</summary>
    public IReadOnlyList<CcOutput> Outputs()
    {
        try { return sources.Outputs?.Invoke() ?? []; }
        catch (Exception ex)
        {
            Log.Warn("Control Center: listing outputs failed", ex);
            return [];
        }
    }

    public async Task<bool> UseOutputAsync(CcOutput output)
    {
        bool done;
        try { done = sources.UseOutput is { } use && await use(output.Id); }
        catch (Exception ex)
        {
            Log.Warn("Control Center: switching output failed", ex);
            done = false;
        }
        Mark(CcTiles.Sound, done, "Switch failed");
        return done;
    }
}
