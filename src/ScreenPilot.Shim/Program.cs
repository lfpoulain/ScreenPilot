using System.Diagnostics;
using System.Text;

// screenpilot.com : relaie la ligne de commande à screenpilot.exe (même dossier), recopie sa sortie et renvoie son code.
var exe = Path.Combine(AppContext.BaseDirectory, "screenpilot.exe");
if (!File.Exists(exe))
{
    Console.Error.WriteLine($"screenpilot.exe introuvable à côté de {Environment.ProcessPath}");
    return 99;
}

// Sans argument : l'app dans la zone de notification, sans attendre qu'elle se ferme.
if (args.Length == 0)
{
    Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false });
    return 0;
}

var start = new ProcessStartInfo(exe)
{
    UseShellExecute = false,
    RedirectStandardOutput = true,
    RedirectStandardError = true,
    StandardOutputEncoding = Encoding.UTF8,
    StandardErrorEncoding = Encoding.UTF8,
};
foreach (var arg in args) start.ArgumentList.Add(arg);

using var process = Process.Start(start)!;
var output = process.StandardOutput.BaseStream.CopyToAsync(Console.OpenStandardOutput());
var error = process.StandardError.BaseStream.CopyToAsync(Console.OpenStandardError());
process.WaitForExit();
await Task.WhenAll(output, error);
return process.ExitCode;
