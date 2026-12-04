// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

namespace Chippi.Features.CommandBar.Search;

/// <summary>One page of Windows Settings: its name as Settings shows it, more words to find it by, and its ms-settings: address.</summary>
public sealed record SettingsPage(string Name, string Words, string Uri)
{
    /// <summary>Where Settings keeps it ("Accessibility"): Spotlight's second column.</summary>
    public string Section { get; init; } = "Windows Settings";
}

/// <summary>The Windows 11 Settings pages the Command bar finds ("Bluetooth & devices", "Display", "Default apps").</summary>
public static class SettingsPages
{
    public static IReadOnlyList<SettingsPage> All { get; } =
    [
        // System
        new("Display", "screen monitor resolution brightness scale hdr refresh", "ms-settings:display") { Section = "System" },
        new("Night light", "blue light warm", "ms-settings:nightlight") { Section = "System" },
        new("Sound", "audio speakers output input microphone", "ms-settings:sound") { Section = "System" },
        new("Volume mixer", "app volume sound", "ms-settings:apps-volume") { Section = "System" },
        new("Notifications", "do not disturb alerts", "ms-settings:notifications") { Section = "System" },
        new("Power & battery", "sleep power mode battery saver", "ms-settings:powersleep") { Section = "System" },
        new("Storage", "disk space storage sense cleanup drives", "ms-settings:storagesense") { Section = "System" },
        new("Nearby sharing", "share", "ms-settings:crossdevice") { Section = "System" },
        new("Multitasking", "snap windows alt tab desktops", "ms-settings:multitasking") { Section = "System" },
        new("Activation", "product key license", "ms-settings:activation") { Section = "System" },
        new("Troubleshoot", "fix problems", "ms-settings:troubleshoot") { Section = "System" },
        new("Recovery", "reset this pc restart advanced startup", "ms-settings:recovery") { Section = "System" },
        new("Projecting to this PC", "miracast wireless display", "ms-settings:project") { Section = "System" },
        new("Remote Desktop", "rdp", "ms-settings:remotedesktop") { Section = "System" },
        new("Clipboard", "clipboard history", "ms-settings:clipboard") { Section = "System" },
        new("About", "pc name device specifications system info windows version", "ms-settings:about") { Section = "System" },
        new("Optional features", "add features", "ms-settings:optionalfeatures") { Section = "System" },
        // Bluetooth & devices
        new("Bluetooth & devices", "bluetooth pair devices", "ms-settings:bluetooth") { Section = "Bluetooth & devices" },
        new("Printers & scanners", "printer scanner print", "ms-settings:printers") { Section = "Bluetooth & devices" },
        new("Mouse", "pointer cursor scroll", "ms-settings:mousetouchpad") { Section = "Bluetooth & devices" },
        new("Touchpad", "gestures trackpad", "ms-settings:devices-touchpad") { Section = "Bluetooth & devices" },
        new("Pen & Windows Ink", "pen stylus", "ms-settings:pen") { Section = "Bluetooth & devices" },
        new("AutoPlay", "autoplay removable", "ms-settings:autoplay") { Section = "Bluetooth & devices" },
        new("USB", "usb notifications", "ms-settings:usb") { Section = "Bluetooth & devices" },
        new("Cameras", "webcam camera", "ms-settings:camera") { Section = "Bluetooth & devices" },
        new("Mobile devices", "phone link android", "ms-settings:mobile-devices") { Section = "Bluetooth & devices" },
        // Network & internet
        new("Network & internet", "network internet connection", "ms-settings:network") { Section = "Network & internet" },
        new("Wi-Fi", "wifi wireless network", "ms-settings:network-wifi") { Section = "Network & internet" },
        new("Ethernet", "wired network cable", "ms-settings:network-ethernet") { Section = "Network & internet" },
        new("VPN", "vpn private network", "ms-settings:network-vpn") { Section = "Network & internet" },
        new("Mobile hotspot", "hotspot tethering share connection", "ms-settings:network-mobilehotspot") { Section = "Network & internet" },
        new("Airplane mode", "flight mode", "ms-settings:network-airplanemode") { Section = "Network & internet" },
        new("Proxy", "proxy server", "ms-settings:network-proxy") { Section = "Network & internet" },
        new("Advanced network settings", "adapters network reset", "ms-settings:network-advancedsettings") { Section = "Network & internet" },
        // Personalization
        new("Personalization", "personalize appearance", "ms-settings:personalization") { Section = "Personalization" },
        new("Background", "wallpaper desktop picture", "ms-settings:personalization-background") { Section = "Personalization" },
        new("Colors", "dark mode light mode accent color theme transparency", "ms-settings:colors") { Section = "Personalization" },
        new("Themes", "theme", "ms-settings:themes") { Section = "Personalization" },
        new("Lock screen", "lock screen picture", "ms-settings:lockscreen") { Section = "Personalization" },
        new("Start", "start menu", "ms-settings:personalization-start") { Section = "Personalization" },
        new("Taskbar", "taskbar icons system tray", "ms-settings:taskbar") { Section = "Personalization" },
        new("Fonts", "font typeface", "ms-settings:fonts") { Section = "Personalization" },
        new("Text input", "touch keyboard emoji", "ms-settings:personalization-textinput") { Section = "Personalization" },
        // Apps
        new("Installed apps", "uninstall programs apps features", "ms-settings:appsfeatures") { Section = "Apps" },
        new("Default apps", "default browser open with file types", "ms-settings:defaultapps") { Section = "Apps" },
        new("Startup apps", "startup login", "ms-settings:startupapps") { Section = "Apps" },
        new("Offline maps", "maps", "ms-settings:maps") { Section = "Apps" },
        new("Apps for websites", "links", "ms-settings:appsforwebsites") { Section = "Apps" },
        new("Video playback", "video hdr", "ms-settings:videoplayback") { Section = "Apps" },
        // Accounts
        new("Your info", "account microsoft account picture", "ms-settings:yourinfo") { Section = "Accounts" },
        new("Email & accounts", "email accounts", "ms-settings:emailandaccounts") { Section = "Accounts" },
        new("Sign-in options", "password pin windows hello fingerprint face", "ms-settings:signinoptions") { Section = "Accounts" },
        new("Family", "family kids", "ms-settings:family-group") { Section = "Accounts" },
        new("Other users", "users accounts", "ms-settings:otherusers") { Section = "Accounts" },
        new("Windows Backup", "backup onedrive", "ms-settings:backup") { Section = "Accounts" },
        new("Access work or school", "work school organization", "ms-settings:workplace") { Section = "Accounts" },
        // Time & language
        new("Date & time", "clock time zone", "ms-settings:dateandtime") { Section = "Time & language" },
        new("Language & region", "language region keyboard layout format", "ms-settings:regionlanguage") { Section = "Time & language" },
        new("Typing", "autocorrect spelling suggestions", "ms-settings:typing") { Section = "Time & language" },
        new("Speech", "voice speech recognition", "ms-settings:speech") { Section = "Time & language" },
        // Gaming
        new("Game Mode", "gaming games", "ms-settings:gaming-gamemode") { Section = "Gaming" },
        new("Game Bar", "xbox game bar gaming", "ms-settings:gaming-gamebar") { Section = "Gaming" },
        new("Captures", "game recording clips", "ms-settings:gaming-gamedvr") { Section = "Gaming" },
        // Accessibility
        new("Accessibility", "ease of access", "ms-settings:easeofaccess") { Section = "Accessibility" },
        new("Text size", "bigger text font size", "ms-settings:easeofaccess-display") { Section = "Accessibility" },
        new("Visual effects", "animation effects transparency scrollbars", "ms-settings:easeofaccess-visualeffects") { Section = "Accessibility" },
        new("Mouse pointer and touch", "cursor size pointer color", "ms-settings:easeofaccess-mousepointer") { Section = "Accessibility" },
        new("Text cursor", "caret indicator", "ms-settings:easeofaccess-cursor") { Section = "Accessibility" },
        new("Magnifier", "zoom", "ms-settings:easeofaccess-magnifier") { Section = "Accessibility" },
        new("Color filters", "colorblind grayscale", "ms-settings:easeofaccess-colorfilter") { Section = "Accessibility" },
        new("Contrast themes", "high contrast", "ms-settings:easeofaccess-highcontrast") { Section = "Accessibility" },
        new("Narrator", "screen reader", "ms-settings:easeofaccess-narrator") { Section = "Accessibility" },
        new("Captions", "subtitles live captions", "ms-settings:easeofaccess-closedcaptioning") { Section = "Accessibility" },
        new("Keyboard", "sticky keys on-screen keyboard filter keys", "ms-settings:easeofaccess-keyboard") { Section = "Accessibility" },
        // Privacy & security
        new("Privacy & security", "privacy permissions", "ms-settings:privacy") { Section = "Privacy & security" },
        new("Windows Security", "defender antivirus firewall", "ms-settings:windowsdefender") { Section = "Privacy & security" },
        new("Find my device", "lost", "ms-settings:findmydevice") { Section = "Privacy & security" },
        new("Device encryption", "bitlocker", "ms-settings:deviceencryption") { Section = "Privacy & security" },
        new("For developers", "developer mode", "ms-settings:developers") { Section = "Privacy & security" },
        new("Location", "gps location privacy", "ms-settings:privacy-location") { Section = "Privacy & security" },
        new("Camera privacy", "webcam permissions", "ms-settings:privacy-webcam") { Section = "Privacy & security" },
        new("Microphone privacy", "mic permissions", "ms-settings:privacy-microphone") { Section = "Privacy & security" },
        new("Diagnostics & feedback", "telemetry", "ms-settings:privacy-feedback") { Section = "Privacy & security" },
        new("Activity history", "timeline", "ms-settings:privacy-activityhistory") { Section = "Privacy & security" },
        new("Search permissions", "safe search", "ms-settings:search-permissions") { Section = "Privacy & security" },
        new("Searching Windows", "indexing index search locations", "ms-settings:cortana-windowssearch") { Section = "Privacy & security" },
        // Windows Update
        new("Windows Update", "updates patches", "ms-settings:windowsupdate") { Section = "Windows Update" },
        new("Update history", "updates installed", "ms-settings:windowsupdate-history") { Section = "Windows Update" },
        new("Advanced options", "windows update active hours", "ms-settings:windowsupdate-options") { Section = "Windows Update" },
        new("Delivery Optimization", "update bandwidth", "ms-settings:delivery-optimization") { Section = "Windows Update" },
        new("Windows Insider Program", "insider preview", "ms-settings:windowsinsider") { Section = "Windows Update" },
    ];

    private static readonly Lazy<Dictionary<string, string>> Sections = new(() =>
        All.GroupBy(p => p.Uri, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.First().Section, StringComparer.Ordinal));

    /// <summary>The section of the page at <paramref name="uri"/>, or "Windows Settings".</summary>
    public static string SectionOf(string uri) => Sections.Value.GetValueOrDefault(uri) ?? "Windows Settings";
}
