using Volt.Core.Localization;
using Volt.Desktop.ViewModels;
using Volt.Windows.Crashes;
using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>Found in the review of the crashes: answers that were wrong, lost or too sure.</summary>
public class CrashReviewTests
{
    private static readonly DateTime Day = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static string? Said(string title, string text) => AppCrashes.NotStarted(title, text, Day) is { } c ? $"{c.App}|{c.Needs}|{AppCrashes.KindOf(c)}" : null;

    [Theory]
    // A damaged file has a folder and a code. It was told "of another version, lacks a function".
    [InlineData("game.exe - Bad Image", @"C:\Games\My Game\part.dll is either not designed to run on Windows or it contains an error. Try installing the program again using the original installation media or contact your system administrator or the software vendor for support. Error status 0xc000012f. ", "game.exe|part.dll|start.bits")]
    [InlineData("game.exe - Bad Image", @"C:\Games\my part 2.dll is either not designed to run on Windows or it contains an error. Error status 0xc0000020. ", "game.exe|my part 2.dll|start.bits")]
    // The function is missing in the program itself: nothing was said.
    [InlineData("tool.exe - Entry Point Not Found", @"The procedure entry point nowhere could not be located in the dynamic link library C:\Tools\tool.exe. ", "tool.exe||start.version")]
    // Made up after the words of Windows in other languages.
    [InlineData("game.exe - \uC2DC\uC2A4\uD15C \uC624\uB958", "VCRUNTIME140.dll\uC744(\uB97C) \uCC3E\uC744 \uC218 \uC5C6\uC5B4 \uCF54\uB4DC \uC2E4\uD589\uC744 \uC9C4\uD589\uD560 \uC218 \uC5C6\uC2B5\uB2C8\uB2E4.", "game.exe|VCRUNTIME140.dll|start.vc")]
    [InlineData("game.exe - \u7CFB\u7EDF\u9519\u8BEF", "\u7531\u4E8E\u627E\u4E0D\u5230MSVCP140.dll\uFF0C\u65E0\u6CD5\u7EE7\u7EED\u6267\u884C\u4EE3\u7801\u3002", "game.exe|MSVCP140.dll|start.vc")]
    [InlineData("Spiel.exe - Systemfehler", "Die Ausf\u00FChrung des Codes kann nicht fortgesetzt werden, da physics.dll nicht gefunden wurde.", "Spiel.exe|physics.dll|start.missing")]
    [InlineData("jeu.exe - Erreur syst\u00E8me", "L\u2019ex\u00E9cution de code ne peut pas continuer, car \u00AB d3dx9_43.dll \u00BB est introuvable.", "jeu.exe|d3dx9_43.dll|start.directx")]
    // Windows that are no failure to start.
    [InlineData("game.exe - Application Error", "The instruction at 0x00007FF6 referenced memory at 0x0000000000000000. The memory could not be read.", null)]
    [InlineData("game.exe - Application Error", "The exception unknown software exception (0xc0000409) occurred in the application at location 0x00007FF6.", null)]
    [InlineData("game.exe - No Disk", "There is no disk in the drive. Please insert a disk into drive E:.", null)]
    public void The_words_of_Windows_are_understood(string title, string text, string? expected) => Assert.Equal(expected, Said(title, text));

    /// <summary>The name goes into the report, which people send to others.</summary>
    [Theory]
    [InlineData(@"C:\Users\Anna Example\Desktop\viewer.exe - System Error")]
    [InlineData("Letter to the bank.docx - viewer.exe - System Error")]
    public void Nothing_private_is_taken_from_a_title(string title) => Assert.Equal("viewer.exe", AppCrashes.NotStarted(title, "physics.dll was not found.", Day)!.App);

    [Fact]
    public void One_attempt_with_three_missing_libraries_is_one()
    {
        AppCrash W(int seconds, string library) => AppCrashes.NotStarted("game.exe - System Error", $"The code execution cannot proceed because {library} was not found.", Day.AddSeconds(seconds))!;
        var all = AppCrashes.Group(AppCrashes.Attempts([W(0, "MSVCP140.dll"), W(3, "VCRUNTIME140.dll"), W(5, "VCRUNTIME140_1.dll"), W(40, "MSVCP140.dll"), W(42, "VCRUNTIME140.dll"), W(45, "VCRUNTIME140_1.dll")]));
        var g = Assert.Single(all);
        Assert.Equal((2, "MSVCP140.dll, VCRUNTIME140.dll, VCRUNTIME140_1.dll"), (g.Count, g.Needs));
        Assert.Equal(2, AppCrashes.Attempts([W(0, "a.dll"), W(0, "MSVCP140.dll")]).Count); // two kinds of advice
    }

