using System.IO.Compression;
using System.Text.RegularExpressions;

namespace Volt.Windows.Inventory;

/// <summary>What a device is, found out from its codes.</summary>
/// <param name="Kind">Text key behind "drivers.kind."; "" when the codes do not tell.</param>
public sealed record DeviceIdentity(string Maker, string Model, string Kind)
{
    public static readonly DeviceIdentity None = new("", "", "");
    public bool Known => Maker.Length + Model.Length + Kind.Length > 0;
    /// <summary>The name of the maker is not said twice: "Intel Corporation", "Intel Wireless".</summary>
    public string Name => Model.Length == 0 ? Maker : Maker.Length == 0 || Model.StartsWith(Maker.Split(' ')[0], StringComparison.OrdinalIgnoreCase) ? Model : $"{Maker}: {Model}";
}

/// <summary>
/// Names for devices that Windows has no driver for and therefore no name either. Makers and models come from the lists of the PCI ID and
/// the USB ID project, which are shipped with Volt; nobody is asked.
/// </summary>
public sealed partial class DeviceNames
{
    public static readonly Lazy<DeviceNames> Default = new(() => new(Path.Combine(AppContext.BaseDirectory, "Catalog", "devices.gz")));
    /// <summary>"P8086", "P8086:A0E8", "U046D", "U046D:C52B".</summary>
    private readonly Dictionary<string, string> _names = new(StringComparer.Ordinal);

