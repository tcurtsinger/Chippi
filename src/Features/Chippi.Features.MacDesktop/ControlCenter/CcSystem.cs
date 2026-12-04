// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.MacDesktop.ControlCenter;

public enum CcRadio { WiFi, Bluetooth }

/// <summary>
/// A radio as Windows reports it. Missing: the PC has none (its tile isn't offered). Blocked: Windows refuses desktop apps
/// ("Let desktop apps control radios" off) or Airplane mode holds it.
/// </summary>
public enum CcRadioState { Missing, Off, On, Blocked }

/// <summary>Windows' radios (Windows.Devices.Radios). Tests and dev profiles use <see cref="FakeRadios"/>.</summary>
public interface IRadios
{
    Task<CcRadioState> ReadAsync(CcRadio radio);

    /// <summary>Turns the radio on or off; false when Windows refused.</summary>
    Task<bool> SetAsync(CcRadio radio, bool on);
}

/// <summary>A network the Wi-Fi list shows: signal 0-100; a saved one has a profile and connects on a press.</summary>
public sealed record CcNetwork(string Name, int Signal, bool Secured, bool Saved, bool Connected);

/// <summary>
/// The networks in range, strongest first with the connected one on top. <paramref name="LocationNeeded"/>: Windows hides
/// network names from apps without location access, so the list asks for it.
/// </summary>
public sealed record CcNetworks(IReadOnlyList<CcNetwork> Networks, bool LocationNeeded = false);

/// <summary>The native Wi-Fi API (WlanScan, WlanGetAvailableNetworkList, WlanConnect). Tests and dev profiles use <see cref="FakeWifi"/>.</summary>
public interface IWifi
{
    /// <summary>The connected network's name, or null.</summary>
    Task<string?> ConnectedAsync();

    /// <summary>What Windows knows now; with <paramref name="scan"/>, after asking it to look again.</summary>
    Task<CcNetworks> ListAsync(bool scan);

    /// <summary>
    /// Connects: a saved network with its profile; a new one with a profile built from <paramref name="password"/> (null for
    /// an open network). False when Windows refused or the network didn't take.
    /// </summary>
    Task<bool> ConnectAsync(CcNetwork network, string? password);
}

/// <summary>A paired Bluetooth device.</summary>
public sealed record CcDevice(string Id, string Name, bool Connected);

/// <summary>Windows' paired Bluetooth devices. Tests and dev profiles use <see cref="FakeBluetooth"/>.</summary>
public interface IBluetoothDevices
{
    /// <summary>Paired devices, connected first, then by name.</summary>
    Task<IReadOnlyList<CcDevice>> PairedAsync();

    /// <summary>Connects or disconnects; false where Windows doesn't allow it (the row opens Bluetooth settings then).</summary>
    Task<bool> SetConnectedAsync(CcDevice device, bool connected);
}

/// <summary>Windows' app and system theme (HKCU Personalize, then the ImmersiveColorSet broadcast). Dev profiles and tests use <see cref="MemoryTheme"/>.</summary>
public interface IThemeSwitch
{
    bool Dark { get; }

    /// <summary>False when Windows refused the write.</summary>
    bool Set(bool dark);
}

/// <summary>Everything Control Center changes in Windows itself.</summary>
public sealed record CcSystem(IRadios Radios, IWifi Wifi, IBluetoothDevices Bluetooth, IThemeSwitch Theme)
{
    /// <summary>
    /// For the real profile, Windows'. Dev profiles get fakes, so a dev run never switches a radio or the theme; a Sandbox or
    /// away-session run opts in with <c>CHIPPI_CC_REAL=1</c>.
    /// </summary>
    public static CcSystem For(bool devProfile) =>
        devProfile && Environment.GetEnvironmentVariable("CHIPPI_CC_REAL") != "1"
            ? new CcSystem(new FakeRadios(), new FakeWifi(), new FakeBluetooth(), new MemoryTheme())
            : new CcSystem(new WindowsRadios(), new WindowsWifi(), new WindowsBluetooth(), new WindowsTheme());
}

