// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Windows.Devices.Bluetooth;
using Windows.Devices.Enumeration;
using Windows.Devices.Radios;

namespace Chippi.Features.MacDesktop.ControlCenter;

/// <summary>
/// Windows' radios. Listing them and reading their state needs no consent; the first switch asks for control on the UI
/// thread, as the API requires. A refusal ("Let desktop apps control radios" off) or Airplane mode reads as Blocked.
/// Never used in tests or dev profiles.
/// </summary>
internal sealed class WindowsRadios : IRadios
{
    private bool _allowed;

    public async Task<CcRadioState> ReadAsync(CcRadio radio)
    {
        var all = (await Radio.GetRadiosAsync()).Where(r => r.Kind == Kind(radio)).ToList();
        if (all.Count == 0)
            return CcRadioState.Missing;
        if (all.Any(r => r.State == RadioState.On))
            return CcRadioState.On;
        return all.All(r => r.State == RadioState.Disabled) ? CcRadioState.Blocked : CcRadioState.Off;
    }

    public async Task<bool> SetAsync(CcRadio radio, bool on)
    {
        var all = (await Radio.GetRadiosAsync()).Where(r => r.Kind == Kind(radio)).ToList();
        if (all.Count == 0)
            return false;
        if (!_allowed)
        {
            var dispatcher = System.Windows.Application.Current?.Dispatcher;
            var access = dispatcher is null || dispatcher.CheckAccess()
                ? await Radio.RequestAccessAsync()
                : await dispatcher.InvokeAsync(() => Radio.RequestAccessAsync().AsTask()).Task.Unwrap();
            if (access != RadioAccessStatus.Allowed)
                return false;
            _allowed = true;
        }
        foreach (var each in all)
            if (await each.SetStateAsync(on ? RadioState.On : RadioState.Off) != RadioAccessStatus.Allowed)
                return false;
        return true;
    }

    private static RadioKind Kind(CcRadio radio) => radio == CcRadio.WiFi ? RadioKind.WiFi : RadioKind.Bluetooth;
}

/// <summary>Windows' app and system theme: HKCU Personalize, then the ImmersiveColorSet broadcast apps listen for.</summary>
internal sealed class WindowsTheme : IThemeSwitch
{
    private const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";

    public bool Dark
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(Personalize);
            return key?.GetValue("AppsUseLightTheme") is int light && light == 0;
        }
    }

    public bool Set(bool dark)
    {
        try
        {
            using (var key = Registry.CurrentUser.CreateSubKey(Personalize, writable: true))
            {
                key.SetValue("AppsUseLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
                key.SetValue("SystemUsesLightTheme", dark ? 0 : 1, RegistryValueKind.DWord);
            }
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            Chippi.Core.Diagnostics.Log.Warn("Control Center: Dark mode failed", ex);
            return false;
        }
        SendMessageTimeout(0xFFFF, 0x001A, 0, "ImmersiveColorSet", 0x0002, 1000, out _);
        return true;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern nint SendMessageTimeout(nint hwnd, uint message, nint wParam, string lParam, uint flags, uint timeout, out nint result);
}

/// <summary>
/// Paired Bluetooth devices, classic and LE, read through device enumeration. Windows gives desktop apps no general way to
/// connect or disconnect a paired device, so a press opens Bluetooth settings (the model does that on false).
/// </summary>
internal sealed class WindowsBluetooth : IBluetoothDevices
{
    private const string Connected = "System.Devices.Aep.IsConnected";

    public async Task<IReadOnlyList<CcDevice>> PairedAsync()
    {
        var devices = new Dictionary<string, CcDevice>();
        foreach (string selector in new[] { BluetoothDevice.GetDeviceSelectorFromPairingState(true), BluetoothLEDevice.GetDeviceSelectorFromPairingState(true) })
        {
            var found = await DeviceInformation.FindAllAsync(selector, [Connected], DeviceInformationKind.AssociationEndpoint);
            foreach (var device in found)
            {
                if (string.IsNullOrWhiteSpace(device.Name))
                    continue;
                bool connected = device.Properties.TryGetValue(Connected, out object? value) && value is true;
                // A device paired both ways shows once, connected if either is.
                devices[device.Name] = devices.TryGetValue(device.Name, out var seen)
                    ? seen with { Connected = seen.Connected || connected }
                    : new CcDevice(device.Id, device.Name, connected);
            }
        }
        return [.. devices.Values.OrderByDescending(d => d.Connected).ThenBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase)];
    }

    public Task<bool> SetConnectedAsync(CcDevice device, bool connected) => Task.FromResult(false);
}

/// <summary>What a write of a new profile did: made it, found one of that name already there (kept as it is), or failed.</summary>
internal enum WlanProfileWrite { Made, Exists, Failed }

