using System.Text.Json;
using System.Text.Json.Serialization;

namespace ScreenPilot.Core.Config;

/// <summary>
/// Contenu de <c>%APPDATA%\ScreenPilot\config.json</c>. Les clés d'écran sont des <see cref="Monitors.MonitorKey"/>
/// au format texte, les clés de source des codes hexa sur deux chiffres (« 0F »).
/// </summary>
public sealed class AppConfig
{
    public const int CurrentSchemaVersion = 3;

    /// <summary>Raccourcis de luminosité actifs par défaut (spec) ; ajoutés aux configs existantes par la migration 1 → 2.</summary>
    public static IReadOnlyDictionary<string, string> DefaultHotkeys { get; } = new Dictionary<string, string>
    {
        ["Ctrl+Alt+Up"] = "brightness +step",
        ["Ctrl+Alt+Down"] = "brightness -step",
        ["Ctrl+Alt+Shift+Up"] = "brightness +fineStep",
        ["Ctrl+Alt+Shift+Down"] = "brightness -fineStep",
        ["Ctrl+Alt+P"] = "profiles",
    };

    public int SchemaVersion { get; set; } = CurrentSchemaVersion;

    public Dictionary<string, MonitorConfig> Monitors { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Profil → écran → cible (étape 5).</summary>
    public Dictionary<string, Dictionary<string, ProfileTarget>> Profiles { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    public BrightnessConfig Brightness { get; set; } = new();

    /// <summary>Combinaison → commande (étapes 4 et 5).</summary>
    public Dictionary<string, string> Hotkeys { get; set; } = new(DefaultHotkeys, StringComparer.OrdinalIgnoreCase);

    public FlyoutConfig Flyout { get; set; } = new();

    /// <summary>« fr » ou « en » (étape 6).</summary>
    public string Language { get; set; } = "fr";

    public MonitorConfig? Find(string key) => Monitors.TryGetValue(key, out var m) ? m : null;

    public MonitorConfig GetOrAdd(string key)
    {
        if (!Monitors.TryGetValue(key, out var m))
        {
            m = new MonitorConfig();
            Monitors[key] = m;
        }
        return m;
    }

    public AppConfig Clone() =>
        JsonSerializer.Deserialize<AppConfig>(JsonSerializer.Serialize(this, ConfigStore.JsonOptions), ConfigStore.JsonOptions)!;
}

public sealed class MonitorConfig
{
    /// <summary>Nom choisi par l'utilisateur ; null = nom EDID.</summary>
    public string? Name { get; set; }

    public Dictionary<string, InputConfig> Inputs { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Retour automatique après changement de source (étape 5) ; null = désactivé.</summary>
    public int? AutoRevertSeconds { get; set; }

    /// <summary>
    /// Plancher de luminosité au clavier et à la molette, en % du maximum de l'écran ;
    /// 5 par défaut pour ne jamais tomber au noir. Le slider du flyout n'est pas borné.
    /// </summary>
    public int BrightnessMin { get; set; } = 5;

    /// <summary>Plafond au clavier et à la molette, en % du maximum de l'écran.</summary>
    public int BrightnessMax { get; set; } = 100;
}

/// <summary>
/// Une source d'entrée. Sérialisée en simple chaîne (« "Mac" ») quand seul le nom est défini,
/// sinon en objet <c>{ "name": "Switch", "hidden": true }</c>.
/// </summary>
[JsonConverter(typeof(InputConfigConverter))]
public sealed class InputConfig
{
    public string? Name { get; set; }

    public bool Hidden { get; set; }

    /// <summary>Ajoutée à la main (code absent des capabilities).</summary>
    public bool Manual { get; set; }

    [JsonIgnore]
    public bool IsDefault => string.IsNullOrWhiteSpace(Name) && !Hidden && !Manual;
}

public sealed class ProfileTarget
{
    public string? Input { get; set; }

    public int? Brightness { get; set; }
}

public sealed class BrightnessConfig
{
    public int Step { get; set; } = 5;
    public int FineStep { get; set; } = 1;
    public bool Acceleration { get; set; } = true;

    /// <summary>underCursor | activeWindow | all | une clé d'écran.</summary>
    public string Target { get; set; } = "underCursor";

    public WheelConfig Wheel { get; set; } = new();
}

public sealed class WheelConfig
{
    public bool Enabled { get; set; } = true;
    public string Modifiers { get; set; } = "Ctrl+Alt";
    public bool TrayIcon { get; set; } = true;
}

public sealed class FlyoutConfig
{
    /// <summary>Slider « tous les écrans » en mode proportionnel.</summary>
    public bool Proportional { get; set; }
}

internal sealed class InputConfigConverter : JsonConverter<InputConfig>
{
    public override InputConfig? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        switch (reader.TokenType)
        {
            case JsonTokenType.String:
                return new InputConfig { Name = reader.GetString() };
            case JsonTokenType.Null:
                return new InputConfig();
            case JsonTokenType.StartObject:
                var input = new InputConfig();
                while (reader.Read() && reader.TokenType != JsonTokenType.EndObject)
                {
                    var property = reader.GetString();
                    reader.Read();
                    switch (property?.ToLowerInvariant())
                    {
                        case "name":
                            input.Name = reader.TokenType == JsonTokenType.Null ? null : reader.GetString();
                            break;
                        case "hidden":
                            input.Hidden = reader.TokenType == JsonTokenType.True;
                            break;
                        case "manual":
                            input.Manual = reader.TokenType == JsonTokenType.True;
                            break;
                        default:
                            reader.Skip();
                            break;
                    }
                }
                return input;
            default:
                throw new JsonException($"Source invalide : {reader.TokenType}");
        }
    }

    public override void Write(Utf8JsonWriter writer, InputConfig value, JsonSerializerOptions options)
    {
        if (!value.Hidden && !value.Manual)
        {
            writer.WriteStringValue(value.Name);
            return;
        }

        writer.WriteStartObject();
        if (!string.IsNullOrWhiteSpace(value.Name)) writer.WriteString("name", value.Name);
        if (value.Hidden) writer.WriteBoolean("hidden", true);
        if (value.Manual) writer.WriteBoolean("manual", true);
        writer.WriteEndObject();
    }
}
