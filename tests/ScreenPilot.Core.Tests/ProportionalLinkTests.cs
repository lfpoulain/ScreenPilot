using ScreenPilot.Core.Commands;
using Xunit;

namespace ScreenPilot.Core.Tests;

public class ProportionalLinkTests
{
    private static Dictionary<string, double> Round(IReadOnlyDictionary<string, double> targets) =>
        targets.ToDictionary(t => t.Key, t => Math.Round(t.Value));

    [Fact]
    public void Keeps_ratios_after_many_gestures_through_the_limits()
    {
        var link = new ProportionalLink<string>();
        var current = new Dictionary<string, double> { ["a"] = 20, ["b"] = 60 };

        // Allers-retours jusqu'aux butées, en repartant à chaque fois des valeurs arrondies.
        foreach (var position in new[] { 100.0, 2, 0, 75, 100, 1, 40 })
            current = Round(link.Targets(current, position));

        Assert.Equal(20, current["a"]);
        Assert.Equal(60, current["b"]);
    }

    [Fact]
    public void Clamps_to_the_limits_without_losing_the_ratio()
    {
        var link = new ProportionalLink<string>();
        var start = new Dictionary<string, double> { ["a"] = 30, ["b"] = 60 };

        var high = link.Targets(start, 90);
        Assert.Equal(60, high["a"], 3);
        Assert.Equal(100, high["b"], 3);

        var zero = link.Targets(high, 0);
        Assert.All(zero.Values, v => Assert.Equal(0, v));

        var back = link.Targets(zero, 45);
        Assert.Equal(30, back["a"], 3);
        Assert.Equal(60, back["b"], 3);
    }

    [Fact]
    public void Reset_takes_the_new_proportions()
    {
        var link = new ProportionalLink<string>();
        link.Targets(new Dictionary<string, double> { ["a"] = 20, ["b"] = 60 }, 40);

        link.Reset();
        var targets = link.Targets(new Dictionary<string, double> { ["a"] = 50, ["b"] = 50 }, 80);

        Assert.Equal(80, targets["a"], 3);
        Assert.Equal(80, targets["b"], 3);
    }

    [Fact]
    public void New_monitor_takes_new_proportions()
    {
        var link = new ProportionalLink<string>();
        link.Targets(new Dictionary<string, double> { ["a"] = 20, ["b"] = 60 }, 40);

        var targets = link.Targets(new Dictionary<string, double> { ["a"] = 20, ["b"] = 60, ["c"] = 40 }, 40);

        Assert.Equal(20, targets["a"], 3);
        Assert.Equal(40, targets["c"], 3);
    }

    [Fact]
    public void All_at_zero_moves_together()
    {
        var link = new ProportionalLink<string>();
        var targets = link.Targets(new Dictionary<string, double> { ["a"] = 0, ["b"] = 0 }, 30);

        Assert.Equal(30, targets["a"]);
        Assert.Equal(30, targets["b"]);
    }
}
