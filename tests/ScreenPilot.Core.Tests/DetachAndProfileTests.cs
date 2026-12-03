using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Tests;

public sealed class DetachAndProfileTests
{
    private static readonly ILogger Log = new LoggerConfiguration().CreateLogger();

    private sealed class Rig : IDisposable
    {
        public FakeDdcBackend Backend = FakeDdcBackend.CreateDefault();
        public StateStore State = new();
        public AppConfig Config = new();
        public MonitorRegistry Registry = null!;
        public CommandService Commands = null!;
        public ProfileService Profiles = null!;

        public static async Task<Rig> CreateAsync()
        {
            var rig = new Rig();
            foreach (var m in rig.Backend.Monitors) { m.Latency = TimeSpan.Zero; m.CapabilitiesLatency = TimeSpan.Zero; }
            rig.Registry = new MonitorRegistry(rig.Backend, CapabilitiesCache.Disabled, rig.State, Log);
            rig.Commands = new CommandService(rig.Registry, rig.State, Log);
            rig.Profiles = new ProfileService(rig.Commands, () => rig.Config, Log);
            await rig.Registry.RefreshAsync();
            await rig.Registry.EnsureAllDetectedAsync();
            return rig;
        }

        public FakeMonitor FakeLg => Backend.Monitors[1];

        public void Dispose() => Registry.Dispose();
    }

    [Fact]
    public async Task Monitor_lost_after_input_switch_stays_detached_and_can_be_brought_back()
    {
        using var rig = await Rig.CreateAsync();
        var lg = rig.Registry.Monitors[1];

        await rig.Commands.SetInputAsync(lg, 0x11);   // LG part sur une autre source et disparaît
        await rig.Registry.RefreshAsync();

        var detached = rig.Registry.FindByKey(lg.Key);
        Assert.NotNull(detached);
        Assert.True(detached!.IsDetached);
        Assert.Equal((byte)0xD0, detached.ReturnInput);
        Assert.Equal(MonitorStatus.OnOtherSource, rig.State.Get(lg.Key).Status);
        Assert.Equal(3, rig.Registry.Monitors.Count);

        // Le handle conservé répond encore : retour vers la source de ce PC.
        await rig.Commands.SetInputAsync(detached, detached.ReturnInput!.Value);
        Assert.True(rig.FakeLg.Present);
        Assert.False(detached.ReturnFailed);

        await rig.Registry.RefreshAsync();
        var back = rig.Registry.FindByKey(lg.Key)!;
        Assert.False(back.IsDetached);
        Assert.NotSame(detached, back);
        Assert.Equal(3, rig.Registry.Monitors.Count);
    }

    [Fact]
    public async Task Return_failure_is_reported_when_the_monitor_stops_listening()
    {
        using var rig = await Rig.CreateAsync();
        rig.FakeLg.RespondsWhileAway = false;
        var lg = rig.Registry.Monitors[1];

        await rig.Commands.SetInputAsync(lg, 0x11);
        await rig.Registry.RefreshAsync();
        var detached = rig.Registry.FindByKey(lg.Key)!;

        await Assert.ThrowsAsync<DdcException>(() => rig.Commands.SetInputAsync(detached, 0xD0));
        Assert.True(detached.ReturnFailed);
        Assert.Equal(MonitorStatus.OnOtherSource, rig.State.Get(lg.Key).Status);
    }

    [Fact]
    public async Task Monitor_unplugged_without_recent_switch_simply_disappears()
    {
        using var rig = await Rig.CreateAsync();
        rig.FakeLg.Present = false;

        await rig.Registry.RefreshAsync();

        Assert.Equal(2, rig.Registry.Monitors.Count);
        Assert.Null(rig.Registry.FindByKey(new MonitorKey("GSM", "5B7F", "UID4357")));
    }

    [Fact]
    public async Task Successive_switches_keep_the_original_input_as_return_target()
    {
        using var rig = await Rig.CreateAsync();
        var proart = rig.Registry.Monitors[0];
        rig.Backend.Monitors[0].DisappearOnInputChange = false;

        await rig.Commands.SetInputAsync(proart, 0x11);
        rig.Backend.Monitors[0].DisappearOnInputChange = true;
        rig.Backend.Monitors[0].HomeInput = 0x0F;
        await rig.Commands.SetInputAsync(proart, 0x12);
        await rig.Registry.RefreshAsync();

        Assert.Equal((byte)0x0F, rig.Registry.FindByKey(proart.Key)!.ReturnInput);
    }

