using System.IO;
using Serilog;

namespace ScreenPilot.App;

internal static class AppLogging
{
    public static string LogDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenPilot", "logs");

    /// <summary>Fichier tournant journalier, niveau Debug (chaque commande DDC y est tracée), partagé app + CLI.</summary>
    public static ILogger CreateLogger() =>
        new LoggerConfiguration()
            .MinimumLevel.Debug()
            .Enrich.WithProperty("Pid", Environment.ProcessId)
            .WriteTo.File(
                Path.Combine(LogDirectory, "screenpilot-.log"),
                rollingInterval: RollingInterval.Day,
                retainedFileCountLimit: 7,
                shared: true,
                outputTemplate: "{Timestamp:yyyy-MM-dd HH:mm:ss.fff} [{Level:u3}] ({Pid}) {SourceContext}: {Message:lj}{NewLine}{Exception}")
            .CreateLogger();
}
