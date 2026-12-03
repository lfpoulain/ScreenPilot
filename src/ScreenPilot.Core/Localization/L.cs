using System.Globalization;

namespace ScreenPilot.Core;

/// <summary>
/// Traduction FR → EN, façon gettext : le texte français est la clé, l'anglais vient de <see cref="English"/>.
/// Une traduction manquante retombe sur le français. Langue fixée au démarrage (config <c>language</c>).
/// </summary>
public static partial class L
{
    public static string Language { get; private set; } = "fr";

    public static bool IsEnglish => Language == "en";

    public static void SetLanguage(string? language) =>
        Language = string.Equals(language, "en", StringComparison.OrdinalIgnoreCase) ? "en" : "fr";

    /// <summary>Texte traduit (ou le français s'il n'y a pas de traduction).</summary>
    public static string T(string fr) => IsEnglish && English.TryGetValue(fr, out var en) ? en : fr;

    /// <summary>Format traduit puis rempli : <c>L.F("Profil « {0} »", name)</c>.</summary>
    public static string F(string fr, params object?[] args) => string.Format(CultureInfo.CurrentCulture, T(fr), args);

    public static bool TryTranslate(string fr, out string en)
    {
        if (IsEnglish && English.TryGetValue(fr, out var value))
        {
            en = value;
            return true;
        }
        en = fr;
        return false;
    }

    /// <summary>Clés connues (tests : toute chaîne marquée doit avoir sa traduction).</summary>
    public static IReadOnlyCollection<string> Keys => English.Keys;
}
