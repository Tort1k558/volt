using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Drivers;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"What is this unknown device, and what driver do I need?" (superuser.com/questions/42983, 1578087, 595224)</summary>
public class DeviceHelpTests
{
    private static readonly Lazy<DeviceNames> Names = new(() =>
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !File.Exists(Path.Combine(dir.FullName, "Volt.slnx"))) dir = dir.Parent;
        return new DeviceNames(Path.Combine(dir!.FullName, "src", "Volt.Desktop", "Catalog", "devices.gz"));
    });
    private static DriverEntry Device(string name, int code, params string[] ids) => new(name, "", "", "", "", true, code) { Ids = ids, Identity = Names.Value.Of(ids) };

    [Theory]
    [InlineData("Intel: Wi-Fi 6 AX201", "wifi", "wifi", @"PCI\VEN_8086&DEV_A0F0&SUBSYS_00748086&REV_20", @"PCI\VEN_8086&DEV_A0F0&CC_0280")]
    [InlineData("Realtek", "audio", "audio", @"HDAUDIO\FUNC_01&VEN_10EC&DEV_0256&SUBSYS_10280A25")]
    [InlineData("", "thermal", "chipset", @"ACPI\VEN_INT&DEV_3400", @"ACPI\INT3400")]
    [InlineData("", "board", "chipset", @"ACPI\ABCD1234")]
    [InlineData("", "", "other", @"ROOT\SOMETHING")]
    public void A_code_becomes_a_name_and_a_place_to_look(string name, string kind, string package, params string[] ids)
    {
        var d = Names.Value.Of(ids);
        Assert.StartsWith(name.Length > 0 ? name : d.Maker, d.Name);
        Assert.Equal((kind, package), (d.Kind, DeviceNames.PackageOf(d, ids)));
    }

    [Fact]
    public void A_maker_is_known_even_when_the_model_is_not()
    {
        var d = Names.Value.Of([@"PCI\VEN_8086&DEV_FFFE", @"PCI\VEN_8086&CC_0C0500"]);
        Assert.Equal(("Intel", "", "smbus"), (d.Maker, d.Model, d.Kind));
        Assert.Equal(DeviceIdentity.None, Names.Value.Of([@"PCI\VEN_FFF0&DEV_0001"]));
        Assert.Equal(DeviceIdentity.None, Names.Value.Of([]));
        Assert.Equal("Own name", Names.Value.Of([@"USB\VID_046D&PID_0825"], "Own name").Model); // what the device says itself goes first
        Assert.InRange(Names.Value.Count, 40_000, 100_000);
        Assert.Equal(DeviceIdentity.None, new DeviceNames("no such file").Of([@"PCI\VEN_8086&DEV_A0F0"])); // the list may be removed
    }

    [Fact]
    public void A_card_says_what_it_is_what_to_do_and_where()
    {
        var pc = new PcMaker("Lenovo", "ThinkPad E14", "https://pcsupport.lenovo.com");
        var wifi = new DriverCard(Device(@"PCI\VEN_8086&DEV_A0F0", 28, @"PCI\VEN_8086&DEV_A0F0", @"PCI\VEN_8086&DEV_A0F0&CC_0280"), pc);
        Assert.Contains("AX201", wifi.Title);
        Assert.Equal(Loc.T("drivers.kind.wifi"), wifi.What);
        Assert.Equal(Loc.T("drivers.do.28"), wifi.Todo);
        Assert.Contains("ThinkPad E14", wifi.Look);
        Assert.True(wifi.HasPage);
        // A webcam has a maker of its own, and the page of the laptop does not help.
        var camera = new DriverCard(Device("USB Camera", 43, @"USB\VID_046D&PID_0825", @"USB\Class_0E&SubClass_01"), pc);
        Assert.Equal("USB Camera", camera.Title);
        Assert.Contains("Logitech", camera.Look);
        Assert.False(camera.HasPage);
        Assert.DoesNotContain("..", camera.Look);
        Assert.Equal("Intel: " + Loc.T("drivers.kind.thermal"), new DriverCard(Device(@"ACPI\INT3400", 28, @"ACPI\INT3400"), pc).Title);
        // A restart is all it needs.
        Assert.False(new DriverCard(Device("Something", 14), pc).HasLook);
        Assert.Equal(Loc.T("drivers.do.other"), new DriverCard(Device("Something", 99), null).Todo);
        Assert.Contains(Loc.T("drivers.place.unknown"), new DriverCard(Device("Something", 28), null).Look);
        Assert.Equal(Loc.T("drivers.unknown"), new DriverCard(Device(@"VMBUS\{X}", 28), null).Title);
    }

    [Fact]
    public void Everything_that_can_be_said_has_words()
    {
        var loc = Loc.Instance.Localizer;
        string[] kinds = ["wifi", "audio", "usb", "smbus", "chipsetlink", "thermal", "cardreader", "storage", "network", "graphics", "media", "chipset", "crypto", "accelerator", "serial", "input", "camera", "printer", "smartcard", "bluetooth",
            "smartconnect", "hotkeys", "fallsensor", "boardsensors", "tpm", "gpio", "i2c", "powermanager", "board"];
        foreach (string k in kinds)
        {
            Assert.True(loc.Has("drivers.kind." + k), k);
            foreach (string id in new[] { @"PCI\X", @"USB\X", @"ROOT\X" }) Assert.True(loc.Has("drivers.look." + DeviceNames.PackageOf(new("", "", k), [id])));
        }
        foreach (int code in new[] { 1, 3, 10, 12, 14, 18, 19, 24, 28, 31, 32, 37, 38, 39, 43, 48, 52 }) Assert.True(loc.Has($"drivers.code.{code}") && loc.Has($"drivers.do.{code}"), $"{code}");
        foreach (string v in new[] { "missing", "broken", "newer", "windows", "mixed", "unknown", "firmware", "older" }) { Assert.True(loc.Has("drvupd.is." + v)); Assert.True(new OfferVerdict(v, null).Place >= 0); }
    }

    [Theory]
    [InlineData("LENOVO", "20HGS0001P", "LENOVO", "20HGS0001P", "Lenovo")]
    [InlineData("System manufacturer", "System Product Name", "ASUSTeK COMPUTER INC.", "TUF GAMING B550-PLUS", "ASUS")]
    [InlineData("To Be Filled By O.E.M.", "To Be Filled By O.E.M.", "ASRock", "X570 Taichi", "ASRock")]
    [InlineData("Micro-Star International Co., Ltd.", "MS-7C91", "Micro-Star International Co., Ltd.", "MAG B550", "MSI")]
    [InlineData("HP", "HP Pavilion Laptop 15", "HP", "87B1", "HP")]
    [InlineData("HPE", "ProLiant", "HPE", "X", "HPE")] // another company
    [InlineData("Microsoft Corporation", "Surface Laptop 5", "Microsoft Corporation", "Surface", "Microsoft")]
    [InlineData("Microsoft Corporation", "Virtual Machine", "Microsoft Corporation", "Virtual Machine", null)]
    [InlineData("", "", "", "", null)]
    public void The_maker_of_the_PC_or_of_its_board_is_found(string maker, string model, string boardMaker, string board, string? name)
    {
        var pc = PcMaker.Of(maker, model, boardMaker, board);
        Assert.Equal(name, pc?.Name);
        Assert.DoesNotContain("O.E.M", pc?.Model ?? "");
        if (maker.StartsWith("System", StringComparison.Ordinal)) Assert.Equal("TUF GAMING B550-PLUS", pc!.Model);
    }

    // ---- what Windows Update offers ----
    private const string Id = @"PCI\VEN_8086&DEV_15F3";
    private static DriverOffer Offer(string title, DateTime? date, string cls = "Net", string id = Id) => new("1", title, "Intel", cls, date, "", 1) { HardwareId = id };
    private static InstalledDriver Mine(string version, string date, int code = 0) => new("Intel I225-V", [@"PCI\VEN_8086&DEV_15F3&SUBSYS_1", Id], version, date, code);

    [Fact]
    public void An_offer_is_compared_with_what_is_there()
    {
        static string Of(DriverOffer o, params InstalledDriver[] now) => OfferJudge.Of(o, now).Key;
        var may = new DateTime(2026, 5, 12);
        Assert.Equal("newer", Of(Offer("Intel - Net - 2.1.4.3", may), Mine("2.1.3.15", "2025-08-01")));
        Assert.Equal("older", Of(Offer("Intel - Net - 2.1.2.3", may), Mine("2.1.3.15", "2026-08-01")));
        Assert.Equal("mixed", Of(Offer("Intel - Net - 1.9", may), Mine("2.1.3.15", "2025-08-01"))); // a later day and a lower number
        Assert.Equal("older", Of(Offer("Intel - Net", may), Mine("2.1.3.15", "2026-08-01"))); // no version told
        Assert.Equal("windows", Of(Offer("Intel - Net - 2.1.4.3", may), Mine("10.0.26100.1", "2006-06-21"))); // that day says nothing
        Assert.Equal("missing", Of(Offer("Intel - Net - 2.1.4.3", may), Mine("", "", 28)));
        Assert.Equal("broken", Of(Offer("Intel - Net - 2.1.2.3", may), Mine("2.1.3.15", "2026-08-01", 10)));
        Assert.Equal("older", Of(Offer("Intel - Net - 2.1.2.3", may), Mine("2.1.3.15", "2026-08-01", 22))); // switched off on purpose
        Assert.Equal("missing", Of(Offer("Intel - Net - 2.1.4.3", may), Mine("2.1.3.15", "2026-08-01"), Mine("", "", 28))); // of two equal ones
        Assert.Equal("unknown", Of(Offer("Intel - Net - 2.1.4.3", may, id: @"PCI\OTHER"), Mine("2.1.3.15", "2026-08-01")));
        Assert.Equal("unknown", Of(Offer("Intel - Net - 2.1.4.3", may, id: ""), Mine("2.1.3.15", "2026-08-01")));
        Assert.Equal("firmware", Of(Offer("Lenovo Ltd. - Firmware - 1.0.0.52", may, "Firmware"), Mine("2.1.3.15", "2026-08-01")));
        Assert.Equal(new Version(31, 0, 101, 5186), OfferJudge.VersionOf("Intel(R) Corporation - Display - 31.0.101.5186"));
        Assert.Null(OfferJudge.VersionOf("Realtek Audio 2"));
    }

    [Fact]
    public void What_cannot_be_taken_back_is_said_before()
    {
        static DriverOfferRow Row(string key) => new(Offer("Title", null), new(key, null));
        Assert.DoesNotContain("BitLocker", DriverUpdatesPanel.QuestionFor([Row("newer")]));
        Assert.Contains("BitLocker", DriverUpdatesPanel.QuestionFor([Row("newer"), Row("firmware")]));
        Assert.Contains(Loc.T("drvupd.warn.older"), DriverUpdatesPanel.QuestionFor([Row("older")]));
        Assert.Contains(Loc.T("drvupd.noPoint.off"), DriverUpdatesPanel.NoPoint("disabled"));
        Assert.Contains(Loc.T("drvupd.noPoint.failed"), DriverUpdatesPanel.NoPoint("code 5"));
        Assert.False(Row("missing").Selected); // nobody is pushed
        Assert.Equal("devmgr.dll,DeviceProperties_RunDLL /DeviceID \"PCI\\VEN_1&DEV_2\\3&A\"", DriversViewModel.PropertiesArguments(@"PCI\VEN_1&DEV_2\3&A"));
    }

    [Fact]
    public void The_health_check_names_what_Windows_does_not()
    {
        var items = new List<HealthItem>();
        HealthCheck.Devices(items, [Device(@"PCI\VEN_8086&DEV_A0F0", 28, @"PCI\VEN_8086&DEV_A0F0")]);
        Assert.Contains("AX201", new HealthRow(Assert.Single(items)).Title);
    }

    [Fact]
    public void The_real_list_is_read_by_device()
    {
        var all = DriverInventory.Read();
        Assert.Contains(all, d => d.InstanceId.Length > 0);
        // The instance may end with a serial number: it must not be in anything that is shown.
        Assert.All(all.Where(d => d.InstanceId.Count(c => c == '\\') == 2), d => Assert.DoesNotContain(d.InstanceId, d.Device));
        Assert.All(all.Where(d => d.HasProblem), d => Assert.DoesNotContain(d.InstanceId, new DriverCard(d, null).Code));
    }
}