/// <summary>A network as the WLAN list reads it.</summary>
internal sealed record WlanNetwork(string Profile, byte[] Ssid, uint Signal, bool Secured, uint Auth, uint Cipher, uint Flags);

/// <summary>The WLAN calls Control Center makes, on one client handle; tests stand in for it.</summary>
internal interface IWlanClient : IDisposable
{
    Guid? Interface { get; }
    void Scan(Guid iface);
    (List<WlanNetwork> Networks, bool Denied) Available(Guid iface);
    string? ConnectedSsid(Guid iface);

    /// <summary>Writes a new profile, never over one of the same name.</summary>
    WlanProfileWrite AddProfile(Guid iface, string xml);

    void DeleteProfile(Guid iface, string name);
    bool Connect(Guid iface, string profile);
}

/// <summary>
/// The native Wi-Fi API on the first wireless interface. Windows hides network names from apps without location access:
/// the list call answers access denied then, and the list asks for it. A new network's profile is made from its
/// security and the password, never over a saved one (Windows or another join may have saved it since the scan), and
/// only a profile this join made is removed when the connection doesn't take. One join runs at a time: a second press on
/// the same network waits for it, and another network's join is declined until it's done.
/// </summary>
internal sealed class WindowsWifi(Func<IWlanClient?>? open = null, Func<TimeSpan, Task>? delay = null) : IWifi
{
    private const int AccessDenied = 5;
    private const uint Connected = 0x1, HasProfile = 0x2;

    private readonly Func<IWlanClient?> _open = open ?? Client.Open;
    private readonly Func<TimeSpan, Task> _delay = delay ?? (time => Task.Delay(time));
    private readonly Dictionary<string, Seen> _seen = new(StringComparer.Ordinal);
    private readonly Lock _joining = new();
    private Task<bool>? _join;
    private string? _joiningName;

    private sealed record Seen(byte[] Ssid, uint Auth, uint Cipher, string? Profile);

    public Task<string?> ConnectedAsync() => Task.Run(() =>
    {
        using var client = _open();
        if (client?.Interface is not { } iface)
            return null;
        string? name = client.ConnectedSsid(iface);
        if (name is not null)
            return name;
        // Without location access the interface keeps its SSID to itself; the connection's profile is named for it.
        try
        {
            var profile = global::Windows.Networking.Connectivity.NetworkInformation.GetInternetConnectionProfile();
            return profile?.IsWlanConnectionProfile == true ? profile.ProfileName : null;
        }
        catch (Exception) { return null; }
    });

    public Task<CcNetworks> ListAsync(bool scan) => Task.Run(async () =>
    {
        using var client = _open();
        if (client?.Interface is not { } iface)
            return new CcNetworks([]);
        if (scan)
        {
            client.Scan(iface);
            await _delay(TimeSpan.FromMilliseconds(2500)); // Windows finishes a scan within about four seconds; most networks answer in the first two
        }
        var (networks, denied) = client.Available(iface);
        if (denied)
            return new CcNetworks([], LocationNeeded: true);
        var list = new Dictionary<string, (CcNetwork Network, Seen Seen)>(StringComparer.Ordinal);
        foreach (var n in networks)
        {
            string name = System.Text.Encoding.UTF8.GetString(n.Ssid);
            if (name.Length == 0)
                continue; // a hidden network
            var network = new CcNetwork(name, (int)n.Signal, n.Secured, (n.Flags & HasProfile) != 0, (n.Flags & Connected) != 0);
            // One row per name: the connected or saved entry, else the strongest.
            if (list.TryGetValue(name, out var had) && !Better(network, had.Network))
                continue;
            list[name] = (network, new Seen(n.Ssid, n.Auth, n.Cipher, n.Profile.Length > 0 ? n.Profile : null));
        }
        lock (_seen)
        {
            _seen.Clear();
            foreach (var (name, entry) in list)
                _seen[name] = entry.Seen;
        }
        return new CcNetworks([.. list.Values.Select(v => v.Network).OrderByDescending(n => n.Connected).ThenByDescending(n => n.Signal)]);
    });

    private static bool Better(CcNetwork a, CcNetwork b) =>
        a.Connected != b.Connected ? a.Connected : a.Saved != b.Saved ? a.Saved : a.Signal > b.Signal;

    public Task<bool> ConnectAsync(CcNetwork network, string? password)
    {
        lock (_joining)
        {
            if (_join is { IsCompleted: false } pending)
            {
                // One join per interface: a second press on the same network waits for the first; another network's is
                // declined until it's done, so it never reports the first one's result as its own.
                return _joiningName == network.Name ? pending : Task.FromResult(false);
            }
            _joiningName = network.Name;
            return _join = Task.Run(() => JoinAsync(network, password));
        }
    }

