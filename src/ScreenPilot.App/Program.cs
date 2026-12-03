using ScreenPilot.App.Cli;
using Serilog;

namespace ScreenPilot.App;

/// <param name="FakeMonitors">Écrans simulés, pour lancer l'UI sans matériel.</param>
/// <param name="RenderFlyoutPath">Debug uniquement : rend le flyout dans un PNG puis quitte.</param>
internal sealed record AppOptions(bool FakeMonitors, string? RenderFlyoutPath, string? RenderTheme);

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        Log.Logger = AppLogging.CreateLogger();
        try
        {
            return TryParseAppOptions(args, out var options)
                ? RunApp(options)
                : RunCli(args);
        }
        catch (Exception ex)
        {
            Log.Fatal(ex, "Erreur non gérée");
            Console.Error.WriteLine($"Erreur inattendue : {ex.Message}");
            return 99;
        }
        finally
        {
            Log.CloseAndFlush();
        }
    }

    private static int RunCli(string[] args)
    {
        ConsoleHost.AttachToParentConsole();
        return CliApp.RunAsync(args, Log.Logger).GetAwaiter().GetResult();
    }

    private static int RunApp(AppOptions options)
    {
        var name = options.FakeMonitors ? "ScreenPilot.Fake" : "ScreenPilot";
        using var instance = options.RenderFlyoutPath is null ? SingleInstance.TryAcquire(name) : null;
        if (instance is null && options.RenderFlyoutPath is null)
        {
            Log.Information("Une instance tourne déjà : demande d'ouverture du flyout envoyée");
            return 0;
        }

        Log.Information("Démarrage de l'app (écrans simulés : {Fake})", options.FakeMonitors);
        var app = new App(options, instance);
        app.InitializeComponent();
        return app.Run();
    }

    /// <summary>Sans argument, ou seulement des options d'app : mode zone de notification. Sinon : CLI.</summary>
    private static bool TryParseAppOptions(string[] args, out AppOptions options)
    {
        var fake = false;
        string? render = null;
        string? theme = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--fake-monitors":
                    fake = true;
                    break;
#if DEBUG
                case "--render-flyout" when i + 1 < args.Length:
                    render = args[++i];
                    break;
                case "--theme" when i + 1 < args.Length:
                    theme = args[++i];
                    break;
#endif
                default:
                    options = null!;
                    return false;
            }
        }

        options = new AppOptions(fake, render, theme);
        return true;
    }
}
