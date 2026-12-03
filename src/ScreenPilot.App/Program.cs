using ScreenPilot.App.Cli;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core;
using ScreenPilot.Core.Config;
using Serilog;

namespace ScreenPilot.App;

/// <param name="FakeMonitors">Écrans simulés, pour lancer l'UI sans matériel.</param>
/// <param name="RenderTarget">Debug uniquement : flyout, settings ou general, rendu dans <paramref name="RenderPath"/> puis fin.</param>
/// <param name="Language">Debug uniquement : force la langue (fr, en) pour les rendus.</param>
/// <param name="OpenSettings">Debug uniquement : ouvre les réglages au démarrage (captures de la vraie fenêtre).</param>
internal sealed record AppOptions(bool FakeMonitors, string? RenderTarget, string? RenderPath, string? RenderTheme, string? Language = null, bool OpenSettings = false, string? SettingsPage = null);

internal static class Program
{
    /// <summary>Demandé par les réglages (changement de langue) : relance après la sortie propre de l'app.</summary>
    public static bool RestartRequested { get; set; }

    [STAThread]
    private static int Main(string[] args)
    {
        // Velopack d'abord : il traite ses propres arguments d'installation/désinstallation puis rend la main ou quitte.
        Velopack.VelopackApp.Build()
            .OnBeforeUninstallFastCallback(_ =>
            {
                Settings.StartupRegistration.Set(false);
                if (Settings.CommandLineRegistration.IsEnabled()) Settings.CommandLineRegistration.Set(false);
            })
            .Run();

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
        int exit;
        using (var instance = options.RenderTarget is null ? SingleInstance.TryAcquire(name) : null)
        {
            if (instance is null && options.RenderTarget is null)
            {
                Log.Information("Une instance tourne déjà : demande d'ouverture du flyout envoyée");
                return 0;
            }

            // Langue fixée avant toute fenêtre : le XAML est traduit à son chargement.
            L.SetLanguage(options.Language ?? new ConfigStore(AppPaths.ConfigPath, Log.Logger).Load().Language);
            XamlLocalizer.Install();

            Log.Information("Démarrage de l'app (écrans simulés : {Fake}, langue : {Language})", options.FakeMonitors, L.Language);
            var app = new App(options, instance);
            app.InitializeComponent();
            exit = app.Run();
        }

        // Instance unique libérée : la nouvelle peut démarrer.
        if (RestartRequested && Environment.ProcessPath is { } path)
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = false });
        return exit;
    }

    /// <summary>Sans argument, ou seulement des options d'app : mode zone de notification. Sinon : CLI.</summary>
    private static bool TryParseAppOptions(string[] args, out AppOptions options)
    {
        var fake = false;
        string? renderTarget = null;
        string? renderPath = null;
        string? theme = null;
        string? language = null;
        var openSettings = false;
        string? settingsPage = null;
        for (var i = 0; i < args.Length; i++)
        {
            switch (args[i].ToLowerInvariant())
            {
                case "--fake-monitors":
                    fake = true;
                    break;
#if DEBUG
                case "--render-flyout" or "--render-osd" or "--render-picker" or "--render-settings" or "--render-general" or "--render-brightness" or "--render-shortcuts" or "--render-profiles" or "--render-advanced" when i + 1 < args.Length:
                    renderTarget = args[i][9..];
                    renderPath = args[++i];
                    break;
                case "--theme" when i + 1 < args.Length:
                    theme = args[++i];
                    break;
                case "--lang" when i + 1 < args.Length:
                    language = args[++i];
                    break;
                case "--open-settings":
                    openSettings = true;
                    break;
                case "--settings-page" when i + 1 < args.Length:
                    openSettings = true;
                    settingsPage = args[++i];
                    break;
#endif
                default:
                    options = null!;
                    return false;
            }
        }

        options = new AppOptions(fake, renderTarget, renderPath, theme, language, openSettings, settingsPage);
        return true;
    }
}
