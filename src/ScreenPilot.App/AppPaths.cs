using ScreenPilot.Core.Config;

namespace ScreenPilot.App;

internal static class AppPaths
{
    /// <summary>
    /// <c>%APPDATA%\ScreenPilot\config.json</c>, ou le chemin de la variable <c>SCREENPILOT_CONFIG</c>
    /// (tests et démos sans toucher à la vraie config).
    /// </summary>
    public static string ConfigPath =>
        Environment.GetEnvironmentVariable("SCREENPILOT_CONFIG") is { Length: > 0 } custom ? custom : ConfigStore.DefaultPath;
}
