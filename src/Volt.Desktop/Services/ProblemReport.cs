namespace Volt.Desktop.Services;

/// <summary>
/// The form for a fault on GitHub, with what nobody knows by heart already filled in. The names in the address are the ids of the
/// fields in .github/ISSUE_TEMPLATE/bug_report.yml.
/// </summary>
public static class ProblemReport
{
    public const string Template = "bug_report.yml";

    /// <param name="windows">For example "Windows 11 Pro 24H2 (26100.4061)".</param>
    public static string Url(string version, string windows, bool elevated, bool driver) =>
        $"https://github.com/{OnlineService.Repository}/issues/new?template={Template}&version={Uri.EscapeDataString(version.Split('+')[0])}"
        + $"&pc={Uri.EscapeDataString($"{windows}\nAdministrator: {(elevated ? "yes" : "no")}, PawnIO: {(driver ? "yes" : "no")}\n")}";
}
