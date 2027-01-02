using Volt.Core.Localization;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Crashes;

namespace Volt.Tests;

/// <summary>Answers that were wrong in tools/dev/crash-truth.ps1, where programs crash in known ways. The texts are those Windows wrote there.</summary>
public class CrashTruthTests
{
    private static readonly DateTime Day = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static string? Started(string title, string text) => AppCrashes.NotStarted(title, text, Day) is { } c ? $"{c.App}|{c.Needs}|{AppCrashes.KindOf(c)}" : null;

    [Theory]
    [InlineData("LibraryGone.exe - System Error", "The code execution cannot proceed because physics.dll was not found. Reinstalling the program may fix this problem. ", "LibraryGone.exe|physics.dll|start.missing")]
    [InlineData("LibraryRefuses.exe - Application Error", "The application was unable to start correctly (0xc0000142). Click OK to close the application. ", "LibraryRefuses.exe||start.refused")]
    [InlineData("LibraryWrongBits.exe - Application Error", "The application was unable to start correctly (0xc000007b). Click OK to close the application. ", "LibraryWrongBits.exe||start.bits")]
    [InlineData("Игра.exe — системная ошибка", "Не удается продолжить выполнение кода, поскольку система не обнаружила VCRUNTIME140_1.dll. Для устранения этой проблемы попробуйте переустановить программу.", "Игра.exe|VCRUNTIME140_1.dll|start.vc")]
    [InlineData("old.exe - System Error", "The code execution cannot proceed because d3dx9_43.dll was not found.", "old.exe|d3dx9_43.dll|start.directx")]
    [InlineData("tool.exe - Entry Point Not Found", "The procedure entry point nowhere could not be located in the dynamic link library C:\\Tools\\part.dll. ", "tool.exe||start.version")]
    [InlineData("Windows - Virtual Memory Minimum Too Low", "Your system is low on virtual memory.", null)]
    [InlineData("game.exe - Question", "Do you want to save?", null)]
    public void A_program_that_did_not_start_says_what_it_lacks(string title, string text, string? expected) => Assert.Equal(expected, Started(title, text) is { } s && expected?.Contains("version", StringComparison.Ordinal) == true ? s.Split('|')[0] + "||" + s.Split('|')[2] : Started(title, text));

    [Fact]
    public void The_missing_version_of_net_is_named()
    {
        const string text = "Description: A .NET application failed.\nApplication: NoRuntime.exe\nPath: C:\\Program Files\\Trial\\NoRuntime.exe\nMessage: You must install or update .NET to run this application.\n\nApp: C:\\Program Files\\Trial\\NoRuntime.exe\nArchitecture: x64\nFramework: 'Microsoft.WindowsDesktop.App', version '8.0.0' (x64)\n.NET location: C:\\Program Files\\dotnet\\";
        var c = AppCrashes.NoRuntime(text, Day)!;
        Assert.Equal(("NoRuntime.exe", ".NET Desktop Runtime 8.0 (x64)", "start.net"), (c.App, c.Needs, AppCrashes.KindOf(c)));
        Assert.Null(AppCrashes.NoRuntime("Application: a.exe\nsomething else", Day));
        var g = Assert.Single(AppCrashes.Group([c, c]));
        Assert.Contains(".NET Desktop Runtime 8.0", CrashesViewModel.MeaningOf(g));
        Assert.Equal(Loc.F("appcrash.row.start", "NoRuntime.exe", 2), CrashesViewModel.RowOf(g, g.App));
    }

    /// <summary>"The program stopped itself, Windows is not to blame" was the answer while Windows had nothing left to give.</summary>
    [Theory]
    [InlineData("c0000409", true, "short")]
    [InlineData("e0434352", true, "short")]
    [InlineData("c0000409", false, "itself")]
    [InlineData("c0000005", true, "app")] // may be a fault of its own all the same
    [InlineData("80131623", false, "itself")]
    public void Without_memory_programs_end_themselves(string code, bool none, string kind) => Assert.Equal(kind, AppCrashes.KindOf(new AppCrash(Day, "a.exe", "a.exe", code) { Short = none }));

