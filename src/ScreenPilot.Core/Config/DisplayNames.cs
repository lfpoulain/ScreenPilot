using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;

namespace ScreenPilot.Core.Config;

/// <summary>Une source telle qu'affichée : nom choisi ou nom MCCS + code hexa.</summary>
public sealed record InputView(byte Code, string Label, string? CustomName, bool Hidden, bool Manual, bool Announced);

/// <summary>
/// Applique la config utilisateur aux écrans détectés : noms d'écran et de source, sources masquées
/// et sources ajoutées à la main. Utilisé par le flyout, la CLI et les réglages.
/// </summary>
public static class DisplayNames
{
    public static string MonitorName(AppConfig config, MonitorEntry monitor) =>
        config.Find(monitor.Key.ToString())?.Name is { Length: > 0 } name ? name : monitor.Name;

    public static string InputLabel(AppConfig config, MonitorKey key, byte code) =>
        CustomInput(config, key, code)?.Name is { Length: > 0 } name ? name : InputSources.Display(code);

    /// <summary>
    /// Toutes les sources connues : annoncées (ordre de l'écran) puis manuelles (ordre des codes).
    /// <paramref name="includeHidden"/> = false pour le flyout.
    /// </summary>
    public static IReadOnlyList<InputView> Inputs(AppConfig config, MonitorEntry monitor, bool includeHidden)
    {
        var monitorConfig = config.Find(monitor.Key.ToString());
        var announced = monitor.Capabilities?.InputSources ?? Array.Empty<byte>();
        var manual = (monitorConfig?.Inputs ?? new Dictionary<string, InputConfig>())
            .Where(kv => kv.Value.Manual && TryParseHex(kv.Key, out _))
            .Select(kv => ParseHex(kv.Key))
            .Where(c => !announced.Contains(c))
            .OrderBy(c => c);

        var result = new List<InputView>();
        foreach (var code in announced.Concat(manual).Distinct())
        {
            var custom = CustomInput(config, monitor.Key, code);
            var view = new InputView(
                code,
                custom?.Name is { Length: > 0 } name ? name : InputSources.Display(code),
                custom?.Name,
                custom?.Hidden ?? false,
                custom?.Manual ?? false,
                announced.Contains(code));
            if (includeHidden || !view.Hidden) result.Add(view);
        }
        return result;
    }

    /// <summary>Nom choisi par l'utilisateur (insensible à la casse), sinon nom MCCS ou code hexa.</summary>
    public static bool TryResolveInput(AppConfig config, MonitorKey key, string text, out byte code)
    {
        var monitorConfig = config.Find(key.ToString());
        if (monitorConfig is not null)
        {
            foreach (var (hex, input) in monitorConfig.Inputs)
            {
                if (string.Equals(input.Name, text.Trim(), StringComparison.OrdinalIgnoreCase) && TryParseHex(hex, out code))
                    return true;
            }
        }
        return InputSources.TryParse(text, out code);
    }

    public static string Hex(byte code) => InputSources.Hex(code);

    private static InputConfig? CustomInput(AppConfig config, MonitorKey key, byte code) =>
        config.Find(key.ToString())?.Inputs.TryGetValue(InputSources.Hex(code), out var input) == true ? input : null;

    private static bool TryParseHex(string text, out byte code) =>
        byte.TryParse(text, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture, out code);

    private static byte ParseHex(string text) =>
        byte.Parse(text, System.Globalization.NumberStyles.AllowHexSpecifier, System.Globalization.CultureInfo.InvariantCulture);
}
