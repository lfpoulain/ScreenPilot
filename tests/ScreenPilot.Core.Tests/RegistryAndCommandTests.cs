using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Tests;

public sealed class RegistryAndCommandTests : IDisposable
{
    private static readonly ILogger Log = new LoggerConfiguration().CreateLogger();
    private readonly string _cacheDir = Path.Combine(Path.GetTempPath(), "ScreenPilotTests", Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_cacheDir)) Directory.Delete(_cacheDir, recursive: true);
    }

    private static FakeDdcBackend FastDefault()
    {
        var backend = FakeDdcBackend.CreateDefault();
        foreach (var m in backend.Monitors)
        {
            m.Latency = TimeSpan.Zero;
            m.CapabilitiesLatency = TimeSpan.Zero;
        }
        return backend;
    }

    private (MonitorRegistry Registry, CommandService Commands, StateStore State) Create(FakeDdcBackend backend, bool cache = false)
    {
        var state = new StateStore();
        var registry = new MonitorRegistry(backend, cache ? new CapabilitiesCache(_cacheDir) : CapabilitiesCache.Disabled, state, Log);
        return (registry, new CommandService(registry, state, Log), state);
    }

    [Fact]
    public async Task Refresh_finds_monitors_and_detects_ddc_on_demand()
    {
        var (registry, _, state) = Create(FastDefault());
        using (registry)
        {
            await registry.RefreshAsync();
            Assert.Equal(3, registry.Monitors.Count);
            Assert.All(registry.Monitors, m => Assert.Equal(MonitorStatus.Unknown, state.Get(m.Key).Status));

            await registry.EnsureAllDetectedAsync();

            Assert.Equal(MonitorStatus.Ok, state.Get(registry.Monitors[0].Key).Status);
            Assert.Equal(MonitorStatus.Ok, state.Get(registry.Monitors[1].Key).Status);
            Assert.Equal(MonitorStatus.NoDdc, state.Get(registry.Monitors[2].Key).Status);
            Assert.Equal("PA27A", registry.Monitors[0].Capabilities?.Model);
        }
    }

    [Fact]
    public async Task Resolve_by_index_key_name_and_model()
    {
        var (registry, _, _) = Create(FastDefault());
        using (registry)
        {
            await registry.RefreshAsync();
            await registry.EnsureAllDetectedAsync();

            Assert.Equal(0, registry.Resolve("0")?.Index);
            Assert.Equal(0, registry.Resolve("aus-27a1-fake000001")?.Index);
            Assert.Equal(0, registry.Resolve("pa27a")?.Index);
            Assert.Equal(1, registry.Resolve("LG HDR 4K")?.Index);
            Assert.Equal(1, registry.Resolve("27UL850")?.Index);
            Assert.Null(registry.Resolve("7"));
            Assert.Null(registry.Resolve("inconnu"));
        }
    }

    [Fact]
    public async Task Same_model_twice_is_ambiguous_by_name_but_not_by_key()
    {
        var backend = new FakeDdcBackend();
        backend.Monitors.Add(new FakeMonitor { Description = "A", Edid = new EdidInfo("AUS", "2760", "S1", "PA27A", @"DISPLAY\AUS2760\1&UID1_0") });
        backend.Monitors.Add(new FakeMonitor { Description = "B", Edid = new EdidInfo("AUS", "2760", "S2", "PA27A", @"DISPLAY\AUS2760\1&UID2_0") });
        var (registry, _, _) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();

            Assert.Null(registry.Resolve("PA27A"));
            Assert.Equal(1, registry.Resolve("AUS-2760-S2")?.Index);
        }
    }

    [Fact]
    public async Task Monitor_without_edid_gets_fallback_key_from_capabilities()
    {
        var backend = new FakeDdcBackend();
        var m = new FakeMonitor { Description = "Generic PnP Monitor", Capabilities = "(model(PA27A)vcp(10))", CapabilitiesLatency = TimeSpan.Zero, Latency = TimeSpan.Zero };
        m.Values[VcpCodes.Brightness] = (40, 100);
        backend.Monitors.Add(m);
        var (registry, _, _) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();

            Assert.Equal("CAPS-PA27A-0", registry.Monitors[0].Key.ToString());
        }
    }

    [Fact]
    public async Task Capabilities_are_read_once_then_served_from_cache()
    {
        var backend = FastDefault();
        var (registry, _, _) = Create(backend, cache: true);
        using (registry)
        {
            await registry.RefreshAsync();
            await registry.EnsureAllDetectedAsync();
        }
        var firstCaps = backend.Calls.Count(c => c.Operation == "caps" && c.Monitor.StartsWith("ProArt"));

        var (registry2, _, _) = Create(backend, cache: true);
        using (registry2)
        {
            await registry2.RefreshAsync();
            await registry2.EnsureAllDetectedAsync();
            Assert.Equal("PA27A", registry2.Monitors[0].Capabilities?.Model);
        }
        var totalCaps = backend.Calls.Count(c => c.Operation == "caps" && c.Monitor.StartsWith("ProArt"));

        Assert.Equal(1, firstCaps);
        Assert.Equal(1, totalCaps);
    }

    [Fact]
    public async Task Relative_brightness_is_clamped()
    {
        var backend = FastDefault();
        var (registry, commands, _) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();
            var proart = registry.Monitors[0];

            var up = await commands.SetBrightnessAsync(proart, 80, relative: true);
            Assert.Equal(100, up.Brightness);

            var down = await commands.SetBrightnessAsync(proart, -500, relative: true);
            Assert.Equal(0, down.Brightness);

            var abs = await commands.SetBrightnessAsync(proart, 42, relative: false);
            Assert.Equal(42, abs.Brightness);
        }
        Assert.Equal(42u, backend.Monitors[0].Values[VcpCodes.Brightness].Current);
    }

    [Fact]
    public async Task Non_standard_input_code_is_sent_anyway()
    {
        var backend = FastDefault();
        var (registry, commands, state) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();
            await registry.EnsureAllDetectedAsync();
            var lg = registry.Monitors[1];

            var read = await commands.ReadStateAsync(lg);
            Assert.Equal((byte)0xD0, read.Input);

            await commands.SetInputAsync(lg, 0x90);
            Assert.Equal((byte)0x90, state.Get(lg.Key).Input);
        }
        Assert.Equal(0x90u, backend.Monitors[1].Values[VcpCodes.InputSource].Current);
    }

    [Fact]
    public async Task Monitor_that_disappears_after_input_switch_is_kept_detached_at_the_end()
    {
        var backend = FastDefault();
        var (registry, commands, _) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();
            await commands.SetInputAsync(registry.Monitors[1], 0x11);

            await registry.RefreshAsync();

            Assert.Equal(3, registry.Monitors.Count);
            Assert.Equal(2, registry.Monitors.Count(m => !m.IsDetached));
            Assert.Equal("LG HDR 4K", registry.Monitors[^1].Name);
            Assert.True(registry.Monitors[^1].IsDetached);
            Assert.Equal(2, registry.Monitors[^1].Index);
        }
    }

    [Fact]
    public async Task High_bits_in_input_are_masked_but_raw_is_kept()
    {
        var backend = FastDefault();
        backend.Monitors[0].Values[VcpCodes.InputSource] = (0x0211, 0xFFFF);
        var (registry, commands, _) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();
            var state = await commands.ReadStateAsync(registry.Monitors[0]);

            Assert.Equal((byte)0x11, state.Input);
            Assert.Equal(0x0211u, state.InputRaw);
        }
    }

    [Fact]
    public async Task Failure_marks_monitor_as_not_responding()
    {
        var backend = FastDefault();
        var (registry, commands, state) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();
            var proart = registry.Monitors[0];
            backend.Monitors[0].FailNextCalls = 10;

            await Assert.ThrowsAsync<DdcException>(() => commands.SetBrightnessAsync(proart, 10, relative: false));
            Assert.Equal(MonitorStatus.NoResponse, state.Get(proart.Key).Status);
        }
    }

    [Fact]
    public async Task Live_brightness_updates_state_at_once_and_writes_only_the_last_value()
    {
        var backend = FastDefault();
        var (registry, commands, state) = Create(backend);
        using (registry)
        {
            await registry.RefreshAsync();
            var proart = registry.Monitors[0];
            await commands.ReadStateAsync(proart);

            Task last = Task.CompletedTask;
            for (var v = 51; v <= 90; v++)
            {
                last = commands.SetBrightnessLiveAsync(proart, v);
                Assert.Equal(v, state.Get(proart.Key).Brightness);
            }
            await last;
        }

        var writes = backend.Calls.Where(c => c.Operation == "set").ToList();
        Assert.InRange(writes.Count, 1, 3);
        Assert.Equal(90u, backend.Monitors[0].Values[VcpCodes.Brightness].Current);
    }

    [Fact]
    public async Task State_changes_are_published()
    {
        var (registry, commands, state) = Create(FastDefault());
        var events = new List<MonitorState>();
        state.Changed += events.Add;
        using (registry)
        {
            await registry.RefreshAsync();
            await commands.SetBrightnessAsync(registry.Monitors[0], 70, relative: false);
        }

        Assert.Contains(events, e => e.Brightness == 70);
    }
}
