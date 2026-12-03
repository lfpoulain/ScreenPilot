using Microsoft.Win32;

namespace ScreenPilot.App.Settings;

/// <summary>
/// « Lancer avec Windows » : valeur <c>ScreenPilot</c> sous <c>HKCU\Software\Microsoft\Windows\CurrentVersion\Run</c>.
/// Le registre est la seule source de vérité (pas de doublon dans config.json).
/// </summary>
internal static class StartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "ScreenPilot";

    public static string Command => $"\"{Environment.ProcessPath}\"";

    public static bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string { Length: > 0 };
    }

    /// <summary>Vrai si l'entrée existe mais pointe vers un autre exe (app déplacée, build de dev).</summary>
    public static bool PointsElsewhere()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return key?.GetValue(ValueName) is string value && !string.Equals(value, Command, StringComparison.OrdinalIgnoreCase);
    }

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (enabled) key.SetValue(ValueName, Command);
        else key.DeleteValue(ValueName, throwOnMissingValue: false);
    }
}
