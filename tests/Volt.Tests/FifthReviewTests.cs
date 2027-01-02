using System.Security.AccessControl;
using System.Security.Principal;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.Services;
using Volt.Desktop.ViewModels;
using Volt.Windows.Crashes;
using Volt.Windows.Space;

namespace Volt.Tests;

/// <summary>Found in the review before beta.39: the answer to the last crash, and folders moved by older versions.</summary>
[Collection(LanguageCollection.Name)]
public sealed class FifthReviewTests : IDisposable
{
    // ---- the last crash ----
    private static readonly DateTime Now = DateTime.UtcNow;
    private static CrashInfo C(double days, uint code, string? driver = null) => new() { TimeUtc = Now.AddDays(-days), BugCheck = code, Parameters = [1, 2, 3, 4], ProbableDriver = driver, Source = driver is null ? "event" : "dump" };
    private static CrashCase Case(params CrashInfo[] all) => new() { Now = Now, Crashes = all, Facts = new() { Dumps = 3 } };
    private static Answer Of(CrashCase c) => CrashAnswer.Of(c, true, _ => { }, _ => { });
    private static string Suspect(string id) => Loc.T("inv.suspect." + id);
    private static void Has(string part, string text) => Assert.Contains(part, text, StringComparison.CurrentCultureIgnoreCase);
    private static void HasNot(string part, string text) => Assert.DoesNotContain(part, text, StringComparison.CurrentCultureIgnoreCase);

    /// <summary>Only the three strongest of the year were looked at, and the one of today was the fourth.</summary>
    [Fact]
    public void The_drive_of_today_is_not_hidden_by_three_older_suspects()
    {
        var c = Case(C(0.1, 0x7A), C(20, 0x116), C(21, 0x116), C(22, 0x116), C(30, 0xD1, "a.sys"), C(31, 0xD1, "a.sys"), C(40, 0x1A), C(41, 0x1A), C(42, 0x4E));
        Has(Suspect("storage"), Of(c).Title);
        Assert.Equal(Loc.T("crash.go.disk"), Of(c).GoOn);
    }

    /// <summary>The same with ends without a blue screen: the key of a text that does not exist stood in the answer.</summary>
    [Fact]
    public void A_freeze_after_heat_and_sudden_ends_has_its_answer()
    {
        SuddenStop S(double days, string kind, string clue = "") => new(Now.AddDays(-days), kind) { Clue = clue };
        var a = Of(new() { Now = Now, Stops = [S(0.1, "hung"), S(5, "heat"), S(6, "power", "battery"), S(7, "power"), S(8, "power")] });
        Assert.DoesNotContain("crash.a.", a.Step);
        Assert.StartsWith(Loc.T("inv.step.mem.test"), a.Step);
    }

    [Fact]
    public void The_driver_in_the_title_is_the_one_of_this_crash()
    {
        var a = Of(Case(C(0.1, 0xD1, "today.sys"), C(50, 0xD1, "summer.sys"), C(51, 0xD1, "summer.sys"), C(52, 0xD1, "summer.sys")));
        Has("today.sys", a.Title);
        HasNot("summer.sys", a.Title);
        Has("today.sys", a.Step);
    }

    [Fact]
    public void A_crash_without_a_name_does_not_borrow_one()
    {
        var a = Of(Case(C(0.1, 0x133), C(100, 0xD1, "summer.sys")));
        HasNot("summer.sys", a.Title);
        HasNot(Loc.T("inv.main"), a.Title);
        Has(Suspect("driver"), a.Title);
        Assert.Equal(Loc.F("crash.a.update.older", "summer.sys"), a.Step); // but it is told, and from where
    }

    /// <summary>A code Volt knows nothing about was explained with the graphics card of last month.</summary>
    [Fact]
    public void An_unknown_code_is_not_explained_with_older_crashes()
    {
        var a = Of(Case(C(0.1, 0x1234), C(20, 0x116), C(21, 0x116)));
        Assert.Equal(Loc.F("crash.a.open", Loc.F("crash.a.blue", Now.AddDays(-0.1).ToLocalTime().ToString("g", Loc.Instance.Localizer.Culture))), a.Title);
        Has(Suspect("gpu"), a.MoreText);
    }