    [Fact]
    public async Task Profile_sets_brightness_then_input_and_skips_absent_monitors()
    {
        using var rig = await Rig.CreateAsync();
        var proart = rig.Registry.Monitors[0];
        rig.Config.GetOrAdd(proart.Key.ToString()).Inputs["11"] = new InputConfig { Name = "Mac" };
        rig.Config.Profiles["Mac sur ProArt"] = new Dictionary<string, ProfileTarget>
        {
            [proart.Key.ToString()] = new() { Input = "Mac", Brightness = 60 },
            ["ABS-0000-ENT"] = new() { Brightness = 10 },
        };

        var result = await rig.Profiles.ApplyAsync("mac sur proart");

        Assert.True(result.Found);
        Assert.Equal("Mac sur ProArt", result.Profile);
        Assert.Equal(1, result.AppliedCount);
        Assert.Contains(result.Steps, s => !s.Applied && s.Detail == "écran non connecté");
        Assert.Equal(60u, rig.Backend.Monitors[0].Values[VcpCodes.Brightness].Current);
        Assert.Equal(0x11u, rig.Backend.Monitors[0].Values[VcpCodes.InputSource].Current);

        var calls = rig.Backend.Calls.Where(c => c.Operation == "set").Select(c => c.Code).ToList();
        Assert.True(calls.IndexOf(VcpCodes.Brightness) < calls.IndexOf(VcpCodes.InputSource), "luminosité avant la source");
    }

    [Fact]
    public async Task Profile_uses_the_given_input_switcher_and_skips_unchanged_inputs()
    {
        using var rig = await Rig.CreateAsync();
        var proart = rig.Registry.Monitors[0];
        await rig.Commands.ReadStateAsync(proart);
        rig.Config.Profiles["Jour"] = new Dictionary<string, ProfileTarget>
        {
            [proart.Key.ToString()] = new() { Input = "0F" },
            [rig.Registry.Monitors[1].Key.ToString()] = new() { Input = "HDMI1" },
        };
        var switched = new List<(string, byte)>();

        var result = await rig.Profiles.ApplyAsync("Jour", (m, input) =>
        {
            switched.Add((m.Name, input));
            return Task.CompletedTask;
        });

        Assert.True(result.AllApplied);
        Assert.Equal(new[] { ("LG HDR 4K", (byte)0x11) }, switched);
    }

    [Fact]
    public async Task Profile_is_reapplied_when_the_monitor_came_back_on_its_own()
    {
        using var rig = await Rig.CreateAsync();
        var lg = rig.Registry.Monitors[1];
        rig.Config.Profiles["Mac"] = new Dictionary<string, ProfileTarget> { [lg.Key.ToString()] = new() { Input = "HDMI1" } };

        await rig.Profiles.ApplyAsync("Mac");          // LG part sur le Mac et disparaît
        await rig.Registry.RefreshAsync();
        Assert.True(rig.Registry.FindByKey(lg.Key)!.IsDetached);

        // Mac débranché : l'écran revient seul sur l'entrée de ce PC.
        rig.FakeLg.Values[VcpCodes.InputSource] = (0xD0, 0xFF);
        rig.FakeLg.Present = true;
        await rig.Registry.RefreshAsync();
        Assert.False(rig.Registry.FindByKey(lg.Key)!.IsDetached);

        var switched = new List<byte>();
        var result = await rig.Profiles.ApplyAsync("Mac", (m, input) => { switched.Add(input); return Task.CompletedTask; });

        Assert.True(result.AllApplied);
        Assert.Equal(new byte[] { 0x11 }, switched);
    }

    [Fact]
    public async Task Profile_checks_the_monitor_when_the_cached_input_already_matches()
    {
        using var rig = await Rig.CreateAsync();
        var proart = rig.Registry.Monitors[0];
        rig.Backend.Monitors[0].DisappearOnInputChange = false;
        rig.Config.Profiles["Mac"] = new Dictionary<string, ProfileTarget> { [proart.Key.ToString()] = new() { Input = "HDMI1" } };
        await rig.Profiles.ApplyAsync("Mac");

        // L'écran repasse seul sur DP1 sans disparaître de l'énumération.
        rig.Backend.Monitors[0].Values[VcpCodes.InputSource] = (0x0F, 0x13);
        await rig.Profiles.ApplyAsync("Mac");

        Assert.Equal(0x11u, rig.Backend.Monitors[0].Values[VcpCodes.InputSource].Current);
    }

    [Fact]
    public async Task Unknown_profile_is_reported()
    {
        using var rig = await Rig.CreateAsync();

        var result = await rig.Profiles.ApplyAsync("Inexistant");

        Assert.False(result.Found);
    }

    [Fact]
    public async Task Capture_records_input_and_brightness_of_controllable_monitors()
    {
        using var rig = await Rig.CreateAsync();
        foreach (var m in rig.Registry.Monitors.Take(2)) await rig.Commands.ReadStateAsync(m);

        var captured = rig.Profiles.CaptureCurrent();

        Assert.Equal(2, captured.Count);
        Assert.Equal("0F", captured[rig.Registry.Monitors[0].Key.ToString()].Input);
        Assert.Equal(50, captured[rig.Registry.Monitors[0].Key.ToString()].Brightness);
        Assert.Equal("D0", captured[rig.Registry.Monitors[1].Key.ToString()].Input);
    }
}