    public DeviceNames(string path)
    {
        try
        {
            if (!File.Exists(path)) return;
            using var reader = new StreamReader(new GZipStream(File.OpenRead(path), CompressionMode.Decompress));
            string maker = "";
            while (reader.ReadLine() is { } line)
            {
                if (line.Length < 6) continue;
                if (line[0] == '\t') _names[maker + ":" + line[1..5]] = line[6..];
                else _names[maker = line[..5]] = line[6..];
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException) { /* then the codes have to do */ }
    }

    public int Count => _names.Count;

    [GeneratedRegex(@"^(?:PCI\\VEN|HDAUDIO\\FUNC_\d+&VEN)_([0-9A-F]{4})&DEV_([0-9A-F]{4})", RegexOptions.IgnoreCase)] private static partial Regex Pci();
    [GeneratedRegex(@"^USB\\VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase)] private static partial Regex Usb();
    [GeneratedRegex(@"[\\&]CC_([0-9A-F]{4})", RegexOptions.IgnoreCase)] private static partial Regex PciClass();
    [GeneratedRegex(@"^USB\\Class_([0-9A-F]{2})(?:&SubClass_([0-9A-F]{2}))?(?:&Prot_([0-9A-F]{2}))?", RegexOptions.IgnoreCase)] private static partial Regex UsbClass();
    [GeneratedRegex(@"^ACPI\\(?:VEN_([A-Z0-9]{3,4})&DEV_([0-9A-F]{4})|([A-Z0-9]{7,8}))", RegexOptions.IgnoreCase)] private static partial Regex Acpi();

    /// <summary>
    /// Devices inside of the board that Windows often calls unknown. They have no entry in the two lists; what they are stands in the
    /// drivers of Linux for them (drivers/platform/x86, drivers/thermal, drivers/pinctrl, drivers/char/tpm).
    /// </summary>
    private static readonly Dictionary<string, (string Maker, string Kind)> Board = new(StringComparer.OrdinalIgnoreCase)
    {
        ["INT33A0"] = ("Intel", "smartconnect"), ["INT3400"] = ("Intel", "thermal"), ["INTC1040"] = ("Intel", "thermal"), ["INTC1041"] = ("Intel", "thermal"), ["INTC1042"] = ("Intel", "thermal"), ["INTC1068"] = ("Intel", "thermal"),
        ["INT33D5"] = ("Intel", "hotkeys"), ["INTC1051"] = ("Intel", "hotkeys"), ["INTC1054"] = ("Intel", "hotkeys"), ["INTC1070"] = ("Intel", "hotkeys"), ["INT33D6"] = ("Intel", "hotkeys"),
        ["HPQ0004"] = ("HP", "fallsensor"), ["HPQ6000"] = ("HP", "fallsensor"), ["HPQ6007"] = ("HP", "fallsensor"), ["VPC2004"] = ("Lenovo", "hotkeys"), ["ATK0110"] = ("ASUS", "boardsensors"),
        ["MSFT0101"] = ("", "tpm"), ["AMDI0030"] = ("AMD", "gpio"), ["AMDI0031"] = ("AMD", "gpio"), ["AMDI0010"] = ("AMD", "i2c"),
        ["AMDI0005"] = ("AMD", "powermanager"), ["AMDI0006"] = ("AMD", "powermanager"), ["AMDI0007"] = ("AMD", "powermanager"), ["AMDI0008"] = ("AMD", "powermanager"), ["AMDI0009"] = ("AMD", "powermanager"),
    };

    /// <summary>By the class every PCI device has to tell: the kind of work it does, whoever made it.</summary>
    private static string KindOfPci(string code, string vendor) => code.ToUpperInvariant() switch
    {
        // Three classes that say little: 0480 is the sound chip of AMD and the camera of Intel, 1180 and 0780 are anything.
        "0480" => vendor == "1022" ? "audio" : "media", "1180" => vendor == "8086" ? "thermal" : "", "0780" when vendor != "8086" => "", "0700" when vendor != "8086" => "serial",
        "0280" => "wifi", "0403" or "0401" => "audio", "0C03" => "usb", "0C05" => "smbus", "0700" or "0780" => "chipsetlink", "0805" => "cardreader",
        ['0', '1', ..] => "storage", ['0', '2', ..] => "network", ['0', '3', ..] => "graphics", ['0', '4', ..] => "media", ['0', '5' or '6' or '8', ..] or "0C80" => "chipset",
        ['0', 'D', ..] => "wifi", ['1', '0', ..] => "crypto", ['1', '2', ..] => "accelerator", _ => "",
    };

    private static string KindOfUsb(string code, string sub, string protocol) => code.ToUpperInvariant() switch
    {
        // Serial ports and network adapters share a class, and so do Bluetooth and a phone that shares its connection.
        "02" => sub.ToUpperInvariant() switch { "" or "02" => "serial", "06" or "0C" or "0D" or "0E" => "network", _ => "" },
        "E0" => (sub, protocol) switch { ("" or "01", "" or "01") => "bluetooth", ("01", "03") => "network", _ => "" },
        "01" => "audio", "0A" => "serial", "03" => "input", "06" => "camera", "07" => "printer", "08" => "storage", "0B" => "smartcard", "0E" => "camera", _ => "",
    };

    [GeneratedRegex(@"(?:,? (?:Inc|Corp|Corporation|Incorporated|Co|Ltd|LLC|GmbH|AG|S\.A|Limited|International|Semiconductor)\b\.?,?)+$", RegexOptions.IgnoreCase)] private static partial Regex Legal();
    /// <summary>"Logitech, Inc." is called Logitech by everybody.</summary>
    private string MakerOf(string key) => _names.TryGetValue(key, out string? full) ? Legal().Replace(full, "") is { Length: > 1 } name ? name : full : "";

    /// <param name="ids">Hardware and compatible IDs, the most exact first.</param>
    /// <param name="ownName">What a USB device calls itself; it knows better than any list.</param>
    public DeviceIdentity Of(IReadOnlyList<string> ids, string ownName = "")
    {
        string First(Regex pattern) => ids.Select(i => pattern.Match(i)).FirstOrDefault(m => m.Success)?.Groups[1].Value ?? "";
        foreach (string id in ids)
        {
            if (Pci().Match(id) is { Success: true } p)
            {
                string maker = "P" + p.Groups[1].Value.ToUpperInvariant();
                // The list is one of cards. Sound chips have numbers of their own, which there mean something else.
                if (id.StartsWith("HDAUDIO", StringComparison.OrdinalIgnoreCase)) return new(MakerOf(maker), "", "audio");
                return new(MakerOf(maker), _names.GetValueOrDefault(maker + ":" + p.Groups[2].Value.ToUpperInvariant(), ""), KindOfPci(First(PciClass()), maker[1..]));
            }
            if (Usb().Match(id) is { Success: true } u)
            {
                string maker = "U" + u.Groups[1].Value.ToUpperInvariant();
                return new(MakerOf(maker), ownName.Length > 0 ? ownName : _names.GetValueOrDefault(maker + ":" + u.Groups[2].Value.ToUpperInvariant(), ""), ids.Select(i => UsbClass().Match(i)).FirstOrDefault(m => m.Success) is { } c ? KindOfUsb(c.Groups[1].Value, c.Groups[2].Value, c.Groups[3].Value) : "");
            }
            if (Acpi().Match(id) is { Success: true } a && Board.TryGetValue(a.Groups[3].Success ? a.Groups[3].Value : a.Groups[1].Value + a.Groups[2].Value, out var board)) return new(board.Maker, "", board.Kind);
        }
        return ids.Any(i => i.StartsWith(@"ACPI\", StringComparison.OrdinalIgnoreCase)) ? new("", "", "board") : DeviceIdentity.None;
    }

    /// <summary>Under which word its driver is found on the page of the maker: text key behind "drivers.look.".</summary>
    public static string PackageOf(DeviceIdentity d, IReadOnlyList<string> ids) => d.Kind switch
    {
        "network" => "network", "wifi" or "bluetooth" => "wifi", "graphics" => "graphics", "audio" => "audio", "cardreader" or "smartcard" => "cardreader", "hotkeys" => "hotkeys",
        _ when ids.Any(i => i.StartsWith(@"USB\", StringComparison.OrdinalIgnoreCase)) => "usb",
        _ when ids.Any(i => i.StartsWith(@"PCI\", StringComparison.OrdinalIgnoreCase) || i.StartsWith(@"ACPI\", StringComparison.OrdinalIgnoreCase)) => "chipset",
        _ => "other",
    };
}