    private async Task<bool> JoinAsync(CcNetwork network, string? password)
    {
        Seen? seen;
        lock (_seen)
            seen = _seen.GetValueOrDefault(network.Name);
        if (seen is null)
            return false;
        using var client = _open();
        if (client?.Interface is not { } iface)
            return false;
        string? profile = seen.Profile;
        bool made = false;
        if (profile is null)
        {
            if (Profiles.Xml(network.Name, seen.Ssid, seen.Auth, seen.Cipher, password) is not { } xml)
                return false; // WEP, enterprise and the like: Network settings handles those
            switch (client.AddProfile(iface, xml))
            {
                case WlanProfileWrite.Made:
                    made = true;
                    break;
                case WlanProfileWrite.Exists:
                    break; // saved since the scan: joined with it, and kept whatever happens
                default:
                    return false;
            }
            profile = network.Name;
        }
        if (!client.Connect(iface, profile))
        {
            if (made)
                client.DeleteProfile(iface, profile);
            return false;
        }
        // The connection settles later: watch for it (a wrong password never connects).
        for (int i = 0; i < 30; i++)
        {
            await _delay(TimeSpan.FromMilliseconds(500));
            if (client.ConnectedSsid(iface) == network.Name)
                return true;
        }
        if (made)
            client.DeleteProfile(iface, profile);
        return false;
    }

    /// <summary>A WLAN client handle, the first interface, and the calls Control Center makes.</summary>
    private sealed class Client : IWlanClient
    {
        private readonly nint _handle;
        public Guid? Interface { get; }

        private Client(nint handle, Guid? iface) => (_handle, Interface) = (handle, iface);

        public static Client? Open()
        {
            if (WlanOpenHandle(2, 0, out _, out nint handle) != 0)
                return null;
            Guid? first = null;
            if (WlanEnumInterfaces(handle, 0, out nint list) == 0)
            {
                try
                {
                    if (Marshal.ReadInt32(list) > 0)
                        first = Marshal.PtrToStructure<Guid>(list + 8);
                }
                finally { WlanFreeMemory(list); }
            }
            return new Client(handle, first);
        }

        public void Scan(Guid iface) => WlanScan(_handle, ref iface, 0, 0, 0);

        public (List<WlanNetwork> Networks, bool Denied) Available(Guid iface)
        {
            var networks = new List<WlanNetwork>();
            int result = WlanGetAvailableNetworkList(_handle, ref iface, 0, 0, out nint list);
            if (result == AccessDenied)
                return (networks, true);
            if (result != 0)
                return (networks, false);
            try
            {
                int count = Marshal.ReadInt32(list);
                for (int i = 0; i < count; i++)
                {
                    nint at = list + 8 + i * 628;
                    string profile = Marshal.PtrToStringUni(at, 256).TrimEnd('\0');
                    int length = Math.Clamp(Marshal.ReadInt32(at + 512), 0, 32);
                    var ssid = new byte[length];
                    Marshal.Copy(at + 516, ssid, 0, length);
                    networks.Add(new WlanNetwork(profile, ssid, (uint)Marshal.ReadInt32(at + 604), Marshal.ReadInt32(at + 608) != 0,
                        (uint)Marshal.ReadInt32(at + 612), (uint)Marshal.ReadInt32(at + 616), (uint)Marshal.ReadInt32(at + 620)));
                }
            }
            finally { WlanFreeMemory(list); }
            return (networks, false);
        }

        /// <summary>The SSID the interface is connected to, or null (or when Windows won't say without location access).</summary>
        public string? ConnectedSsid(Guid iface)
        {
            if (WlanQueryInterface(_handle, ref iface, 7 /* current connection */, 0, out _, out nint data, 0) != 0)
                return null;
            try
            {
                if (Marshal.ReadInt32(data) != 1 /* connected */)
                    return null;
                int length = Math.Clamp(Marshal.ReadInt32(data + 520), 0, 32);
                var ssid = new byte[length];
                Marshal.Copy(data + 524, ssid, 0, length);
                return length == 0 ? null : System.Text.Encoding.UTF8.GetString(ssid);
            }
            finally { WlanFreeMemory(data); }
        }

        public WlanProfileWrite AddProfile(Guid iface, string xml) => WlanSetProfile(_handle, ref iface, 0, xml, null, false, 0, out _) switch
        {
            0 => WlanProfileWrite.Made,
            183 => WlanProfileWrite.Exists, // ERROR_ALREADY_EXISTS: overwrite is off
            _ => WlanProfileWrite.Failed,
        };

        public void DeleteProfile(Guid iface, string name) => WlanDeleteProfile(_handle, ref iface, name, 0);

