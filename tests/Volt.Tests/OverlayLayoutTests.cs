using Volt.Desktop.Services;

namespace Volt.Tests;

public class OverlayLayoutTests
{
    private static List<OverlayLine> Build(string[] items, string[]? order = null, params string[] missing) =>
        OverlayLayout.Build(items, order, i => missing.Contains(i) ? null : new OverlayValue(i), k => k.ToUpperInvariant());

    [Fact]
    public void Only_chosen_items_appear_and_a_group_is_one_line()
    {
        var lines = Build(["cpu.temp", "cpu.load", "fps"]);
        Assert.Equal(["frames", "cpu"], lines.Select(l => l.Group));
        Assert.Equal(["cpu.load", "cpu.temp"], lines[1].Values.Select(v => v.Text)); // fixed order inside a line
    }

    [Fact]
    public void Values_that_are_not_available_leave_no_gap_and_no_empty_line()
    {
        Assert.Equal(["cpu.load"], Assert.Single(Build(["cpu.load", "cpu.temp", "gpu.load"], null, "cpu.temp", "gpu.load")).Values.Select(v => v.Text));
        Assert.Empty(Build([]));
    }

    [Fact]
    public void The_order_of_the_user_wins_and_survives_unknown_or_new_groups()
    {
        Assert.Equal(["gpu", "frames"], Build(["fps", "gpu.load"], ["gpu", "removed-in-the-past", "gpu"]).Select(l => l.Group));
        Assert.Equal(OverlayLayout.Groups.Count, OverlayLayout.Order(["memory"]).Count);
        Assert.Equal("memory", OverlayLayout.Order(["memory"])[0]);
    }

    [Fact]
    public void Every_picked_sensor_has_its_own_line()
    {
        var lines = Build(["sensor:lhm/a", "fps", "sensor:lhm/b"]);
        Assert.Equal(["fps", "sensor:lhm/a", "sensor:lhm/b"], lines.Select(l => l.Values[0].Text));
    }

    [Fact]
    public void The_graph_is_not_text_and_the_game_has_its_own_line() =>
        Assert.Equal(["frames", "game"], Build(["graph", "fps", "game"]).Select(l => l.Group));

    [Fact]
    public void The_sets_contain_only_known_items()
    {
        foreach (string item in OverlayLayout.Minimal.Concat(OverlayLayout.Standard)) Assert.Contains(item, OverlayLayout.Full);
    }
}
