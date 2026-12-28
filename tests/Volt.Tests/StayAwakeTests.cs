using Volt.Windows.Inventory;

namespace Volt.Tests;

/// <summary>"What's keeping my computer awake?" (superuser.com/questions/146729, 532993, 1042932).</summary>
public class StayAwakeTests
{
    private const string Russian = """
        DISPLAY:
        [PROCESS] \Device\HarddiskVolume3\Program Files\Google\Chrome\Application\chrome.exe
        Video Wake Lock

        SYSTEM:
        [DRIVER] Realtek High Definition Audio (HDAUDIO\FUNC_01&VEN_10EC&DEV_0887\4&2fa5ec7&0&0001)
        Поток аудиоданных в настоящее время используется.
        [PROCESS] \Device\HarddiskVolume3\Program Files\Google\Chrome\Application\chrome.exe
        Playing audio
        [PROCESS] \Device\HarddiskVolume3\Volt\Volt.exe
        [SERVICE] \Device\HarddiskVolume3\Windows\System32\svchost.exe (wuauserv)

        AWAYMODE:
        Нет.

        ВЫПОЛНЕНИЕ:
        [PROCESS] \Device\HarddiskVolume3\Windows\System32\RuntimeBroker.exe

        PERFBOOST:
        [DRIVER] Legacy Kernel Caller
        """;

    [Fact]
    public void Programs_drivers_and_services_are_named_once_and_Volt_not_at_all()
    {
        Assert.Equal(["chrome.exe", "Realtek High Definition Audio", "wuauserv"], StayAwake.Parse(Russian.Replace("\n", "\r\n"), "Volt.exe"));
        Assert.Empty(StayAwake.Parse("DISPLAY:\r\nNone.\r\n\r\nSYSTEM:\r\nNone.\r\n"));
        Assert.Empty(StayAwake.Parse(""));
        Assert.Empty(StayAwake.Parse("SYSTEM:\n[\n[]\n[PROCESS]\n[PROCESS] \\\n"));
    }

    [Fact]
    public void Music_that_plays_is_no_reason_to_worry()
    {
        static HealthItem? Of(List<string>? names) { var l = new List<HealthItem>(); HealthCheck.Awake(l, names); return l.SingleOrDefault(); }
        Assert.Equal((HealthLevel.Info, "a, b"), Of(["a", "b"]) is { } i ? (i.Level, i.Args[0]) : default);
        Assert.Equal(HealthLevel.NotChecked, Of(null)?.Level);
        Assert.Null(Of([]));
    }
}