/// <summary>Radios in memory: both on, unless a test says otherwise.</summary>
public sealed class FakeRadios : IRadios
{
    public Dictionary<CcRadio, CcRadioState> States { get; } = new() { [CcRadio.WiFi] = CcRadioState.On, [CcRadio.Bluetooth] = CcRadioState.On };

    /// <summary>The next sets answer false, as when Windows refuses.</summary>
    public bool Refuse { get; set; }

    public int Sets { get; private set; }

    public Task<CcRadioState> ReadAsync(CcRadio radio) => Task.FromResult(States.GetValueOrDefault(radio, CcRadioState.Missing));

    public Task<bool> SetAsync(CcRadio radio, bool on)
    {
        Sets++;
        if (Refuse || States.GetValueOrDefault(radio) is CcRadioState.Missing or CcRadioState.Blocked)
            return Task.FromResult(false);
        States[radio] = on ? CcRadioState.On : CcRadioState.Off;
        return Task.FromResult(true);
    }
}

/// <summary>Wi-Fi in memory: a home network connected and a few in range.</summary>
public sealed class FakeWifi : IWifi
{
    public List<CcNetwork> Networks { get; } =
    [
        new("Home 5G", 92, true, true, true),
        new("Home", 80, true, true, false),
        new("Neighbor-2G", 46, true, false, false),
        new("Coffee guest", 30, false, false, false),
    ];

    public bool LocationNeeded { get; set; }

    /// <summary>The password a new secured network takes; any other fails.</summary>
    public string Password { get; set; } = "correct horse";

    public bool Refuse { get; set; }

    public List<string> Connects { get; } = [];

    /// <summary>Holds a list until set, so a test sees the list waiting.</summary>
    public TaskCompletionSource? Hold { get; set; }

    public Task<string?> ConnectedAsync() => Task.FromResult(Networks.FirstOrDefault(n => n.Connected)?.Name);

    public async Task<CcNetworks> ListAsync(bool scan)
    {
        if (Hold is { } hold)
            await hold.Task;
        return LocationNeeded
            ? new CcNetworks([], LocationNeeded: true)
            : new CcNetworks([.. Networks.OrderByDescending(n => n.Connected).ThenByDescending(n => n.Signal)]);
    }

    public Task<bool> ConnectAsync(CcNetwork network, string? password)
    {
        Connects.Add(password is null ? network.Name : $"{network.Name} ({password})");
        if (Refuse || (network.Secured && !network.Saved && password != Password))
            return Task.FromResult(false);
        for (int i = 0; i < Networks.Count; i++)
            Networks[i] = Networks[i] with
            {
                Connected = Networks[i].Name == network.Name,
                Saved = Networks[i].Saved || Networks[i].Name == network.Name,
            };
        return Task.FromResult(true);
    }
}

/// <summary>Paired devices in memory.</summary>
public sealed class FakeBluetooth : IBluetoothDevices
{
    public List<CcDevice> Devices { get; } =
    [
        new("bt-1", "INZONE Buds", true),
        new("bt-2", "MX Master 3S", true),
        new("bt-3", "Pixel Buds Pro", false),
    ];

    public bool Refuse { get; set; }

    public Task<IReadOnlyList<CcDevice>> PairedAsync() =>
        Task.FromResult<IReadOnlyList<CcDevice>>([.. Devices.OrderByDescending(d => d.Connected).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)]);

    public Task<bool> SetConnectedAsync(CcDevice device, bool connected)
    {
        int i = Devices.FindIndex(d => d.Id == device.Id);
        if (Refuse || i < 0)
            return Task.FromResult(false);
        Devices[i] = Devices[i] with { Connected = connected };
        return Task.FromResult(true);
    }
}

/// <summary>The theme in memory: dev profiles and tests never change Windows'.</summary>
public sealed class MemoryTheme(bool dark = true) : IThemeSwitch
{
    public bool Dark { get; private set; } = dark;

    public bool Refuse { get; set; }

    public bool Set(bool dark)
    {
        if (Refuse)
            return false;
        Dark = dark;
        return true;
    }
}
