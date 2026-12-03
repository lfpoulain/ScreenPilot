using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using Serilog;

namespace ScreenPilot.Core.Config;

/// <summary>
/// Lecture et écriture atomique de la config (fichier temporaire puis remplacement).
/// Un fichier illisible est mis de côté et remplacé par les valeurs par défaut ;
/// un fichier d'une version plus récente est lu mais jamais réécrit.
/// </summary>
public sealed class ConfigStore
{
    internal static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        DictionaryKeyPolicy = null,
        PropertyNameCaseInsensitive = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
    };

    private readonly ILogger _log;
    private readonly object _lock = new();
    private AppConfig _current = new();

    public ConfigStore(string path, ILogger log)
    {
        Path = path;
        _log = log.ForContext<ConfigStore>();
    }

    public static string DefaultPath => System.IO.Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "ScreenPilot", "config.json");

    public string Path { get; }

    /// <summary>Vrai si le fichier vient d'une version plus récente : les écritures sont alors ignorées.</summary>
    public bool IsReadOnly { get; private set; }

    /// <summary>Instantané courant. Ne pas modifier : passer par <see cref="Update"/>.</summary>
    public AppConfig Current
    {
        get { lock (_lock) return _current; }
    }

    public event Action<AppConfig>? Changed;

    public AppConfig Load()
    {
        lock (_lock)
        {
            _current = ReadFile();
            return _current;
        }
    }

    /// <summary>Applique une modification à une copie, l'enregistre, puis publie la nouvelle config.</summary>
    public AppConfig Update(Action<AppConfig> change)
    {
        AppConfig next;
        lock (_lock)
        {
            next = _current.Clone();
            change(next);
            next.SchemaVersion = AppConfig.CurrentSchemaVersion;
            Normalize(next);
            Write(next);
            _current = next;
        }
        Changed?.Invoke(next);
        return next;
    }

    private AppConfig ReadFile()
    {
        IsReadOnly = false;
        if (!File.Exists(Path)) return new AppConfig();

        try
        {
            var text = File.ReadAllText(Path);
            if (JsonNode.Parse(text, documentOptions: new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true })
                is not JsonObject root)
                throw new JsonException("La racine n'est pas un objet");

            int from;
            try
            {
                from = Migrations.Upgrade(root);
            }
            catch (NotSupportedException ex)
            {
                _log.Warning("{Message} Lecture seule : la config ne sera pas réécrite.", ex.Message);
                IsReadOnly = true;
                from = AppConfig.CurrentSchemaVersion;
            }

            var config = root.Deserialize<AppConfig>(JsonOptions) ?? new AppConfig();
            Normalize(config);
            if (from < AppConfig.CurrentSchemaVersion)
            {
                _log.Information("Config migrée de la version {From} à la {To}", from, AppConfig.CurrentSchemaVersion);
                Write(config);
            }
            return config;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException)
        {
            var backup = System.IO.Path.ChangeExtension(Path, $".invalide-{DateTime.Now:yyyyMMdd-HHmmss}.json");
            _log.Error(ex, "Config illisible, mise de côté dans {Backup} ; valeurs par défaut utilisées", backup);
            try
            {
                File.Copy(Path, backup, overwrite: true);
            }
            catch (IOException copyError)
            {
                _log.Warning(copyError, "Sauvegarde de la config illisible impossible");
            }
            return new AppConfig();
        }
    }

    private void Write(AppConfig config)
    {
        if (IsReadOnly) return;
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Path)!);
        var temp = Path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(config, JsonOptions));
        File.Move(temp, Path, overwrite: true);
    }

    /// <summary>Clés de source en hexa majuscule, entrées vides retirées, dictionnaires insensibles à la casse.</summary>
    private static void Normalize(AppConfig config)
    {
        config.Monitors = new Dictionary<string, MonitorConfig>(config.Monitors, StringComparer.OrdinalIgnoreCase);
        foreach (var monitor in config.Monitors.Values)
        {
            var inputs = new Dictionary<string, InputConfig>(StringComparer.OrdinalIgnoreCase);
            foreach (var (code, input) in monitor.Inputs)
            {
                if (input.IsDefault) continue;
                var key = code.StartsWith("0x", StringComparison.OrdinalIgnoreCase) ? code[2..] : code;
                inputs[key.ToUpperInvariant().PadLeft(2, '0')] = input;
            }
            monitor.Inputs = inputs;
            if (string.IsNullOrWhiteSpace(monitor.Name)) monitor.Name = null;
        }
        config.Profiles = new Dictionary<string, Dictionary<string, ProfileTarget>>(config.Profiles, StringComparer.OrdinalIgnoreCase);
        config.Hotkeys = new Dictionary<string, string>(config.Hotkeys, StringComparer.OrdinalIgnoreCase);
    }
}
