using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Tests;

public sealed class InternalPanelTests
{
    private static readonly ILogger Log = new LoggerConfiguration().CreateLogger();
    private const string PanelInstance = @"DISPLAY\BOE0812\4&1a2b&0&UID8388688_0";

    private sealed class FakeWmi : IInternalBrightness
    {
        public int Value = 40;
        public bool Fail;
        public List<int> Writes = new();

        public IReadOnlyList<InternalPanel> List() => new[] { new InternalPanel(PanelInstance, Value) };

        public int Get(string instanceName) => Fail ? throw new InvalidOperationException("WMI") : Value;

        public void Set(string instanceName, int value)
        {
            if (Fail) throw new InvalidOperationException("WMI");
            Value = value;
            Writes.Add(value);
        }
    }

    private static (FakeDdcBackend Inner, FakeWmi Wmi, MonitorRegistry Registry, CommandService Commands) Create()
    {
        var inner = FakeDdcBackend.CreateDefault();
        foreach (var m in inner.Monitors) { m.Latency = TimeSpan.Zero; m.CapabilitiesLatency = TimeSpan.Zero; }
        // La dalle d'un portable : dans l'énumération dxva2, mais muette en DDC.
        inner.Monitors.Add(new FakeMonitor
        {
            Description = "Generic PnP Monitor",
            Edid = new EdidInfo("BOE", "0812", "0", null, PanelInstance),
            DdcSupported = false,
            Latency = TimeSpan.Zero,
            CapabilitiesLatency = TimeSpan.Zero,
        });
        var wmi = new FakeWmi();
        var backend = new InternalPanelBackend(inner, wmi, Log);
        var state = new StateStore();
        var registry = new MonitorRegistry(backend, CapabilitiesCache.Disabled, state, Log);
        return (inner, wmi, registry, new CommandService(registry, state, Log));
    }

    [Fact]
    public async Task Internal_panel_is_controllable_through_wmi_brightness()
    {
        var (_, wmi, registry, commands) = Create();
        using (registry)
        {
            await registry.RefreshAsync();
            await registry.EnsureAllDetectedAsync();
            var panel = registry.Monitors[3];

            Assert.Equal(InternalPanelBackend.DefaultName, panel.Name);
            Assert.Equal(MonitorStatus.Ok, commands.State.Get(panel.Key).Status);
            Assert.Empty(panel.Capabilities!.InputSources);

            var state = await commands.ReadStateAsync(panel);
            Assert.Equal(40, state.Brightness);
            Assert.Null(state.Input);

            await commands.SetBrightnessAsync(panel, 15, relative: true);
            Assert.Equal(55, wmi.Value);
        }
    }

    [Fact]
    public async Task Internal_panel_refuses_other_codes_and_reports_wmi_failures()
    {
        var (_, wmi, registry, commands) = Create();
        using (registry)
        {
            await registry.RefreshAsync();
            var panel = registry.Monitors[3];

            await Assert.ThrowsAsync<DdcException>(() => panel.Queue.GetVcpAsync(VcpCodes.InputSource));
            wmi.Fail = true;
            await Assert.ThrowsAsync<DdcException>(() => commands.ReadStateAsync(panel));
        }
    }

    [Fact]
    public async Task External_monitors_still_go_through_ddc()
    {
        var (inner, wmi, registry, commands) = Create();
        using (registry)
        {
            await registry.RefreshAsync();
            await commands.SetBrightnessAsync(registry.Monitors[0], 70, relative: false);

            Assert.Equal(70u, inner.Monitors[0].Values[VcpCodes.Brightness].Current);
            Assert.Empty(wmi.Writes);
        }
    }
}
