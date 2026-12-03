using System.Text;

namespace ScreenPilot.Core.Monitors;

/// <summary>
/// Identifiant stable d'un écran entre redémarrages : fabricant + code produit + numéro de série (EDID).
/// Forme texte : <c>AUS-27A1-M1LMQS123456</c>. Tous les réglages utilisateur sont rattachés à cette clé.
/// </summary>
public readonly record struct MonitorKey(string Manufacturer, string ProductCode, string Serial)
{
    public const string FallbackPrefix = "CAPS";

    public bool IsFallback => Manufacturer == FallbackPrefix;

    public override string ToString() => $"{Manufacturer}-{ProductCode}-{Serial}";

    /// <summary>
    /// Clé tirée de l'EDID. Si l'EDID ne porte pas de numéro de série (vide ou « 0 »),
    /// on prend l'UID de l'instance Windows, stable tant que l'écran reste sur le même port.
    /// </summary>
    public static MonitorKey FromEdid(EdidInfo edid)
    {
        var serial = Clean(edid.Serial);
        if (serial.Length == 0 || serial.All(c => c == '0'))
            serial = "UID" + Clean(InstanceUid(edid.InstanceName));

        return new MonitorKey(
            Clean(edid.Manufacturer).ToUpperInvariant() is { Length: > 0 } m ? m : "UNK",
            Clean(edid.ProductCode).ToUpperInvariant() is { Length: > 0 } p ? p : "0000",
            serial);
    }

    /// <summary>Repli sans EDID : modèle des capabilities + index d'énumération.</summary>
    public static MonitorKey Fallback(string model, int index) =>
        new(FallbackPrefix, Clean(model) is { Length: > 0 } m ? m : "Inconnu", index.ToString());

    public static bool TryParse(string? text, out MonitorKey key)
    {
        key = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var parts = text.Trim().Split('-', 3);
        if (parts.Length != 3 || parts.Any(p => p.Length == 0)) return false;
        key = new MonitorKey(parts[0], parts[1], parts[2]);
        return true;
    }

    /// <summary>Garde lettres, chiffres, « _ » et « . » ; le reste devient « _ » (le « - » est le séparateur).</summary>
    private static string Clean(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var sb = new StringBuilder(s.Length);
        foreach (var c in s.Trim())
            sb.Append(char.IsAsciiLetterOrDigit(c) || c is '_' or '.' ? c : '_');
        return sb.ToString();
    }

    /// <summary><c>DISPLAY\AUS27A1\5&amp;1a&amp;0&amp;UID4352_0</c> → <c>4352</c>.</summary>
    private static string InstanceUid(string instanceName)
    {
        var normalized = EdidReader.NormalizeInstanceName(instanceName);
        var uid = normalized.LastIndexOf("UID", StringComparison.Ordinal);
        if (uid >= 0) return normalized[(uid + 3)..];
        var slash = normalized.LastIndexOf('\\');
        return slash >= 0 ? normalized[(slash + 1)..] : normalized;
    }
}
