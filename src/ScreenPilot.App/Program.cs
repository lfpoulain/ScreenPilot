using ScreenPilot.App.Cli;
using Serilog;

namespace ScreenPilot.App;

internal static class Program
{
    [STAThread]
    private static int Main(string[] args)
    {
        ConsoleHost.AttachToParentConsole();
        Log.Logger = AppLogging.CreateLogger();
        try
        {
            // Étape 1 : uniquement le CLI. Sans argument, l'app de la zone de notification arrivera à l'étape 2.
            var cliArgs = args.Length == 0 ? new[] { "--help" } : args;
            return CliApp.RunAsync(cliArgs, Log.Logger).GetAwaiter().GetResult();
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
}