    [Fact]
    public void A_process_that_ended_beside_drive_errors_points_to_the_drive() =>
        Has(Suspect("storage"), Of(Case(C(0.1, 0xEF), C(10, 0x7A), C(20, 0x116), C(21, 0x116), C(22, 0x116))).Title);

    /// <summary>"You can go on using the PC" stood beside a drive that reports errors.</summary>
    [Fact]
    public void A_drive_that_reports_errors_is_never_passed_over()
    {
        var facts = new CrashFacts { Dumps = 3, SystemDriveErrors = new("Example SSD", 9, Now.AddDays(-1)) };
        AppCrashGroup app = new("ExampleGame.exe", "x.dll", 1, Now.AddHours(-1), "app");
        var helped = CrashExamples.All().First(x => x.Name == "done-helped").Case;
        foreach (var c in new CrashCase[] { new() { Now = Now, Facts = facts }, new() { Now = Now, Facts = facts, Apps = [app] }, helped with { Facts = facts } })
        {
            var a = Of(c);
            Assert.Equal((Loc.T("crash.go.driveErrors"), false), (a.GoOn, a.GoOnFine));
            Assert.NotEqual(Loc.T("crash.a.none.step"), a.Step);
            Has(CrashEvidenceLine.Of(new("driveErrors", "Example SSD", 9, Now.AddDays(-1)), Loc.Instance.Localizer.Culture).Text, a.MoreText);
        }
        // Long ago is long ago.
        Assert.True(Of(new() { Now = Now, Facts = facts with { SystemDriveErrors = new("Example SSD", 9, Now.AddDays(-80)) } }).GoOnFine);
    }

    [Fact]
    public void Errors_in_the_memory_test_put_files_at_risk_whoever_is_suspected() =>
        Assert.Equal(Loc.T("crash.go.memory"), Of(Case(C(0.1, 0x116), C(1, 0x116), C(2, 0x116)) with { Facts = new() { Dumps = 3, TestErrors = 4 } }).GoOn);

    /// <summary>The report named another main suspect than the page, for the same PC.</summary>
    [Fact]
    public void The_report_and_the_page_name_the_same_suspect_first()
    {
        var c = Case(C(0.1, 0xD1, "today.sys"), C(20, 0x116), C(21, 0x116), C(22, 0x116));
        var (all, main) = CrashesViewModel.Ordered(c);
        Assert.Equal(("driver", true), (all[0].Id, main));
        Assert.Contains(all, s => s.Id == "gpu");
        // Where the answer says that the cause is not known, no card says "Main suspect".
        Assert.False(CrashesViewModel.Ordered(Case(C(0.1, 0x1234), C(20, 0x116), C(21, 0x116))).Main);
    }

    // ---- folders moved by older versions ----
    private readonly string _home = Path.Combine(Path.GetTempPath(), "volt-open-" + Guid.NewGuid().ToString("N"));
    private string Old => Path.Combine(_home, "private");
    private string Source => Path.Combine(Old, "backup");
    private string Away => Path.Combine(_home, "drive");
    private string Target => Path.Combine(Away, "backup");
    private static readonly SecurityIdentifier Me = WindowsIdentity.GetCurrent().User!, Users = new(WellKnownSidType.BuiltinUsersSid, null), Service = new(WellKnownSidType.LocalServiceSid, null);
    private static void Rights(string folder, string sddl) { var s = new DirectorySecurity(); s.SetSecurityDescriptorSddlForm(sddl.Replace("ME", Me.Value), AccessControlSections.Access); new DirectoryInfo(folder).SetAccessControl(s); }
    private static List<FileSystemAccessRule> Rules(string folder) => [.. new DirectoryInfo(folder).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>()];

