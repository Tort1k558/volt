using System.Management;

namespace Volt.Windows.Inventory;

/// <summary>Who made this PC, for the drivers only its maker has. A PC put together by hand has the maker of its board.</summary>
/// <param name="Model">What to type into the search of that page.</param>
/// <param name="Page">Its page for drivers; "" when Volt knows none.</param>
public sealed record PcMaker(string Name, string Model, string Page)
{
    private static readonly (string Word, string Name, string Page)[] Known =
    [
        ("lenovo", "Lenovo", "https://pcsupport.lenovo.com"), ("dell", "Dell", "https://www.dell.com/support/home"), ("alienware", "Dell", "https://www.dell.com/support/home"),
        ("hewlett", "HP", "https://support.hp.com/drivers"), ("hp", "HP", "https://support.hp.com/drivers"), ("asustek", "ASUS", "https://www.asus.com/support/download-center/"), ("asus", "ASUS", "https://www.asus.com/support/download-center/"),
        ("acer", "Acer", "https://www.acer.com/support"), ("micro-star", "MSI", "https://www.msi.com/support/download"), ("msi", "MSI", "https://www.msi.com/support/download"),
        ("gigabyte", "Gigabyte", "https://www.gigabyte.com/Support"), ("asrock", "ASRock", "https://www.asrock.com/support/index.asp"), ("samsung", "Samsung", "https://www.samsung.com/us/support/downloads/"),
        ("huawei", "Huawei", "https://consumer.huawei.com/en/support/"), ("framework", "Framework", "https://frame.work/support"), ("dynabook", "Dynabook", "https://support.dynabook.com/drivers"), ("toshiba", "Dynabook", "https://support.dynabook.com/drivers"),
    ];

    /// <summary>What boards say when nobody has filled it in.</summary>
    /// <summary>What a maker has left empty is not shown as an answer: "None" is no part number and no socket.</summary>
    internal static string Told(string s) => Blank(s) ? "" : s.Trim();

    private static bool Blank(string s) => s.Trim() is "" or "None" or "INVALID" || new[] { "system manufacturer", "system product", "to be filled", "default string", "not applicable", "o.e.m" }.Any(w => s.Contains(w, StringComparison.OrdinalIgnoreCase));

    public static PcMaker? Of(string maker, string model, string boardMaker, string board)
    {
        (string who, string what) = Blank(maker) || Blank(model) ? (boardMaker.Trim(), board.Trim()) : (maker.Trim(), model.Trim());
        if (Blank(who) || who.Contains("Microsoft", StringComparison.OrdinalIgnoreCase) && what.Contains("Virtual", StringComparison.OrdinalIgnoreCase)) return null;
        if (who.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) return new("Microsoft", what, "https://support.microsoft.com/surface");
        string first = who.Split(' ', ',')[0];
        // "HP" and "MSI" are short; they have to be the whole first word.
        foreach (var k in Known) if (k.Word.Length <= 4 ? first.Equals(k.Word, StringComparison.OrdinalIgnoreCase) : who.StartsWith(k.Word, StringComparison.OrdinalIgnoreCase)) return new(k.Name, Blank(what) ? "" : what, k.Page);
        return new(who, Blank(what) ? "" : what, "");
    }

    public static PcMaker? Read()
    {
        static (string, string) Ask(string query, string a, string b)
        {
            try
            {
                using var s = new ManagementObjectSearcher(@"\\.\root\cimv2", query);
                using var found = s.Get();
                foreach (var o in found) using (o) return (o[a]?.ToString() ?? "", o[b]?.ToString() ?? "");
            }
            catch (ManagementException) { /* not known then */ }
            return ("", "");
        }
        var (maker, model) = Ask("SELECT Manufacturer, Model FROM Win32_ComputerSystem", "Manufacturer", "Model");
        var (boardMaker, board) = Ask("SELECT Manufacturer, Product FROM Win32_BaseBoard", "Manufacturer", "Product");
        // Lenovo calls its laptops by a number there; people know the other name.
        if (maker.StartsWith("LENOVO", StringComparison.OrdinalIgnoreCase) && Ask("SELECT Version, Name FROM Win32_ComputerSystemProduct", "Version", "Name") is ({ Length: > 3 } spoken, _) && !Blank(spoken)) model = $"{spoken} ({model})";
        return Of(maker, model, boardMaker, board);
    }
}