        public bool Connect(Guid iface, string profile)
        {
            var parameters = new ConnectionParameters { Mode = 0, Profile = profile, BssType = 1 };
            return WlanConnect(_handle, ref iface, ref parameters, 0) == 0;
        }

        public void Dispose() => WlanCloseHandle(_handle, 0);
    }


    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ConnectionParameters
    {
        public int Mode;
        [MarshalAs(UnmanagedType.LPWStr)] public string Profile;
        public nint Ssid, Bssids;
        public int BssType;
        public uint Flags;
    }

    [DllImport("wlanapi.dll")] private static extern int WlanOpenHandle(uint version, nint reserved, out uint negotiated, out nint handle);
    [DllImport("wlanapi.dll")] private static extern int WlanCloseHandle(nint handle, nint reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanEnumInterfaces(nint handle, nint reserved, out nint list);
    [DllImport("wlanapi.dll")] private static extern int WlanScan(nint handle, ref Guid iface, nint ssid, nint ie, nint reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanGetAvailableNetworkList(nint handle, ref Guid iface, uint flags, nint reserved, out nint list);
    [DllImport("wlanapi.dll")] private static extern int WlanQueryInterface(nint handle, ref Guid iface, int opcode, nint reserved, out uint size, out nint data, nint type);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] private static extern int WlanSetProfile(nint handle, ref Guid iface, uint flags, string xml, string? security, bool overwrite, nint reserved, out uint reason);
    [DllImport("wlanapi.dll", CharSet = CharSet.Unicode)] private static extern int WlanDeleteProfile(nint handle, ref Guid iface, string name, nint reserved);
    [DllImport("wlanapi.dll")] private static extern int WlanConnect(nint handle, ref Guid iface, ref ConnectionParameters parameters, nint reserved);
    [DllImport("wlanapi.dll")] private static extern void WlanFreeMemory(nint memory);
}

/// <summary>WLAN profile XML for a new network, from what the list read of its security. Pure and tested.</summary>
public static class Profiles
{
    // DOT11_AUTH_ALGORITHM and DOT11_CIPHER_ALGORITHM values.
    public const uint Open = 1, WpaPsk = 4, Rsna = 6, RsnaPsk = 7, Wpa3Sae = 9, Wpa3Ent = 8, OweAuth = 10;
    public const uint CipherNone = 0, Tkip = 2, Ccmp = 4, Gcmp = 0x08, Wep = 0x101;

    /// <summary>
    /// The profile, or null for security this list doesn't set up (WEP, enterprise): Network settings handles those. A
    /// secured network needs <paramref name="password"/>, 8 to 63 characters or 64 hex digits.
    /// </summary>
    public static string? Xml(string name, byte[] ssid, uint auth, uint cipher, string? password)
    {
        (string Auth, string Encryption)? security = auth switch
        {
            Open when cipher == CipherNone => ("open", "none"),
            OweAuth => ("OWE", "AES"),
            RsnaPsk => ("WPA2PSK", cipher == Tkip ? "TKIP" : "AES"),
            WpaPsk => ("WPAPSK", cipher == Tkip ? "TKIP" : "AES"),
            Wpa3Sae => ("WPA3SAE", "AES"),
            _ => null,
        };
        if (security is not { } s)
            return null;
        bool secured = s.Auth is not ("open" or "OWE");
        if (secured && (password is null || !ValidKey(password)))
            return null;
        string hex = Convert.ToHexString(ssid);
        string key = !secured ? "" : $"""
                    <sharedKey>
                        <keyType>{(password!.Length == 64 ? "networkKey" : "passPhrase")}</keyType>
                        <protected>false</protected>
                        <keyMaterial>{Escape(password)}</keyMaterial>
                    </sharedKey>
            """;
        return $"""
            <?xml version="1.0"?>
            <WLANProfile xmlns="http://www.microsoft.com/networking/WLAN/profile/v1">
                <name>{Escape(name)}</name>
                <SSIDConfig><SSID><hex>{hex}</hex><name>{Escape(name)}</name></SSID></SSIDConfig>
                <connectionType>ESS</connectionType>
                <connectionMode>auto</connectionMode>
                <MSM>
                    <security>
                        <authEncryption>
                            <authentication>{s.Auth}</authentication>
                            <encryption>{s.Encryption}</encryption>
                            <useOneX>false</useOneX>
                        </authEncryption>
            {key}
                    </security>
                </MSM>
            </WLANProfile>
            """;
    }

    /// <summary>A WPA passphrase (8 to 63 printable ASCII) or a 64-hex-digit key.</summary>
    public static bool ValidKey(string password) =>
        (password.Length is >= 8 and <= 63 && password.All(c => c is >= ' ' and <= '~'))
        || (password.Length == 64 && password.All(Uri.IsHexDigit));

    private static string Escape(string text) => System.Security.SecurityElement.Escape(text) ?? "";
}
