using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Tests;

public sealed class BrightnessControllerTests
{
    private static readonly ILogger Log = new LoggerConfiguration().CreateLogger();

    private sealed class Rig : IDisposable
    {
        public DateTime Now = new(2026, 1, 1);
        public FakeDdcBackend Backend = FakeDdcBackend.CreateDefault();
        public AppConfig Config = new();
        public MonitorRegistry Registry = null!;
        public CommandService Commands = null!;
        public BrightnessController Controller = null!;
        public List<BrightnessFeedback> Feedback = new();

        public static async Task<Rig> CreateAsync()
        {
            var rig = new Rig();
            foreach (var m in rig.Backend.Monitors) { m.Latency = TimeSpan.Zero; m.CapabilitiesLatency = TimeSpan.Zero; }
            var state = new StateStore();
            rig.Registry = new MonitorRegistry(rig.Backend, CapabilitiesCache.Disabled, state, Log);
            rig.Commands = new CommandService(rig.Registry, state, Log);
            rig.Controller = new BrightnessController(rig.Commands, () => rig.Config, Log, () => rig.Now);
            rig.Controller.Feedback += f =>
            {
                lock (rig.Feedback) rig.Feedback.Add(f); // plusieurs écrans en parallèle
            };
            await rig.Registry.RefreshAsync();
            return rig;
        }

        public MonitorEntry ProArt => Registry.Monitors[0];

        public async Task GestureAsync(int sign, StepKind kind = StepKind.Normal, int spacingMs = 150, MonitorEntry? monitor = null)
        {
            Now = Now.AddMilliseconds(spacingMs);
            await Controller.AdjustAsync(new[] { monitor ?? ProArt }, sign, kind);
        }

        public void Dispose() => Registry.Dispose();
    }

    [Theory]
    [InlineData(50, -5, 5, 100, 45)]
    [InlineData(7, -5, 5, 100, 5)]    // plancher
    [InlineData(3, -5, 5, 100, 3)]    // déjà sous le plancher : ne remonte pas en descendant
    [InlineData(3, 5, 5, 100, 8)]     // sous le plancher : peut remonter
    [InlineData(98, 5, 5, 100, 100)]  // plafond
    [InlineData(100, 5, 5, 80, 100)]  // déjà au-dessus du plafond : ne bouge pas en montant
    [InlineData(100, -5, 5, 80, 95)]  // ... mais peut descendre
    public void Delta_respects_bounds_without_moving_backwards(int current, int delta, int low, int high, int expected)
    {
        Assert.Equal(expected, BrightnessController.ApplyDelta(current, delta, low, high));
    }

    [Fact]
    public void Bounds_are_percent_of_monitor_maximum()
    {
        Assert.Equal((5, 100), BrightnessController.Bounds(null, 100));
        Assert.Equal((10, 200), BrightnessController.Bounds(new MonitorConfig { BrightnessMin = 5, BrightnessMax = 100 }, 200));
        Assert.Equal((0, 50), BrightnessController.Bounds(new MonitorConfig { BrightnessMin = 0, BrightnessMax = 50 }, 100));
    }

    [Fact]
    public async Task Unknown_brightness_is_read_once_then_accumulated_locally()
    {
        using var rig = await Rig.CreateAsync();

        await rig.GestureAsync(-1);
        await rig.GestureAsync(-1);
        await rig.GestureAsync(-1);

        Assert.Equal(new[] { 45, 40, 35 }, rig.Feedback.Select(f => f.Value));
        Assert.Single(rig.Backend.Calls, c => c.Operation == "get" && c.Code == VcpCodes.Brightness);
        await WaitForWritesAsync();
        Assert.Equal(35u, rig.Backend.Monitors[0].Values[VcpCodes.Brightness].Current);
    }

    [Fact]
    public async Task Floor_stops_at_five_percent_by_default()
    {
        using var rig = await Rig.CreateAsync();

        for (var i = 0; i < 15; i++) await rig.GestureAsync(-1);

        Assert.Equal(5, rig.Feedback[^1].Value);
        await WaitForWritesAsync();
        Assert.Equal(5u, rig.Backend.Monitors[0].Values[VcpCodes.Brightness].Current);
    }

