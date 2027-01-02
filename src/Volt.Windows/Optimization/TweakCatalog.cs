using System.Management;
using Microsoft.Win32;
using static Microsoft.Win32.RegistryHive;

namespace Volt.Windows.Optimization;

/// <summary>
/// The list of settings Volt offers. Selection rules: documented Windows settings only, every change reversible,
/// nothing that weakens security (Defender, UAC, updates, firewall, VBS) and no "tweaks" without an effect that was measured or that Microsoft describes
/// (network throttling index, priority separation, Nagle, "RAM cleaners").
/// </summary>
public static class TweakCatalog
{
    private const string Cu = @"Software\Microsoft\Windows\CurrentVersion";
    /// <summary>What a company has fixed for its PCs holds, whatever the setting of the user says.</summary>
    private const string Policies = @"SOFTWARE\Policies\Microsoft\Windows\";

    public static List<Tweak> Create() =>
    [
        // ---- gaming ----
        new RegistryTweak
        {
            Id = "gamedvr", Category = "gaming", Recommended = true, Effect = TweakEffect.Immediate,
            // "Record what happened" only. AppCaptureEnabled would forbid recordings started by hand as well. Windows has it off unless
            // somebody has turned it on.
            Values = [new(CurrentUser, $@"{Cu}\GameDVR", "HistoricalCaptureEnabled", 0)],
            AlreadyInEffect = () => Number(CurrentUser, $@"{Cu}\GameDVR", "HistoricalCaptureEnabled") is null or 0 || Number(CurrentUser, $@"{Cu}\GameDVR", "AppCaptureEnabled") == 0
                || Number(LocalMachine, Policies + "GameDVR", "AllowGameDVR") == 0,
        },
        new RegistryTweak
        {
            Id = "gamemode", Category = "gaming", Recommended = true, Effect = TweakEffect.Immediate,
            Values = [new(CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled", 1)],
            AlreadyInEffect = () => Number(CurrentUser, @"Software\Microsoft\GameBar", "AutoGameModeEnabled") is null, // on unless turned off
        },
        new DirectXSettingTweak { Id = "windowedopt", Category = "gaming", Recommended = true, Effect = TweakEffect.Immediate, Setting = "SwapEffectUpgradeEnable", Desired = "1" },
        new RegistryTweak
        {
            Id = "hags", Category = "gaming", Recommended = false, NeedsAdmin = true, Effect = TweakEffect.Restart, Risk = TweakRisk.Moderate,
            Values = [new(LocalMachine, @"SYSTEM\CurrentControlSet\Control\GraphicsDrivers", "HwSchMode", 2)],
            Applicable = () =>
            {
                using var key = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\GraphicsDrivers");
                return key?.GetValue("HwSchMode") is not null;
            },
        },
        new RegistryTweak
        {
            Id = "mouseaccel", Category = "gaming", Recommended = false, Effect = TweakEffect.Immediate,
            Values =
            [
                new(CurrentUser, @"Control Panel\Mouse", "MouseSpeed", "0", RegistryValueKind.String),
                new(CurrentUser, @"Control Panel\Mouse", "MouseThreshold1", "0", RegistryValueKind.String),
                new(CurrentUser, @"Control Panel\Mouse", "MouseThreshold2", "0", RegistryValueKind.String),
            ],
            AfterChange = NativeSettings.ReloadMouse,
        },

        // ---- power ----
        // The highest clock stays the same; what it costs is heat and power at rest.
        new PowerPlanTweak { Id = "powerplan", Category = "power", Recommended = false, Retired = true, Effect = TweakEffect.Immediate },
        new HibernationTweak { Id = "hibernate", Category = "power", Recommended = false, NeedsAdmin = true, Effect = TweakEffect.Immediate, Risk = TweakRisk.Moderate },
        new RegistryTweak
        {
            Id = "faststartup", Category = "power", Recommended = false, NeedsAdmin = true, Effect = TweakEffect.Restart, Risk = TweakRisk.Moderate,
            Values = [new(LocalMachine, @"SYSTEM\CurrentControlSet\Control\Session Manager\Power", "HiberbootEnabled", 0)],
            Applicable = HibernationTweak.Enabled,
            Refused = () => Number(LocalMachine, Policies + "System", "HiberbootEnabled") == 1, // a policy that requires Fast Startup wins
        },

        // ---- interface ----
        new RegistryTweak
        {
            Id = "startupdelay", Category = "interface", Recommended = true, Effect = TweakEffect.Restart,
            // Measured on servers of GitHub: older builds wait 10 s, and the first value ends that. Since Windows 11 24H2 the Explorer
            // waits until the PC has calmed down, and only both together end it; the second alone brings the 10 s back.
            Values = [new(CurrentUser, $@"{Cu}\Explorer\Serialize", "StartupDelayInMSec", 0), new(CurrentUser, $@"{Cu}\Explorer\Serialize", "WaitForIdleState", 0)],
        },
        new RegistryTweak
        {
            Id = "menudelay", Category = "interface", Recommended = true, Effect = TweakEffect.Immediate,
            Values = [new(CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", "100", RegistryValueKind.String)],
            AfterChange = NativeSettings.ReloadMenuDelay,
            // Somebody who has set it lower must not get a slower menu.
            AlreadyInEffect = () => LowEnough(CurrentUser, @"Control Panel\Desktop", "MenuShowDelay", 100),
        },
        new RegistryTweak
        {
            Id = "animations", Category = "interface", Recommended = false, Effect = TweakEffect.Immediate,
            Values =
            [
                new(CurrentUser, @"Control Panel\Desktop\WindowMetrics", "MinAnimate", "0", RegistryValueKind.String),
                new(CurrentUser, $@"{Cu}\Explorer\Advanced", "TaskbarAnimations", 0),
            ],
            AfterChange = () => { NativeSettings.ReloadAnimation(); NativeSettings.Broadcast(); },
        },
        new RegistryTweak
        {
            // Only the look changes; nobody could measure a gain.
            Id = "transparency", Category = "interface", Recommended = false, Retired = true, Effect = TweakEffect.Immediate,
            Values = [new(CurrentUser, $@"{Cu}\Themes\Personalize", "EnableTransparency", 0)],
            AfterChange = NativeSettings.Broadcast,
        },
        new RegistryTweak
        {
            // Not recommended: without effect on some PCs with 26H2, and Start search stayed empty on some with 23H2 (April 2026).
            Id = "websearch", Category = "interface", Recommended = false, Effect = TweakEffect.SignOut,
            Values = [new(CurrentUser, @"Software\Policies\Microsoft\Windows\Explorer", "DisableSearchBoxSuggestions", 1)],
        },

        // ---- privacy and background ----
        new RegistryTweak
        {
            Id = "adid", Category = "privacy", Recommended = true, Effect = TweakEffect.Immediate,
            Values = [new(CurrentUser, $@"{Cu}\AdvertisingInfo", "Enabled", 0)],
            AlreadyInEffect = () => Number(LocalMachine, Policies + "AdvertisingInfo", "DisabledByGroupPolicy") == 1,
        },
        new RegistryTweak
        {
            Id = "suggestions", Category = "privacy", Recommended = true, Effect = TweakEffect.Immediate,
            Values =
            [
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SubscribedContent-338389Enabled", 0),
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SubscribedContent-310093Enabled", 0),
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SubscribedContent-338388Enabled", 0),
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SystemPaneSuggestionsEnabled", 0),
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SoftLandingEnabled", 0),
                new(CurrentUser, $@"{Cu}\Explorer\Advanced", "Start_IrisRecommendations", 0),
                // Suggested content in the Settings app.
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SubscribedContent-338393Enabled", 0),
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SubscribedContent-353694Enabled", 0),
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SubscribedContent-353696Enabled", 0),
                // Suggested apps that install themselves, "Let's finish setting up your device", and notifications called "Suggested".
                new(CurrentUser, $@"{Cu}\ContentDeliveryManager", "SilentInstalledAppsEnabled", 0),
                new(CurrentUser, $@"{Cu}\UserProfileEngagement", "ScoobeSystemSettingEnabled", 0),
                new(CurrentUser, $@"{Cu}\Notifications\Settings\Windows.SystemToast.Suggested", "Enabled", 0),
            ],
        },
        new GroupTweak([new RegistryTweak
        {
            Id = "telemetry", Category = "privacy", NeedsAdmin = true, Effect = TweakEffect.Restart,
            Values = [new(LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1)],
            // 0 sends even less.
            AlreadyInEffect = () => LowEnough(LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\DataCollection", "AllowTelemetry", 1),
        },
        new ServiceTweak { Id = "svc.diagtrack", Category = "privacy", Service = "DiagTrack", DesiredStart = 4, NeedsAdmin = true, Effect = TweakEffect.Immediate }])
        { Id = "diagnostics", Category = "privacy", Recommended = true, NeedsAdmin = true, Effect = TweakEffect.Restart },
        new RegistryTweak
        {
            // Start search and the Snipping Tool are such apps too and stop working for many people, Settings loses the switch for single
            // apps, and nobody has shown that anything gets faster.
            Id = "backgroundapps", Category = "privacy", Recommended = false, Retired = true, Effect = TweakEffect.Immediate, Risk = TweakRisk.Moderate,
            Values = [new(CurrentUser, $@"{Cu}\BackgroundAccessApplications", "GlobalUserDisabled", 1)],
        },

        // ---- services ----
        // Security: off by default, never recommended. Each one trades protection for speed or convenience.
        new DefenderTweak { Id = "defender", Category = "security", Risk = TweakRisk.Advanced, NeedsAdmin = true, Effect = TweakEffect.Immediate },
        new RegistryTweak
        {
            Id = "memintegrity", Category = "security", Risk = TweakRisk.Advanced, NeedsAdmin = true, Effect = TweakEffect.Restart,
            AlreadyInEffect = () => DeviceGuardState.Read().Hvci == false,
            Refused = () => DeviceGuardState.Read().Hvci == true && DeviceGuardState.RestartedSince(@"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity"),
            Values = [new(LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard\Scenarios\HypervisorEnforcedCodeIntegrity", "Enabled", 0)],
        },
        new RegistryTweak
        {
            Id = "vbs", Category = "security", Risk = TweakRisk.Advanced, NeedsAdmin = true, Effect = TweakEffect.Restart,
            AlreadyInEffect = () => DeviceGuardState.Read().Vbs == false,
            Refused = () => DeviceGuardState.Read().Vbs == true && DeviceGuardState.RestartedSince(@"SYSTEM\CurrentControlSet\Control\DeviceGuard"),
            Values = [new(LocalMachine, @"SYSTEM\CurrentControlSet\Control\DeviceGuard", "EnableVirtualizationBasedSecurity", 0)],
        },
        new RegistryTweak
        {
            // This and the one below took protection away and made nothing faster.
            Id = "smartscreen", Retired = true, Category = "security", Risk = TweakRisk.Advanced, NeedsAdmin = true, Effect = TweakEffect.Immediate,
            Values = [new(LocalMachine, @"SOFTWARE\Policies\Microsoft\Windows\System", "EnableSmartScreen", 0)],
        },
        new RegistryTweak
        {
            Id = "uacprompt", Retired = true, Category = "security", Risk = TweakRisk.Advanced, NeedsAdmin = true, Effect = TweakEffect.Immediate,
            // UAC itself (EnableLUA) stays on: turning it off breaks Store apps. Only the confirmation for administrators goes.
            Values = [new(LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "ConsentPromptBehaviorAdmin", 0),
                new(LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System", "PromptOnSecureDesktop", 0)],
        },
        new UpdatePauseTweak { Id = "wupause", Category = "security", Risk = TweakRisk.Moderate, NeedsAdmin = true, Effect = TweakEffect.Immediate },
        // Services that do not run unless something needs them, or take one megabyte: turning them off speeds up nothing and can only break something.
        new ServiceTweak { Id = "svc.dmwappush", Category = "services", Service = "dmwappushservice", DesiredStart = 4, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Immediate },
        new ServiceTweak { Id = "svc.mapsbroker", Category = "services", Service = "MapsBroker", DesiredStart = 3, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Restart },
        new ServiceTweak { Id = "svc.trkwks", Category = "services", Service = "TrkWks", DesiredStart = 3, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Restart },
        new ServiceTweak { Id = "svc.remoteregistry", Category = "services", Service = "RemoteRegistry", DesiredStart = 4, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Immediate },
        new ServiceTweak { Id = "svc.retaildemo", Category = "services", Service = "RetailDemo", DesiredStart = 4, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Immediate },
        new ServiceTweak { Id = "svc.wmpnetwork", Category = "services", Service = "WMPNetworkSvc", DesiredStart = 4, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Immediate },
        new ServiceTweak { Id = "svc.fax", Category = "services", Service = "Fax", DesiredStart = 4, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Immediate },
        new ServiceTweak
        {
            // Tried on Windows 11: the first program that looks for printers starts it again, so nothing is gained. On Windows Server
            // nobody starts it, and even "Print to PDF" is gone.
            Id = "svc.spooler", Category = "services", Service = "Spooler", DesiredStart = 3, Recommended = false, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Restart,
            Risk = TweakRisk.Moderate, Applicable = () => !HasRealPrinter(),
        },
        // Measured (tools/dev/settings-gain.ps1): 3,000 new documents cost the index some 20 s of processor time, once, and at rest it does next to
        // nothing. For that the search would be slow and incomplete for ever.
        new ServiceTweak { Id = "svc.wsearch", Category = "services", Service = "WSearch", DesiredStart = 4, Recommended = false, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Immediate, Risk = TweakRisk.Advanced },
        new ServiceTweak { Id = "svc.xbox", Category = "services", Service = "XblGameSave", DesiredStart = 4, Retired = true, NeedsAdmin = true, Effect = TweakEffect.Immediate, Risk = TweakRisk.Advanced },
    ];

    private static int? Number(RegistryHive hive, string path, string name)
    {
        using var key = RegistryTweak.Root(hive).OpenSubKey(path);
        return key?.GetValue(name) as int?;
    }

    /// <summary>Whether the present value already goes at least as far as Volt would.</summary>
    internal static bool LowEnough(RegistryHive hive, string path, string name, int wanted)
    {
        using var key = RegistryTweak.Root(hive).OpenSubKey(path);
        return key?.GetValue(name) is { } v && int.TryParse(Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture), out int now) && now >= 0 && now <= wanted;
    }

    /// <summary>A printer that is not one of the virtual ones Windows installs (PDF, XPS, OneNote, Fax).</summary>
    public static bool HasRealPrinter()
    {
        try
        {
            using var s = new ManagementObjectSearcher(@"\\.\root\cimv2", "SELECT Name, PortName FROM Win32_Printer");
            using var c = s.Get();
            foreach (ManagementBaseObject p in c)
            {
                using (p)
                {
                    string port = p["PortName"]?.ToString() ?? "";
                    string name = p["Name"]?.ToString() ?? "";
                    bool isVirtual = port is "PORTPROMPT:" or "nul:" or "SHRFAX:" || port.StartsWith("Microsoft.Office.OneNote", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("PDF", StringComparison.OrdinalIgnoreCase) || name.Contains("XPS", StringComparison.OrdinalIgnoreCase)
                        || name.Contains("OneNote", StringComparison.OrdinalIgnoreCase) || name.Contains("Fax", StringComparison.OrdinalIgnoreCase);
                    if (!isVirtual) return true;
                }
            }
            return false;
        }
        catch (Exception) { return true; }
    }
}
