using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace ScreenPilot.App.Settings;

/// <summary>
/// « screenpilot » dans tous les terminaux : ajoute le dossier de l'exe au PATH de l'utilisateur (HKCU\Environment),
/// puis prévient les autres applications (WM_SETTINGCHANGE « Environment »). Les terminaux déjà ouverts ne le voient pas.
/// </summary>
internal static class CommandLineRegistration
{
    private const string EnvironmentKey = "Environment";

    public static string Folder => Path.GetDirectoryName(Environment.ProcessPath) ?? AppContext.BaseDirectory;

    public static bool IsEnabled() => Entries().Any(IsOurs);

    public static void Set(bool enabled)
    {
        using var key = Registry.CurrentUser.CreateSubKey(EnvironmentKey);
        var kind = key.GetValueKind("Path") == RegistryValueKind.ExpandString || key.GetValue("Path") is null
            ? RegistryValueKind.ExpandString
            : RegistryValueKind.String;
        var entries = Entries().Where(e => !IsOurs(e)).ToList();
        if (enabled) entries.Add(Folder);
        key.SetValue("Path", string.Join(';', entries), kind);
        SendMessageTimeout(new IntPtr(0xFFFF), 0x001A, IntPtr.Zero, EnvironmentKey, 0x0002, 2000, out _);
    }

    private static IEnumerable<string> Entries()
    {
        using var key = Registry.CurrentUser.OpenSubKey(EnvironmentKey);
        var raw = key?.GetValue("Path", "", RegistryValueOptions.DoNotExpandEnvironmentNames) as string ?? "";
        return raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
    }

    private static bool IsOurs(string entry) =>
        string.Equals(Environment.ExpandEnvironmentVariables(entry).TrimEnd('\\'), Folder.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SendMessageTimeout(IntPtr hWnd, int msg, IntPtr wParam, string lParam, int flags, int timeout, out IntPtr result);
}
