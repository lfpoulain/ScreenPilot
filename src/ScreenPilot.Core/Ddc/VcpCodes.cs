using System.Globalization;

namespace ScreenPilot.Core.Ddc;

public static class VcpCodes
{
    public const byte Brightness = 0x10;
    public const byte Contrast = 0x12;
    public const byte InputSource = 0x60;
    public const byte Volume = 0x62;
    public const byte PowerMode = 0xD6;
}

/// <summary>Noms par défaut des sources d'entrée (MCCS, VCP 0x60).</summary>
public static class InputSources
{
    private static readonly Dictionary<byte, string> Names = new()
    {
        [0x01] = "VGA1",
        [0x02] = "VGA2",
        [0x03] = "DVI1",
        [0x04] = "DVI2",
        [0x05] = "Composite1",
        [0x06] = "Composite2",
        [0x07] = "S-Video1",
        [0x08] = "S-Video2",
        [0x09] = "Tuner1",
        [0x0A] = "Tuner2",
        [0x0B] = "Tuner3",
        [0x0C] = "Component1",
        [0x0D] = "Component2",
        [0x0E] = "Component3",
        [0x0F] = "DP1",
        [0x10] = "DP2",
        [0x11] = "HDMI1",
        [0x12] = "HDMI2",
    };

    /// <summary>Nom MCCS, ou le code hexa (« 0x13 ») pour les codes constructeur.</summary>
    public static string DefaultName(byte code) =>
        Names.TryGetValue(code, out var name) ? name : $"0x{code:X2}";

    /// <summary>Libellé affiché tant que l'utilisateur n'a pas renommé la source : « HDMI1 (11) ».</summary>
    public static string Display(byte code) =>
        Names.TryGetValue(code, out var name) ? $"{name} ({code:X2})" : $"0x{code:X2}";

    public static string Hex(byte code) => code.ToString("X2", CultureInfo.InvariantCulture);

    /// <summary>
    /// Accepte un nom MCCS (« HDMI1 », insensible à la casse) ou un code hexa (« 0x11 », « 11 », « 0F »).
    /// Un code nu est toujours lu en hexadécimal, comme dans la config.
    /// </summary>
    public static bool TryParse(string? text, out byte code)
    {
        code = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();

        foreach (var (c, name) in Names)
        {
            if (string.Equals(name, t, StringComparison.OrdinalIgnoreCase))
            {
                code = c;
                return true;
            }
        }

        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        return t.Length is >= 1 and <= 2
            && byte.TryParse(t, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code);
    }
}