    /// <param name="home">What the old place passes on.</param>
    private void Moved(string home = "D:P(A;OICI;FA;;;ME)(A;OICI;FA;;;BA)(A;OICI;FA;;;SY)")
    {
        foreach (string d in new[] { Old, Away }) Directory.CreateDirectory(d);
        Rights(Old, home);
        Rights(Away, "D:P(A;OICI;FA;;;ME)(A;OICI;FA;;;BA)(A;OICI;0x1200a9;;;BU)");
        Directory.CreateDirectory(Target);
        File.WriteAllText(Path.Combine(Target, "message.db"), "private");
        FolderMover.CreateJunction(Source, Target);
    }
    public void Dispose()
    {
        if (Directory.Exists(Source)) Directory.Delete(Source);
        if (Directory.Exists(_home)) Directory.Delete(_home, true);
    }

    /// <summary>"Ollama may read this", or a second person by name: given on purpose, and gone after the click.</summary>
    [Fact]
    public void Rights_given_to_somebody_by_name_stay()
    {
        Moved();
        var s = new DirectoryInfo(Target).GetAccessControl();
        s.AddAccessRule(new(Service, FileSystemRights.ReadAndExecute, InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        new DirectoryInfo(Target).SetAccessControl(s);
        FileExtras.CloseToOthers(Source, Target);
        Assert.Contains(Rules(Target), r => r.IdentityReference == Service);
        Assert.DoesNotContain(Rules(Target), r => r.IdentityReference == Users);
    }

    /// <summary>"Only for what lies inside" means the folder itself here. Windows also writes such rights in a short form that .NET refuses.</summary>
    [Fact]
    public void The_owner_is_not_locked_out_of_the_folder_itself()
    {
        Moved("D:P(A;;FA;;;ME)(A;OICIIO;GA;;;ME)(A;OICI;FA;;;BA)(A;OICIIO;GA;;;CO)");
        FileExtras.CloseToOthers(Source, Target);
        Assert.Contains(Rules(Target), r => r.IdentityReference == Me && r.PropagationFlags == PropagationFlags.None && (r.FileSystemRights & FileSystemRights.FullControl) == FileSystemRights.FullControl);
        Assert.Equal("private", File.ReadAllText(Path.Combine(Target, "message.db")));
    }

    /// <summary>Broken off half-way the folder is closed and files in it are still open; nobody heard of it again.</summary>
    [Fact]
    public void A_file_that_stayed_open_is_found_and_closed()
    {
        Moved();
        FileExtras.CloseToOthers(Source, Target);
        Assert.False(FileExtras.OpenToOthers(Source, Target));
        // A file that is moved keeps what it was given in the folder before, just like one that Windows has not come to yet.
        Directory.CreateDirectory(Path.Combine(Target, "sub"));
        string file = Path.Combine(Target, "sub", "left.db");
        File.WriteAllText(Path.Combine(Away, "left.db"), "x");
        File.Move(Path.Combine(Away, "left.db"), file);
        Assert.True(FileExtras.OpenToOthers(Source, Target));
        FileExtras.CloseToOthers(Source, Target);
        Assert.False(FileExtras.OpenToOthers(Source, Target));
        Assert.DoesNotContain(new FileInfo(file).GetAccessControl().GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>(), r => r.IdentityReference == Users);
    }

    /// <summary>The old place leads somewhere else now, so the noted folder is no longer that of Volt.</summary>
    [Fact]
    public void A_folder_the_link_no_longer_leads_to_is_left_alone()
    {
        Moved();
        MovedFolder moved = new() { Source = Source, Target = Target };
        Assert.Equal([moved], SpaceViewModel.OpenOnes([moved]));
        string other = Directory.CreateDirectory(Path.Combine(_home, "other")).FullName;
        Directory.Delete(Source);
        FolderMover.CreateJunction(Source, other);
        Assert.Empty(SpaceViewModel.OpenOnes([moved]));
    }

    [Fact]
    public void Moving_back_after_closing_gives_the_old_rights_again()
    {
        Moved();
        FileExtras.CloseToOthers(Source, Target);
        Assert.DoesNotContain(Rules(Target), r => r.IdentityReference == Users);
        Assert.Contains(Rules(Target), r => r.IdentityReference == Me);
        FileExtras.RootAccess(Target, Directory.CreateDirectory(Path.Combine(Old, "again")).FullName);
        Assert.DoesNotContain(Rules(Path.Combine(Old, "again")), r => r.IdentityReference == Users);
    }
}