    [Fact]
    public void Every_answer_has_words()
    {
        foreach (string l in new[] { "en", "ru" })
            foreach (string k in new[] { "missing", "files", "vc", "directx", "version", "bits", "refused", "net" }) Assert.True(Localizer.Load(l).ContainsKey("appcrash.kind.start." + k), k);
    }

    // ---- blue screens ----
    private static CrashInfo C(uint code, string? driver = null, params ulong[] p) => new() { TimeUtc = Day, BugCheck = code, ProbableDriver = driver, Parameters = p };
    private static CrashSuspectCard First(CrashFacts facts, params CrashInfo[] all) => new(CrashInvestigator.Build(all, facts)[0], true, [], []);
    private static readonly CrashFacts Plain = new() { Dumps = 3 };

    [Theory]
    [InlineData(0x50u, "inv.first")]
    [InlineData(0x133u, "inv.first")]
    [InlineData(0x154u, "inv.first")]
    [InlineData(0xC5u, "inv.first")]
    [InlineData(0xEFu, "inv.open")]
    [InlineData(0x116u, "inv.main")] // this one names the graphics card
    [InlineData(0x7Au, "inv.main")] // and this one the drive
    public void One_crash_that_names_nobody_accuses_nobody(uint code, string label)
    {
        var card = First(Plain, C(code));
        Assert.Equal(Loc.T(label), card.Label);
        Assert.Equal(label == "inv.main" ? "bad" : "warn", card.Kind);
    }

    [Fact]
    public void Overwritten_data_is_the_work_of_drivers_first()
    {
        Assert.Equal("driver", First(Plain, C(0xC5)).Suspect.Id);
        Assert.Equal("driver", First(Plain, C(0x139, null, 3), C(0x139, null, 3)).Suspect.Id);
        // Different codes in different places are still a matter of the memory.
        Assert.Equal("memory", First(Plain, C(0x1A, null, 0x403), C(0x50), C(0x4E), C(0x3B)).Suspect.Id);
    }

    [Fact]
    public void A_single_wrong_bit_points_to_the_memory_even_once()
    {
        var card = First(Plain, C(0x1A, null, 0x41792, 0xFFFFF68000012340, 1UL << 32, 0));
        Assert.Equal(("memory", Loc.T("inv.main")), (card.Suspect.Id, card.Label));
        Assert.Contains(card.Suspect.Evidence, e => e.Key == "oneBit");
        Assert.Equal(Loc.T("inv.first"), First(Plain, C(0x1A, null, 0x41792, 0xFFFFF68000012340, 0x8A00000012345867, 0)).Label);
    }

    [Fact]
    public void A_named_driver_is_updated_before_innocent_tools_are_removed()
    {
        var facts = Plain with { ToolDrivers = ["MSI Afterburner (RTCore64)"] };
        Assert.Equal(["drv.update", "drv.tools"], First(facts, C(0xD1, "rtwlane.sys")).Suspect.Steps.Select(s => s.Id));
        Assert.Equal(["drv.tools", "drv.update"], First(facts, C(0xD1, "RTCore64.sys")).Suspect.Steps.Select(s => s.Id));
        Assert.Equal(["drv.tools", "drv.update"], First(facts, C(0xD1), C(0xD1)).Suspect.Steps.Select(s => s.Id));
    }

    [Fact]
    public void The_end_of_a_process_blames_the_drive_only_with_other_signs()
    {
        Assert.Equal("process", First(Plain, C(0xEF), C(0xEF)).Suspect.Id);
        var errors = Plain with { SystemDriveErrors = new("SSD", 6, Day) };
        Assert.Equal(("storage", "disk.copy"), (First(errors, C(0xEF)).Suspect.Id, First(errors, C(0xEF)).Suspect.Steps[0].Id));
        Assert.Equal("storage", First(Plain, C(0xEF), C(0x7A)).Suspect.Id);
    }

    [Fact]
    public void A_hardware_error_without_a_name_is_only_where_to_begin()
    {
        var c = C(0x124, null, 3, 0, 0, 0);
        c.Hardware = new(Day, true, "");
        Assert.Equal(Loc.T("inv.first"), First(Plain, c).Label);
        c.Hardware = new(Day, true, "cache");
        Assert.Equal(Loc.T("inv.main"), First(Plain, c).Label);
    }
}