    [Fact]
    public void A_program_that_always_ends_so_does_not_do_it_for_lack_of_memory()
    {
        AppCrash C(bool none, string app = "a.exe") => new(Day, app, "ucrtbase.dll", "c0000409") { Short = none };
        var g = Assert.Single(AppCrashes.Group([C(false), C(false), C(true)]));
        Assert.Equal(("itself", 3), (g.ModuleKind, g.Count));
        Assert.Equal("short", Assert.Single(AppCrashes.Group([C(true)])).ModuleKind);
        Assert.Equal(2, AppCrashes.Group([C(true), C(false, "b.exe")]).Count); // another program says nothing about it
    }

    // ---- blue screens ----
    private static CrashInfo C(uint code, string? driver = null, params ulong[] p) => new() { TimeUtc = Day, BugCheck = code, ProbableDriver = driver, Parameters = p };
    private static List<CrashSuspect> Of(CrashFacts facts, params CrashInfo[] all) => CrashInvestigator.Build(all, facts);

    [Fact]
    public void A_driver_named_by_a_dump_stands_before_what_no_crash_has_accused()
    {
        var mixed = new CrashFacts { Dumps = 2, Memory = [new("A1", "", "KIT-A", 16L << 30, 3600, 3200, "", 4), new("B1", "", "KIT-B", 16L << 30, 3600, 3200, "", 4)] };
        var all = Of(mixed, C(0xD1, "rtwlane.sys"), C(0x50));
        Assert.Equal(("driver", false), (all[0].Id, all[0].Weak));
        Assert.Contains(all, s => s is { Id: "memory", Weak: true }); // and it is still there
        Assert.Equal("gpu", Of(mixed, C(0x116, "nvlddmkm.sys"), C(0x4E))[0].Id);
        // Twice is no chance any more.
        Assert.Equal("memory", Of(mixed, C(0xD1, "rtwlane.sys"), C(0x1A), C(0x4E))[0].Id);
    }

    [Fact]
    public void An_interrupt_of_the_hardware_does_not_accuse_the_processor()
    {
        var s = Assert.Single(Of(new() { Dumps = 1 }, C(0x80)));
        Assert.True(s.Weak);
        Assert.Contains(s.Evidence, e => e.Key == "wheaUnknown");
        Assert.DoesNotContain(s.Evidence, e => e.Key == "cpu");
        Assert.False(Of(new() { Dumps = 1 }, C(0x101))[0].Weak); // a processor that no longer answers
    }

    [Fact]
    public void One_bit_between_the_two_copies_is_a_sign_as_well()
    {
        var all = Of(new() { Dumps = 1 }, C(0x1A, null, 0x403, 0xFFFFF68000012340, 0x8A00000012345867, 0x8A00000012345847));
        Assert.Equal(("memory", false), (all[0].Id, all[0].Weak));
        Assert.Contains(all[0].Evidence, e => e.Key == "oneBit");
        Assert.True(Of(new() { Dumps = 1 }, C(0x1A, null, 0x403, 0xFFFFF68000012340, 0x8A00000012345867, 0x8A00000054321867))[0].Weak);
    }

    /// <summary>The words beside the crash said "mostly a driver", and the suspect above them was the memory.</summary>
    [Theory]
    [InlineData(0x19u)]
    [InlineData(0xC5u)]
    [InlineData(0x139u)]
    [InlineData(0x13Au)]
    public void The_suspect_and_the_hint_say_the_same(uint code)
    {
        Assert.Equal("crash.hint.overwritten", CrashAnalyzer.HintKey(code));
        Assert.Equal(["driver", "memory"], Of(new() { Dumps = 1 }, C(code)).Select(s => s.Id));
    }

    /// <summary>After a change in the BIOS an encrypted drive asks for its key. Five steps led there without a word about it.</summary>
    [Fact]
    public void Every_step_into_the_BIOS_knows_of_BitLocker()
    {
        foreach (var (key, text) in Localizer.Load("en").Where(t => t.Key.StartsWith("inv.step.", StringComparison.Ordinal) && t.Value.Contains("BIOS", StringComparison.Ordinal)))
            Assert.Contains(key["inv.step.".Length..].Replace(".why", ""), BiosNote.Steps);
    }
}
