using System.Text.Json.Nodes;

namespace ScreenPilot.Core.Config;

/// <summary>
/// Mise à niveau du JSON brut, version par version, avant désérialisation.
/// Chaque étape fait passer le document de la version N à N+1.
/// </summary>
public static class Migrations
{
    /// <summary>Étapes indexées par version de départ. Version 0 = fichier sans <c>schemaVersion</c> (préversion).</summary>
    internal static IReadOnlyDictionary<int, Action<JsonObject>> Steps { get; } = new Dictionary<int, Action<JsonObject>>
    {
        [0] = _ => { },
    };

    public static int ReadVersion(JsonObject root) =>
        root.TryGetPropertyValue("schemaVersion", out var v) && v is JsonValue value && value.TryGetValue(out int version)
            ? version
            : 0;

    /// <summary>
    /// Met <paramref name="root"/> à la version <paramref name="target"/>. Renvoie la version de départ.
    /// Lève <see cref="NotSupportedException"/> si le fichier vient d'une version plus récente de l'app.
    /// </summary>
    public static int Upgrade(JsonObject root, int target = AppConfig.CurrentSchemaVersion, IReadOnlyDictionary<int, Action<JsonObject>>? steps = null)
    {
        steps ??= Steps;
        var from = ReadVersion(root);
        if (from > target)
            throw new NotSupportedException($"Config en version {from}, cette version de ScreenPilot ne connaît que la {target}.");

        for (var v = from; v < target; v++)
        {
            if (!steps.TryGetValue(v, out var step))
                throw new InvalidOperationException($"Aucune migration de la version {v} vers {v + 1}.");
            step(root);
            root["schemaVersion"] = v + 1;
        }
        return from;
    }
}