    [Fact]
    public async Task Fast_gestures_double_the_step_but_not_the_fine_step()
    {
        using var rig = await Rig.CreateAsync();

        for (var i = 0; i < 6; i++) await rig.GestureAsync(+1, spacingMs: 40);
        // 4 premiers gestes : +5 ; au-delà de 3 gestes en 300 ms : +10.
        Assert.Equal(new[] { 55, 60, 65, 75, 85, 95 }, rig.Feedback.Select(f => f.Value));

        rig.Feedback.Clear();
        for (var i = 0; i < 6; i++) await rig.GestureAsync(-1, StepKind.Fine, spacingMs: 40);
        Assert.Equal(new[] { 94, 93, 92, 91, 90, 89 }, rig.Feedback.Select(f => f.Value));
    }

    [Fact]
    public async Task Acceleration_can_be_disabled()
    {
        using var rig = await Rig.CreateAsync();
        rig.Config.Brightness.Acceleration = false;

        for (var i = 0; i < 6; i++) await rig.GestureAsync(+1, spacingMs: 20);

        Assert.Equal(80, rig.Feedback[^1].Value);
    }

    [Fact]
    public async Task Local_target_expires_and_state_is_used_again()
    {
        using var rig = await Rig.CreateAsync();
        await rig.GestureAsync(+1);
        await WaitForWritesAsync();

        // Changement fait ailleurs (OSD de l'écran, autre appli) puis relu : l'ancienne cible locale ne doit plus servir.
        rig.Backend.Monitors[0].Values[VcpCodes.Brightness] = (20, 100);
        await rig.Commands.ReadStateAsync(rig.ProArt);
        await rig.GestureAsync(+1, spacingMs: 3000);

        Assert.Equal(25, rig.Feedback[^1].Value);
    }

    [Fact]
    public async Task Non_ddc_monitor_reports_unavailable_without_writing()
    {
        using var rig = await Rig.CreateAsync();
        var dell = rig.Registry.Monitors[2];

        await rig.GestureAsync(+1, monitor: dell);

        Assert.False(rig.Feedback.Single().Available);
        Assert.DoesNotContain(rig.Backend.Calls, c => c.Operation == "set");
    }

    [Fact]
    public async Task Several_monitors_move_together()
    {
        using var rig = await Rig.CreateAsync();
        var both = new[] { rig.Registry.Monitors[0], rig.Registry.Monitors[1] };

        await rig.Controller.AdjustAsync(both, -1, StepKind.Fixed, 10);

        Assert.Equal(40, rig.Feedback.Single(f => f.Monitor == both[0]).Value);
        Assert.Equal(70, rig.Feedback.Single(f => f.Monitor == both[1]).Value);
    }

    [Theory]
    [InlineData("brightness +step", null, 1, StepKind.Normal, 0)]
    [InlineData("brightness -fineStep", null, -1, StepKind.Fine, 0)]
    [InlineData("Brightness Asus Droite +10", "Asus Droite", 1, StepKind.Fixed, 10)]
    [InlineData("brightness AUS-2760-X -step", "AUS-2760-X", -1, StepKind.Normal, 0)]
    public void Brightness_commands_parse_and_round_trip(string text, string? monitor, int sign, StepKind step, int amount)
    {
        var action = Assert.IsType<BrightnessAction>(HotkeyCommandParser.Parse(text));

        Assert.Equal(new BrightnessAction(monitor, sign, step, amount), action);
        Assert.Equal(action, HotkeyCommandParser.Parse(action.Format()));
    }

    [Theory]
    [InlineData("")]
    [InlineData("brightness")]
    [InlineData("brightness 50")]
    [InlineData("brightness +0")]
    [InlineData("brightness +abc")]
    [InlineData("volume +step")]
    public void Invalid_commands_are_rejected(string text)
    {
        Assert.Null(HotkeyCommandParser.Parse(text));
    }

    [Fact]
    public void Input_and_profile_commands_parse()
    {
        Assert.IsType<ProfilePickerAction>(HotkeyCommandParser.Parse("profiles"));
        Assert.Equal("profiles", new ProfilePickerAction().Format());
        Assert.Null(HotkeyCommandParser.Parse("profiles extra"));
        Assert.Equal(new InputAction("ProArt", "0F"), HotkeyCommandParser.Parse("input ProArt 0F"));
        Assert.Equal(new ProfileAction("Mac sur ProArt"), HotkeyCommandParser.Parse("profile Mac sur ProArt"));
    }

    /// <summary>Les écritures fusionnées partent au plus tous les 100 ms.</summary>
    private static Task WaitForWritesAsync() => Task.Delay(400);
}
