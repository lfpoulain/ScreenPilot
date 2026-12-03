using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace ScreenPilot.App.Cli;

/// <summary>
/// L'exe est une app WPF (sous-système Windows) : il n'a pas de console. Lancé depuis un terminal,
/// on s'attache à la console parente pour que le CLI puisse écrire. Si la sortie est déjà redirigée
/// (pipe, fichier), les handles hérités sont gardés tels quels.
/// </summary>
internal static class ConsoleHost
{
    private const uint AttachParentProcess = 0xFFFFFFFF;
    private const int StdOutputHandle = -11;

    public static void AttachToParentConsole()
    {
        var stdout = GetStdHandle(StdOutputHandle);
        if (stdout != IntPtr.Zero && stdout != new IntPtr(-1))
        {
            // Sortie redirigée (pipe, fichier) : UTF-8 sans BOM, comme attendu par les outils et par --json.
            var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
            Console.SetOut(new StreamWriter(Console.OpenStandardOutput(), utf8) { AutoFlush = true });
            if (Console.IsErrorRedirected)
                Console.SetError(new StreamWriter(Console.OpenStandardError(), utf8) { AutoFlush = true });
            return;
        }

        // Console réelle : .NET écrit en Unicode (WriteConsoleW), aucun réglage de page de code nécessaire.
        AttachConsole(AttachParentProcess);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AttachConsole(uint dwProcessId);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr GetStdHandle(int nStdHandle);
}
