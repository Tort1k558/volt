using System.Net;
using System.Net.Sockets;
using Volt.Core.Analysis;
using Volt.Desktop.Infrastructure;
using Volt.Desktop.ViewModels;
using Volt.Windows.Inventory;
using Volt.Windows.Network;

namespace Volt.Tests;

/// <summary>Found in the review before beta.36: answers that blamed the wrong one, hid a doubt or could not be followed.</summary>
[Collection(LanguageCollection.Name)]
public class Review36Tests
{
    private static NetworkPath Steady(double ms) => NetworkPath.Of(Enumerable.Repeat(ms, 80), 80);
    private static readonly NetworkPath Silent = NetworkPath.Of([], 5);
    private static readonly NetworkState Fine = new(true, false, Steady(1), Steady(20), "", double.NaN, 30, 0.1, 0.1, "");
    private static string Key(NetworkState s) => NetworkReport.Judge(s).Key;

    /// <summary>The measurement was cancelled and the page left; back on Home the bar stood at "almost done" for ever.</summary>
    [Theory]
    [InlineData("crash")]
    [InlineData("files")]
    [InlineData("space")]
    public void A_measurement_nobody_waits_for_leaves_no_bar(string key)
    {
        var trouble = new TroubleViewModel(null!);
        trouble.ShowMeasuring();
        trouble.ChooseCommand.Execute(new TroubleChoice(key, ""));
        Assert.False(trouble.Answer.Measuring);
    }

    // ---- internet ----

    /// <summary>WireGuard for Windows blocks everything beside itself by default, the router included: "the router does not answer, restart it".</summary>
    [Fact]
    public void A_vpn_that_lets_nothing_through_is_not_the_fault_of_the_router()
    {
        var vpn = Fine with { Tunnel = "WireGuard", Outside = Silent, NameMs = double.NaN, Page = false };
        Assert.Equal("tunnelBlocks", Key(vpn with { Router = Silent }));
        Assert.Equal("tunnelBlocks", Key(vpn with { Router = Silent, ByHand = true }));
        Assert.Equal("tunnelBlocks", Key(vpn)); // some let the home network through and nothing else
        Assert.Equal("unknown", Key(vpn with { Router = Silent, ThroughTunnel = 40, Page = true })); // the same, and the VPN works
    }

    /// <summary>In a company only the proxy has a way out. Everything Volt asked for directly was blocked, and the router was to be restarted.</summary>
    [Fact]
    public void Where_pages_come_through_a_proxy_nothing_is_broken()
    {
        var company = Fine with { Outside = Silent, NameMs = double.NaN, Page = false, Proxied = true };
        Assert.Equal("unknown", Key(company));
        Assert.Equal("unknown", Key(company with { Router = Silent, ByHand = true }));
        Assert.Equal("fine", Key(Fine with { Portal = true, Proxied = true })); // its firewall shows a page of its own to whoever goes around
        Assert.Equal("fine", Key(Fine with { NameMs = double.NaN, Proxied = true })); // the proxy looks the names up
        Assert.Equal("portal", Key(Fine with { Portal = true }));
    }

