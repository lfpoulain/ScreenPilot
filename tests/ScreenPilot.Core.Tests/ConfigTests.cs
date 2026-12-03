using System.Text.Json.Nodes;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Tests;

public sealed class ConfigTests : IDisposable
{
    private static readonly ILogger Log = new LoggerConfiguration().CreateLogger();
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "ScreenPilotTests", Guid.NewGuid().ToString("N"));

    private string ConfigPath => Path.Combine(_dir, "config.json");

    public void Dispose()
    {
        if (Directory.Exists(_dir)) Directory.Delete(_dir, recursive: true);
    }

    private const string SpecSample = """
        {
          "schemaVersion": 1,
          "monitors": {
            "AUS-27A1-SERIAL": {
              "name": "ProArt",
              "inputs": { "0F": "PC", "11": "Mac", "12": { "name": "Switch", "hidden": true } },
              "autoRevertSeconds": 10,
              "brightnessMin": 5,
              "brightnessMax": 100
            }
          },
          "profiles": { "Mac": { "AUS-27A1-SERIAL": { "input": "11", "brightness": 60 } } },
          "brightness": {
            "step": 5,
            "fineStep": 1,
            "acceleration": true,
            "target": "underCursor",
            "wheel": { "enabled": true, "modifiers": "Ctrl+Alt", "trayIcon": true }
          },
          "hotkeys": {
            "Ctrl+Alt+Up": "brightness +step",
            "Ctrl+Alt+1": "input ProArt 0F",
            "Ctrl+Alt+F1": "profile Mac"
          }
        }
        """;

    [Fact]
    public void Missing_file_gives_defaults_without_writing()
    {
        var store = new ConfigStore(ConfigPath, Log);

        var config = store.Load();

        Assert.Equal(AppConfig.CurrentSchemaVersion, config.SchemaVersion);
        Assert.Empty(config.Monitors);
        Assert.Equal(5, config.Brightness.Step);
        Assert.False(File.Exists(ConfigPath));
    }

    [Fact]
    public void Spec_sample_is_read_with_both_input_shapes()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, SpecSample);
        var store = new ConfigStore(ConfigPath, Log);

        var config = store.Load();

        var proart = config.Find("aus-27a1-serial");
        Assert.NotNull(proart);
        Assert.Equal("ProArt", proart!.Name);
        Assert.Equal("PC", proart.Inputs["0F"].Name);
        Assert.Equal("Mac", proart.Inputs["11"].Name);
        Assert.True(proart.Inputs["12"].Hidden);
        Assert.Equal("Switch", proart.Inputs["12"].Name);
        Assert.Equal(10, proart.AutoRevertSeconds);
        Assert.Equal(60, config.Profiles["Mac"]["AUS-27A1-SERIAL"].Brightness);
        Assert.Equal("Ctrl+Alt", config.Brightness.Wheel.Modifiers);
        Assert.Equal("profile Mac", config.Hotkeys["ctrl+alt+f1"]);
    }

    [Fact]
    public void Migration_to_v2_adds_default_brightness_hotkeys_without_overwriting()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """{ "schemaVersion": 1, "hotkeys": { "Ctrl+Alt+Up": "profile Jour" } }""");

        var config = new ConfigStore(ConfigPath, Log).Load();

        Assert.Equal("profile Jour", config.Hotkeys["Ctrl+Alt+Up"]);
        Assert.Equal("brightness -step", config.Hotkeys["Ctrl+Alt+Down"]);
        Assert.Equal("brightness +fineStep", config.Hotkeys["Ctrl+Alt+Shift+Up"]);
        Assert.Equal("profiles", config.Hotkeys["Ctrl+Alt+P"]); // migration 2 → 3
        Assert.Equal(5, config.Hotkeys.Count);
    }

    [Fact]
    public void Migration_to_v3_keeps_an_existing_ctrl_alt_p()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """{ "schemaVersion": 2, "hotkeys": { "ctrl+alt+p": "profile Jour" } }""");

        var config = new ConfigStore(ConfigPath, Log).Load();

        Assert.Equal("profile Jour", config.Hotkeys["Ctrl+Alt+P"]);
        Assert.Single(config.Hotkeys);
    }

    [Fact]
    public void Hotkeys_removed_by_the_user_stay_removed()
    {
        var store = new ConfigStore(ConfigPath, Log);
        Assert.Equal(5, store.Load().Hotkeys.Count);

        store.Update(c => c.Hotkeys.Clear());

        Assert.Empty(new ConfigStore(ConfigPath, Log).Load().Hotkeys);
    }

    [Fact]
    public void Update_writes_atomically_and_round_trips_compact_inputs()
    {
        var store = new ConfigStore(ConfigPath, Log);
        store.Load();
        AppConfig? published = null;
        store.Changed += c => published = c;

        store.Update(c =>
        {
            var m = c.GetOrAdd("AUS-2760-X");
            m.Name = "ProArt";
            m.Inputs["11"] = new InputConfig { Name = "Mac" };
            m.Inputs["0x12"] = new InputConfig { Name = "Switch", Hidden = true };
            m.Inputs["90"] = new InputConfig { Manual = true };
            m.Inputs["0F"] = new InputConfig(); // valeur par défaut : retirée
        });

        Assert.NotNull(published);
        Assert.False(File.Exists(ConfigPath + ".tmp"));
        var json = JsonNode.Parse(File.ReadAllText(ConfigPath))!;
        var inputs = json["monitors"]!["AUS-2760-X"]!["inputs"]!.AsObject();
        Assert.Equal("Mac", inputs["11"]!.GetValue<string>());
        Assert.True(inputs["12"]!["hidden"]!.GetValue<bool>());
        Assert.True(inputs["90"]!["manual"]!.GetValue<bool>());
        Assert.False(inputs.ContainsKey("0F"));

        var reloaded = new ConfigStore(ConfigPath, Log).Load();
        Assert.Equal("Switch", reloaded.Find("AUS-2760-X")!.Inputs["12"].Name);
    }

    [Fact]
    public void Update_does_not_mutate_the_previous_snapshot()
    {
        var store = new ConfigStore(ConfigPath, Log);
        var before = store.Load();

        store.Update(c => c.GetOrAdd("K-1-1").Name = "Nouveau");

        Assert.Null(before.Find("K-1-1"));
        Assert.Equal("Nouveau", store.Current.Find("K-1-1")!.Name);
    }

    [Fact]
    public void Corrupt_file_is_set_aside_and_defaults_are_used()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, "{ \"monitors\": [ oups");
        var store = new ConfigStore(ConfigPath, Log);

        var config = store.Load();

        Assert.Empty(config.Monitors);
        Assert.Single(Directory.GetFiles(_dir, "config.invalide-*.json"));
    }

    [Fact]
    public void Newer_schema_is_read_but_never_overwritten()
    {
        Directory.CreateDirectory(_dir);
        var future = """{ "schemaVersion": 99, "monitors": { "K-1-1": { "name": "Futur" } }, "nouveauChamp": 1 }""";
        File.WriteAllText(ConfigPath, future);
        var store = new ConfigStore(ConfigPath, Log);

        var config = store.Load();
        store.Update(c => c.GetOrAdd("K-1-1").Name = "Écrasé ?");

        Assert.True(store.IsReadOnly);
        Assert.Equal("Futur", config.Find("K-1-1")!.Name);
        Assert.Equal(future, File.ReadAllText(ConfigPath));
    }

    [Fact]
    public void File_without_version_is_migrated_and_rewritten()
    {
        Directory.CreateDirectory(_dir);
        File.WriteAllText(ConfigPath, """{ "monitors": { "K-1-1": { "name": "Ancien" } } }""");

        var config = new ConfigStore(ConfigPath, Log).Load();

        Assert.Equal("Ancien", config.Find("K-1-1")!.Name);
        Assert.Equal(AppConfig.CurrentSchemaVersion, JsonNode.Parse(File.ReadAllText(ConfigPath))!["schemaVersion"]!.GetValue<int>());
    }

    [Fact]
    public void Migrations_run_in_order_up_to_target()
    {
        var root = new JsonObject { ["schemaVersion"] = 1, ["old"] = "x" };
        var steps = new Dictionary<int, Action<JsonObject>>
        {
            [1] = r => { r["renamed"] = r["old"]!.GetValue<string>(); r.Remove("old"); },
            [2] = r => r["added"] = true,
        };

        var from = Migrations.Upgrade(root, target: 3, steps);

        Assert.Equal(1, from);
        Assert.Equal(3, root["schemaVersion"]!.GetValue<int>());
        Assert.Equal("x", root["renamed"]!.GetValue<string>());
        Assert.True(root["added"]!.GetValue<bool>());
        Assert.Throws<InvalidOperationException>(() => Migrations.Upgrade(new JsonObject { ["schemaVersion"] = 1 }, target: 2, new Dictionary<int, Action<JsonObject>>()));
    }

    [Fact]
    public async Task Display_names_apply_custom_names_hidden_and_manual_inputs()
    {
        var backend = FakeDdcBackend.CreateDefault();
        foreach (var m in backend.Monitors) { m.Latency = TimeSpan.Zero; m.CapabilitiesLatency = TimeSpan.Zero; }
        using var registry = new MonitorRegistry(backend, CapabilitiesCache.Disabled, new StateStore(), Log);
        await registry.RefreshAsync();
        await registry.EnsureAllDetectedAsync();
        var proart = registry.Monitors[0];

        var config = new AppConfig();
        var mc = config.GetOrAdd(proart.Key.ToString());
        mc.Name = "ProArt";
        mc.Inputs["11"] = new InputConfig { Name = "Mac" };
        mc.Inputs["10"] = new InputConfig { Hidden = true };
        mc.Inputs["1B"] = new InputConfig { Name = "USB-C", Manual = true };

        Assert.Equal("ProArt", DisplayNames.MonitorName(config, proart));
        Assert.Equal("Mac", DisplayNames.InputLabel(config, proart.Key, 0x11));
        Assert.Equal("DP1 (0F)", DisplayNames.InputLabel(config, proart.Key, 0x0F));

        var visible = DisplayNames.Inputs(config, proart, includeHidden: false).Select(i => i.Code).ToArray();
        Assert.Equal(new byte[] { 0x0F, 0x11, 0x12, 0x13, 0x1B }, visible);
        Assert.Equal(6, DisplayNames.Inputs(config, proart, includeHidden: true).Count);

        Assert.True(DisplayNames.TryResolveInput(config, proart.Key, "mac", out var mac));
        Assert.Equal(0x11, mac);
        Assert.True(DisplayNames.TryResolveInput(config, proart.Key, "HDMI2", out var hdmi2));
        Assert.Equal(0x12, hdmi2);

        Assert.Same(proart, registry.Resolve("proart", m => DisplayNames.MonitorName(config, m) is var n && n != m.Name ? n : null));
    }
}
