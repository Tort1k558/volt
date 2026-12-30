namespace Volt.Core.Analysis;

/// <summary>
/// Whose driver a file is. "rtwlane.sys" says nothing to people, "Realtek, Wi-Fi" does. Works also for a driver that has been
/// removed since the crash, and where the file calls itself "NDIS Driver 65535".
/// </summary>
public static class KnownDrivers
{
    /// <summary>Beginning of the file name, maker or program, and what it is for ("drv.kind.&lt;kind&gt;").</summary>
    private static readonly (string Start, string Maker, string Kind)[] All =
    [
        ("rtwlan", "Realtek", "wifi"), ("rtl8192", "Realtek", "wifi"), ("rtl8821", "Realtek", "wifi"), ("rt640x", "Realtek", "lan"), ("rt68cx", "Realtek", "lan"), ("rtcx21", "Realtek", "lan"), ("rtkvhd", "Realtek", "sound"), ("rtkbt", "Realtek", "bluetooth"),
        ("netwtw", "Intel", "wifi"), ("netwbw", "Intel", "wifi"), ("netwew", "Intel", "wifi"), ("ibtusb", "Intel", "bluetooth"), ("e1d", "Intel", "lan"), ("e1r", "Intel", "lan"), ("e1i", "Intel", "lan"), ("e2f", "Intel", "lan"), ("e2e", "Intel", "lan"),
        ("igdkmd", "Intel", "graphics"), ("igfx", "Intel", "graphics"), ("iastor", "Intel Rapid Storage", "storage"), ("intcdaud", "Intel", "sound"), ("intcaudio", "Intel", "sound"),
        ("qcamain", "Qualcomm", "wifi"), ("athw", "Qualcomm Atheros", "wifi"), ("athr", "Qualcomm Atheros", "wifi"), ("mtkwl", "MediaTek", "wifi"), ("mtkbt", "MediaTek", "bluetooth"), ("bcmwl", "Broadcom", "wifi"),
        ("nvlddmkm", "NVIDIA", "graphics"), ("nvhda", "NVIDIA", "sound"), ("nvstor", "NVIDIA", "storage"), ("amdkmdag", "AMD", "graphics"), ("amdkmpfd", "AMD", "graphics"), ("atikmdag", "AMD", "graphics"), ("atikmpag", "AMD", "graphics"), ("atihdw", "AMD", "sound"), ("amdhdaud", "AMD", "sound"),
        ("rcraid", "AMD RAID", "storage"), ("secnvme", "Samsung", "storage"), ("asmtxhci", "ASMedia", "usb"), ("asstahci", "ASMedia", "storage"),
        ("vgk", "Riot Vanguard", "anticheat"), ("easyanticheat", "Easy Anti-Cheat", "anticheat"), ("bedaisy", "BattlEye", "anticheat"), ("faceit", "FACEIT", "anticheat"),
        ("asw", "Avast / AVG", "antivirus"), ("klif", "Kaspersky", "antivirus"), ("kneps", "Kaspersky", "antivirus"), ("klwtp", "Kaspersky", "antivirus"), ("eamonm", "ESET", "antivirus"), ("epfw", "ESET", "antivirus"), ("ehdrv", "ESET", "antivirus"), ("mbam", "Malwarebytes", "antivirus"), ("mwac", "Malwarebytes", "antivirus"), ("farflt", "Malwarebytes", "antivirus"),
        ("tap0901", "OpenVPN", "vpn"), ("ovpn-dco", "OpenVPN", "vpn"), ("wintun", "Wintun (WireGuard)", "vpn"), ("wireguard", "WireGuard", "vpn"), ("windivert", "WinDivert", "netfilter"),
        ("vbox", "VirtualBox", "vm"), ("vmx86", "VMware", "vm"), ("vmnet", "VMware", "vm"),
        ("rtcore", "MSI Afterburner", "tool"), ("winring0", "WinRing0", "tool"), ("pawnio", "PawnIO", "tool"), ("cpuz", "CPU-Z", "tool"), ("hwinfo", "HWiNFO", "tool"), ("alsysio", "Core Temp", "tool"), ("amdryzenmaster", "AMD Ryzen Master", "tool"), ("asio", "ASUS", "tool"), ("gdrv", "Gigabyte", "tool"), ("ntiolib", "MSI", "tool"), ("eneio", "ENE", "tool"),
        ("rzdev", "Razer", "peripheral"), ("rzudd", "Razer", "peripheral"), ("lgbusenum", "Logitech", "peripheral"), ("lghub", "Logitech", "peripheral"), ("corsairvbus", "Corsair", "peripheral"), ("vigembus", "ViGEmBus", "peripheral"), ("scpvbus", "ScpToolkit", "peripheral"),
        ("steamstreaming", "Steam", "sound"), ("vbaudio", "VB-Audio", "sound"),
    ];

    /// <summary>Null when the file is not known; then its own description has to do.</summary>
    public static (string Maker, string Kind)? Of(string file)
    {
        foreach (var d in All)
            if (file.StartsWith(d.Start, StringComparison.OrdinalIgnoreCase)) return (d.Maker, d.Kind);
        return null;
    }

    public static IEnumerable<string> Kinds => All.Select(d => d.Kind).Distinct();
}