    [Theory]
    [InlineData("HTTP/1.1 200 OK", "Microsoft Connect Test", true)]
    [InlineData("HTTP/1.1 407 Proxy Authentication Required", "sign in", true)] // it lives, and the browser knows the password
    [InlineData("HTTP/1.1 200 OK", "Blocked by policy", false)]
    [InlineData("HTTP/1.1 502 Bad Gateway", "", false)]
    public async Task A_proxy_is_asked_for_the_page_itself(string status, string page, bool works)
    {
        using var server = new TcpListener(IPAddress.Loopback, 0);
        server.Start();
        string asked = "";
        var serve = Task.Run(async () =>
        {
            using var c = await server.AcceptTcpClientAsync();
            var (s, b) = (c.GetStream(), new byte[4096]);
            asked = System.Text.Encoding.ASCII.GetString(b, 0, await s.ReadAsync(b));
            await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"{status}\r\nContent-Length: {page.Length}\r\nConnection: close\r\n\r\n{page}"));
        });
        Assert.Equal(works, await SystemProxy.WorksAsync(new WebProxy("127.0.0.1", ((IPEndPoint)server.LocalEndpoint).Port), CancellationToken.None, 60));
        await serve.WaitAsync(TimeSpan.FromSeconds(90));
        Assert.StartsWith("GET http://www.msftconnecttest.com/", asked);
        Assert.DoesNotContain("Authorization", asked); // nobody's password is offered
    }

    /// <summary>"The internet works" was said because names are answered. They are, too, where everything else is blocked.</summary>
    [Fact]
    public void Names_alone_are_no_internet()
    {
        var blocked = Fine with { Outside = Silent, Page = false };
        Assert.Equal("namesOnly", Key(blocked));
        Assert.Equal("unknown", Key(blocked with { Reaches = true }));
        Assert.Equal("unknown", Key(blocked with { Page = true }));
        Assert.Equal("proxyHere", Key(blocked with { DeadProxy = "127.0.0.1:8080", ProxyHere = true }));
    }

    /// <summary>Windows calls the cards of VPNs and virtual machines physical as well, and many of them are switched off on purpose.</summary>
    [Theory]
    [InlineData(@"PCI\VEN_10EC&DEV_8168&SUBSYS_86771043&REV_15\4&1", true)]
    [InlineData(@"USB\VID_0BDA&PID_8153\000001", true)]
    [InlineData(@"VMBUS\{F8615163-DF3E-46C5-913F-F2D2F965ED0E}", true)]
    [InlineData(@"MANA_BUS\VEN_1414&ROLE_004C\6&13FE4004", true)] // seen on a server
    [InlineData(@"ROOT\NET\0000", false)] // TAP-Windows, VirtualBox Host-Only
    [InlineData(@"SWD\WINTUN\{1}", false)]
    [InlineData(@"{5D624F94-8850-40C3-A3FA-A4FD2080BAF3}\VWIFIMP_WFD\5&1", false)] // Wi-Fi Direct
    [InlineData(@"BTH\MS_BTHPAN\6&1", false)]
    [InlineData(null, false)]
    public void Only_a_card_one_can_touch_is_the_one_that_is_switched_off(string? id, bool card) => Assert.Equal(card, LocalBlocks.IsCard(id));

    /// <summary>With an external switch of Hyper-V, a team or a bridge the PC itself goes out through a card that is made by Windows. That is no VPN.</summary>
    [Theory]
    [InlineData("Hyper-V Virtual Ethernet Adapter #2", true)]
    [InlineData("Microsoft Network Adapter Multiplexor Driver", true)]
    [InlineData("WireGuard Tunnel", false)]
    [InlineData("TAP-Windows Adapter V9", false)]
    [InlineData("Famatech Radmin VPN Ethernet Adapter", false)]
    public void A_switch_of_windows_is_no_vpn(string card, bool own) => Assert.Equal(own, NetworkCheck.IsSwitch(card));

    private static Dictionary<string, object?> Rule(params (string, object?)[] other)
    {
        var r = new Dictionary<string, object?> { ["Direction"] = 2, ["Action"] = 0, ["Enabled"] = true, ["Profiles"] = 7, ["ApplicationName"] = @"C:\Games\launcher.exe", ["Protocol"] = 256, ["RemoteAddresses"] = "*", ["RemotePorts"] = null, ["serviceName"] = null, ["InterfaceTypes"] = "All" };
        foreach (var (k, v) in other) r[k] = v;
        return r;
    }

    /// <summary>Tools against telemetry block single services. All services share one program, and it seemed as if Windows itself were offline.</summary>
    [Fact]
    public void A_rule_for_one_service_or_one_kind_of_card_locks_no_program_out()
    {
        bool Shuts(Dictionary<string, object?> r) => LocalBlocks.Shuts(name => r[name], 2);
        Assert.True(Shuts(Rule()));
        Assert.False(Shuts(Rule(("ApplicationName", @"C:\Windows\System32\svchost.exe"), ("serviceName", "DiagTrack"))));
        Assert.False(Shuts(Rule(("InterfaceTypes", "RemoteAccess"))));
        Assert.False(Shuts(Rule(("RemoteAddresses", "203.0.113.5/255.255.255.255"))));
        Assert.False(Shuts(Rule(("Enabled", false))));
        Assert.False(Shuts(Rule(("Profiles", 4))));
        Assert.False(Shuts(Rule(("Action", 1))));
    }

    /// <summary>"Nothing about your PC is sent", and every look-up carried how long the PC has been running.</summary>
    [Fact]
    public void The_made_up_names_tell_nothing()
    {
        string a = NetworkCheck.MadeUp(), b = NetworkCheck.MadeUp();
        Assert.NotEqual(a, b);
        Assert.EndsWith(".example.com", a);
        string running = Environment.TickCount64.ToString("x")[..^5];
        if (running.Length >= 3) Assert.DoesNotContain(running, a[..^".example.com".Length].Replace("volt-", ""));
        Assert.Matches("^volt-[0-9a-f]{12}$", a[..^".example.com".Length]);
    }

    // ---- heat ----
    private static readonly BusyProgram Browser = new("chrome.exe", 1, 0.1, 1, 1) { OneCore = 0.1 };
    private static Answer Show(HeatReport h, HeatWork w)
    {
        var trouble = new TroubleViewModel(null!);
        trouble.ShowHeat(h, w, HeatCause.Of(h, w), "");
        return trouble.Answer;
    }

    /// <summary>Animated wallpapers make the desktop itself the greatest user of a weak card. "If you did not expect this program, close it" was the advice.</summary>
    [Fact]
    public void Nobody_is_told_to_close_the_desktop()
    {
        var a = Show(new(60, 70, 10, 40, 30), new(6, [Browser], [new("dwm", 38, 400)], [], 5));
        Assert.Equal(Loc.T("frz.advice.part.dwm"), a.Step);
        Assert.Equal(Loc.T("trouble.windows.keep"), a.Caution);
        Assert.DoesNotContain(a.Actions, x => x.Title == Loc.T("trouble.heat.taskmgr"));
        Assert.Equal(Loc.T("trouble.heat.by.card.step"), Show(new(60, 70, 10, 90, 30), new(6, [Browser], [new("game", 88, 4000)], [], 5)).Step);
    }

    /// <summary>A plan that never lowers the clock costs some degrees. Eighty without work are the cooler.</summary>
    [Fact]
    public void Warm_without_work_is_not_the_power_plan()
    {
        var work = new HeatWork(4, [Browser], [], [], 100);
        Assert.Equal("", HeatCause.Of(new(84, 45, 5, 2, 15), work).Key);
        Assert.Equal("plan", HeatCause.Of(new(66, 45, 5, 2, 15), work).Key);
    }

    [Fact]
    public void Temperatures_that_could_not_be_read_are_told_as_missing()
    {
        var a = Show(new(double.NaN, double.NaN, 27, double.NaN, 0), new(27, [new("backup.exe", 24, 2, 1, 1) { OneCore = 2 }], [], [], 5));
        Assert.Equal(2, a.Figures.Count(f => f.Value == Loc.T("trouble.fig.nodata")));
        Assert.NotEmpty(a.FiguresFrom);
    }

    /// <summary>"With a game this is normal" stood alone, and that the card had reached its limit was only a red number.</summary>
    [Fact]
    public void Who_makes_the_heat_does_not_hide_that_it_is_too_much()
    {
        var card = Show(new(70, 89.5, 35, 98, 15) { CpuLimit = 95, GpuCore = 89.5, GpuLimit = 90 }, new(35, [Browser], [new("game", 97, 8000)], [], 5));
        Assert.Equal(1, card.Also);
        Assert.Contains(Loc.T("trouble.heat.hot.step"), card.MoreText);
        var cpu = Show(new(94.5, 45, 20, 2, 15) { CpuLimit = 95, GpuLimit = 90 }, new(20, [new("encoder.exe", 16, 1, 1, 1) { OneCore = 1 }], [], [], 5));
        Assert.Contains(Loc.T("trouble.heat.limit.step"), cpu.MoreText);
        Assert.Equal(0, Show(new(72, 45, 27, 2, 15) { CpuLimit = 95 }, new(27, [new("backup.exe", 24, 2, 1, 1) { OneCore = 2 }], [], [], 5)).Also);
    }

    /// <summary>Six seconds are watched. Unpacking an archive lasts as long, and it was said to do so "all the time".</summary>
    [Fact]
    public void A_short_job_is_not_called_a_lasting_one()
    {
        string before = Loc.Instance.Language;
        try
        {
            foreach (var (language, doubt, always) in new[] { ("en", "in a minute", "all the time"), ("ru", "через минуту", "постоянно") })
            {
                Loc.Instance.SetLanguage(language);
                Assert.Contains(doubt, Loc.T("trouble.heat.by.core.step"));
                Assert.DoesNotContain(always, Loc.T("trouble.heat.by.core"));
            }
        }
        finally { Loc.Instance.SetLanguage(before); }
    }

    // ---- start ----

    /// <summary>Twelve seconds of work are two on a processor of eight cores. "Keep the processor busy for 12 s" was wrong there.</summary>
    [Fact]
    public void Work_of_all_cores_is_not_told_as_time_that_passes()
    {
        string before = Loc.Instance.Language;
        try
        {
            foreach (var (language, words) in new[] { ("en", "processor time"), ("ru", "процессорного времени") })
            {
                Loc.Instance.SetLanguage(language);
                Assert.Contains(words, OptimizationViewModel.BootSentence(new StartVerdict("many", ["A", "B", "C"], 5, 12)));
            }
        }
        finally { Loc.Instance.SetLanguage(before); }
    }
}
