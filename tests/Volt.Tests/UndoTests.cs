using Microsoft.Win32;
using Volt.Windows.Optimization;

namespace Volt.Tests;

/// <summary>"Undo" promises the state from before. Everything here happens on a branch of its own; no real setting is touched.</summary>
public class UndoTests : IDisposable
{
    private readonly string _root = $@"Software\VoltTests\{Guid.NewGuid():N}";
    public void Dispose() => Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);

    /// <summary>Every key and value below the branch.</summary>
    private List<string> Dump()
    {
        var list = new List<string>();
        void Visit(RegistryKey key, string path)
        {
            list.Add(path);
            foreach (string name in key.GetValueNames())
            {
                object? v = key.GetValue(name, null, RegistryValueOptions.DoNotExpandEnvironmentNames);
                list.Add($"{path}|{name}|{key.GetValueKind(name)}|{(v is byte[] b ? Convert.ToHexString(b) : v is string[] a ? string.Join("¦", a) : v)}");
            }
            foreach (string sub in key.GetSubKeyNames()) { using var child = key.OpenSubKey(sub)!; Visit(child, path + "\\" + sub); }
        }
        using var root = Registry.CurrentUser.CreateSubKey(_root);
        Visit(root, "");
        return list.Order(StringComparer.Ordinal).ToList();
    }

    public static TheoryData<string> RegistryTweaks => [.. TweakCatalog.Create().SelectMany(t => t.Parts).OfType<RegistryTweak>().Select(t => t.Id)];

    [Theory]
    [MemberData(nameof(RegistryTweaks))]
    public void Every_registry_setting_comes_back_exactly(string id)
    {
        var real = TweakCatalog.Create().SelectMany(t => t.Parts).OfType<RegistryTweak>().Single(t => t.Id == id);
        var tweak = new RegistryTweak { Id = id, Category = "test", Values = real.Values.Select(v => v with { Hive = RegistryHive.CurrentUser, Path = $@"{_root}\{v.Hive}\{v.Path}" }).ToList() };
        (string What, object? Data, RegistryValueKind Kind)[] before =
        [
            ("no key", null, RegistryValueKind.None), ("key without the value", null, RegistryValueKind.DWord), ("number", 7, RegistryValueKind.DWord), ("large number", unchecked((int)0xFFFFFFFE), RegistryValueKind.DWord),
            ("text", "old", RegistryValueKind.String), ("text with a variable", @"%SystemRoot%\x", RegistryValueKind.ExpandString), ("bytes", new byte[] { 1, 0, 255 }, RegistryValueKind.Binary),
        ];
        foreach (var (what, data, kind) in before)
        {
            Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
            if (kind != RegistryValueKind.None)
                foreach (var v in tweak.Values)
                {
                    using var key = Registry.CurrentUser.CreateSubKey(v.Path);
                    key.SetValue("Neighbour", 1);
                    if (data is not null) key.SetValue(v.Name, data, kind);
                }
            var original = Dump();
            string backup = tweak.Capture();
            tweak.Apply();
            Assert.Equal(TweakState.Applied, tweak.Read());
            tweak.Restore(backup);
            Assert.True(original.SequenceEqual(Dump()), $"{id}, {what}: {string.Join("; ", Dump().Except(original).Concat(original.Except(Dump())).Take(4))}");
        }
    }

    /// <summary>A setting got a second value in a later version. Left behind alone, "WaitForIdleState" makes programs start ten seconds later.</summary>
    [Fact]
    public void A_note_of_an_older_version_takes_back_the_newer_value_too()
    {
        RegistryTweak Tweak(params string[] names) => new() { Id = "x", Category = "test", Values = names.Select(n => new RegistryTweak.Value(RegistryHive.CurrentUser, _root + @"\Serialize", n, 0)).ToList() };
        Registry.CurrentUser.DeleteSubKeyTree(_root, throwOnMissingSubKey: false);
        var original = Dump();
        string note = Tweak("Delay").Capture();
        Tweak("Delay").Apply();
        Assert.Equal(TweakState.NotApplied, Tweak("Delay", "Idle").Read()); // offered once more
        Tweak("Delay", "Idle").Apply();
        Tweak("Delay", "Idle").Restore(note);
        Assert.Equal(original, Dump());
    }

    [Theory]
    [InlineData("VRROptimizeEnable=0;", "VRROptimizeEnable=1;SwapEffectUpgradeEnable=1;AutoHDREnable=1;", "VRROptimizeEnable=1;AutoHDREnable=1;")]
    [InlineData("SwapEffectUpgradeEnable=0;", "SwapEffectUpgradeEnable=1;AutoHDREnable=1;", "SwapEffectUpgradeEnable=0;AutoHDREnable=1;")]
    [InlineData("", "SwapEffectUpgradeEnable=1;AutoHDREnable=1;", "AutoHDREnable=1;")]
    [InlineData("VRROptimizeEnable=0", null, "VRROptimizeEnable=0")] // nothing else changed: the old text to the letter
    [InlineData("", null, null)]
    public void Graphics_settings_made_later_survive_the_undo(string before, string? later, string? expected)
    {
        var tweak = new DirectXSettingTweak { Id = "dx", Category = "test", Setting = "SwapEffectUpgradeEnable", Desired = "1", RootPath = _root };
        using var key = Registry.CurrentUser.CreateSubKey(_root);
        if (before.Length > 0) key.SetValue(DirectXSettingTweak.ValueName, before);
        string backup = tweak.Capture();
        tweak.Apply();
        if (later is not null) key.SetValue(DirectXSettingTweak.ValueName, later);
        tweak.Restore(backup);
        Assert.Equal(expected, key.GetValue(DirectXSettingTweak.ValueName));
    }

    /// <summary>A service that exists only here and understands the commands of sc.exe.</summary>
    private sealed class PretendedService(int start, int delayed, bool running)
    {
        public (int Start, int Delayed, bool Running) Now = (start, delayed, running);
        public void Sc(string args, bool mustWork)
        {
            string last = args.Split(' ')[^1];
            if (args.StartsWith("stop ", StringComparison.Ordinal)) Now.Running = false;
            else if (args.StartsWith("start ", StringComparison.Ordinal)) Now.Running = true;
            else (Now.Start, Now.Delayed) = last switch { "auto" => (2, 0), "delayed-auto" => (2, 1), "demand" => (3, 0), "disabled" => (4, 0), _ => throw new InvalidOperationException(args) };
        }
    }

    [Theory]
    [InlineData(2, 0, true, 4)]
    [InlineData(2, 1, true, 4)]
    [InlineData(3, 0, false, 4)]
    [InlineData(3, 0, true, 4)]
    [InlineData(2, 1, true, 3)]
    public void A_service_is_configured_and_runs_as_before(int start, int delayed, bool running, int desired)
    {
        var service = new PretendedService(start, delayed, running);
        var tweak = new ServiceTweak { Id = "s", Category = "test", Service = "Pretended", DesiredStart = desired, Source = () => service.Now, Sc = service.Sc };
        string backup = tweak.Capture();
        tweak.Apply();
        Assert.Equal(TweakState.Applied, tweak.Read());
        tweak.Restore(backup);
        Assert.Equal((start, delayed, running), service.Now);
    }

    [Fact]
    public void Backups_of_older_versions_can_still_be_undone()
    {
        var service = new PretendedService(4, 0, false);
        new ServiceTweak { Id = "s", Category = "test", Service = "Pretended", DesiredStart = 4, Source = () => service.Now, Sc = service.Sc }.Restore("""{"Start":2,"Delayed":1}""");
        Assert.Equal((2, 1, false), service.Now);
        using (var key = Registry.CurrentUser.CreateSubKey(_root)) key.SetValue("V", 0);
        new RegistryTweak { Id = "r", Category = "test", Values = [] }.Restore($$"""[{"Hive":{{(int)RegistryHive.CurrentUser}},"Path":"{{_root.Replace("\\", "\\\\")}}","Name":"V","Existed":true,"Kind":4,"Data":"5"}]""");
        using var after = Registry.CurrentUser.OpenSubKey(_root)!;
        Assert.Equal(5, after.GetValue("V"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Power_plans_do_not_pile_up(bool alreadyThere)
    {
        const string balanced = "381b4222-f694-41f0-9685-ff5bb260df2e", own = "11111111-2222-3333-4444-555555555555";
        var plans = new Dictionary<string, string> { [balanced] = "Balanced" };
        if (alreadyThere) plans[own] = "AMD Ryzen High Performance";
        var before = plans.Keys.ToList();
        string active = balanced;
        string PowerCfg(string args, bool mustWork)
        {
            var a = args.Split(' ');
            if (a[0] == "/setactive") { Assert.Contains(a[1], plans.Keys); active = a[1]; }
            else if (a[0] == "/delete") { Assert.NotEqual(active, a[1]); plans.Remove(a[1]); }
            else if (a[0] == "-duplicatescheme") plans.Add(a[2], "High performance");
            return string.Join("\n", plans.Select(p => $"Power Scheme GUID: {p.Key}  ({p.Value})"));
        }
        var tweak = new PowerPlanTweak { Id = "p", Category = "test", PowerCfg = PowerCfg, ActiveGuid = () => active };
        for (int i = 0; i < 3; i++)
        {
            string backup = tweak.Capture();
            tweak.Apply();
            Assert.NotEqual(balanced, active);
            tweak.Restore(backup);
            Assert.Equal(balanced, active);
            Assert.Equal(before, plans.Keys);
        }
    }

    [Theory]
    [InlineData("0", true)]
    [InlineData("100", true)]
    [InlineData("400", false)]
    public void A_setting_that_already_goes_further_is_left_alone(string value, bool enough)
    {
        using (var key = Registry.CurrentUser.CreateSubKey(_root)) key.SetValue("Delay", value);
        Assert.Equal(enough, TweakCatalog.LowEnough(RegistryHive.CurrentUser, _root, "Delay", 100));
        Assert.False(TweakCatalog.LowEnough(RegistryHive.CurrentUser, _root, "Missing", 100));
    }

    [Fact]
    public void A_damaged_journal_is_kept_for_rescue()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "journal.json");
        File.WriteAllText(file, "[{\"Id\":\"hags\"");
        new OptimizationJournal(file).Record("a", "b");
        Assert.Equal("[{\"Id\":\"hags\"", File.ReadAllText(file + ".damaged"));
        Assert.NotNull(new OptimizationJournal(file).Find("a"));
    }

    /// <summary>The setting goes to the drive before the way back is forgotten.</summary>
    [Fact]
    public void The_way_back_is_forgotten_only_after_the_setting_is_safe()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "journal.json");
        bool? stillKnown = null;
        var journal = new OptimizationJournal(file) { Settle = () => stillKnown = new OptimizationJournal(file).Find("a") is not null };
        journal.Record("a", "old");
        Assert.Null(stillKnown);
        journal.Remove("a");
        Assert.True(stillKnown);
        Assert.Null(new OptimizationJournal(file).Find("a"));
    }

    private PolicyLift Block(string file) => new(Registry.CurrentUser, _root + @"\WindowsUpdate", file);

    [Theory]
    [InlineData(1, 1, true)]
    [InlineData(1, null, true)]
    [InlineData(null, 1, false)]
    [InlineData(null, 1, true)]
    public void A_block_of_updates_comes_back_also_after_a_crash(int? server, int? internet, bool au)
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "data", "block.json");
        using (var wu = Registry.CurrentUser.CreateSubKey(_root + @"\WindowsUpdate")) { wu.SetValue("WUServer", "http://nowhere"); if (internet is { } v) wu.SetValue("DoNotConnectToWindowsUpdateInternetLocations", v); }
        if (au) using (var k = Registry.CurrentUser.CreateSubKey(_root + @"\WindowsUpdate\AU")) if (server is { } v) k.SetValue("UseWUServer", v);
        var original = Dump();
        Assert.True(Block(file).Lift());
        Assert.NotEqual(original, Dump());
        // Here the PC goes down; the next start of Volt knows only the file.
        Assert.True(Block(file).Pending);
        Assert.True(Block(file).Restore());
        Assert.Equal(original, Dump());
        Assert.False(File.Exists(file));
        Assert.False(Block(file).Restore());
    }

    [Fact]
    public void A_block_that_could_not_be_put_back_is_not_lifted()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "block.json");
        using (var k = Registry.CurrentUser.CreateSubKey(_root + @"\WindowsUpdate\AU")) k.SetValue("UseWUServer", "1"); // text instead of a number
        var original = Dump();
        Assert.False(Block(file).Lift());
        Assert.Equal(original, Dump());
        File.WriteAllText(file, "{ cut"); // went down while the note was written: nothing had been changed yet
        Assert.False(Block(file).Restore());
        Assert.Equal(original, Dump());
        Assert.False(File.Exists(file));
    }

    /// <summary>A virus scanner may hold the file at the start. That must never cost the way back.</summary>
    [Fact]
    public void A_journal_that_was_held_at_the_start_is_not_written_over()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "journal.json");
        new OptimizationJournal(file).Record("old", "before");
        OptimizationJournal journal;
        using (new FileStream(file, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            journal = new OptimizationJournal(file) { Patience = TimeSpan.Zero };
            Assert.Throws<IOException>(() => journal.Record("new", "x")); // not noted, so nothing may be changed
        }
        // Free again: the same journal goes on with everything it knew.
        journal.Record("new", "x");
        Assert.Equal(["old", "new"], new OptimizationJournal(file).Entries.Select(e => e.Id));
        Assert.Equal("before", journal.Find("old")!.Backup);
    }

    [Fact]
    public void What_could_not_be_noted_is_not_taken_for_noted()
    {
        using var dir = new TempDir();
        string file = Path.Combine(dir.Path, "journal.json");
        var journal = new OptimizationJournal(file) { Patience = TimeSpan.Zero };
        journal.Record("old", "before");
        using (new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read)) // can be read, but not replaced
        {
            Assert.ThrowsAny<Exception>(() => journal.Record("new", "x"));
            Assert.Null(journal.Find("new"));
            Assert.ThrowsAny<Exception>(() => journal.Record("new", "x")); // the second attempt fails as well instead of passing silently
        }
        journal.Record("new", "x");
        Assert.Equal(["old", "new"], new OptimizationJournal(file).Entries.Select(e => e.Id));
    }

    /// <summary>Found by undoing every setting on a real Windows (tools/dev/tweaks-test.ps1).</summary>
    [Theory]
    [InlineData(3, 1, true)]
    [InlineData(3, 0, false)]
    [InlineData(2, 1, false)] // sc.exe does this one itself
    public void A_manual_service_keeps_its_mark_delayed(int start, int delayed, bool marked)
    {
        bool called = false;
        var tweak = new ServiceTweak { Id = "x", Category = "services", Service = "x", DesiredStart = 4, Source = () => (start, delayed, false), Sc = (_, _) => { }, MarkDelayed = _ => called = true };
        tweak.Restore(tweak.Capture());
        Assert.Equal(marked, called);
    }

    [Fact]
    public void A_graphics_setting_leaves_no_empty_key_behind()
    {
        string root = @"Software\VoltTests-" + Guid.NewGuid().ToString("N");
        try
        {
            var tweak = new DirectXSettingTweak { Id = "x", Category = "gaming", Setting = "SwapEffectUpgradeEnable", Desired = "1", RootPath = root + @"\DirectX\UserGpuPreferences" };
            string backup = tweak.Capture();
            tweak.Apply();
            tweak.Restore(backup);
            using (var gone = Registry.CurrentUser.OpenSubKey(root)) Assert.Null(gone);
            tweak.Apply();
            tweak.Restore("[\"\"]"); // noted by an older version
            using var there = Registry.CurrentUser.OpenSubKey(root + @"\DirectX\UserGpuPreferences");
            Assert.NotNull(there);
        }
        finally { Registry.CurrentUser.DeleteSubKeyTree(root, throwOnMissingSubKey: false); }
    }
}
