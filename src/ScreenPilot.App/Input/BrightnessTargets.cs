using System.Runtime.InteropServices;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Monitors;

namespace ScreenPilot.App.Input;

/// <summary>
/// Écran(s) visé(s) par un raccourci ou un cran de molette : écran nommé dans la commande, sinon la cible
/// des réglages (écran sous le curseur par défaut, fenêtre active, tous les écrans, ou un écran fixe).
/// </summary>
internal static class BrightnessTargets
{
    public const string UnderCursor = "underCursor";
    public const string ActiveWindow = "activeWindow";
    public const string All = "all";

    public static IReadOnlyList<MonitorEntry> Resolve(MonitorRegistry registry, StateStore state, AppConfig config, string? explicitMonitor, (int X, int Y)? point = null)
    {
        if (explicitMonitor is not null)
            return One(registry.Resolve(explicitMonitor, m => config.Find(m.Key.ToString())?.Name));

        var target = config.Brightness.Target;
        if (string.Equals(target, All, StringComparison.OrdinalIgnoreCase))
            return registry.Monitors.Where(m => state.Get(m.Key).Status != MonitorStatus.NoDdc).ToList();

        if (string.Equals(target, ActiveWindow, StringComparison.OrdinalIgnoreCase))
            return OnMonitor(registry, MonitorFromWindow(GetForegroundWindow(), User32.MONITOR_DEFAULTTONEAREST));

        if (!string.Equals(target, UnderCursor, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(target))
            return One(registry.Resolve(target, m => config.Find(m.Key.ToString())?.Name));

        User32.POINT pt;
        if (point is { } p) pt = new User32.POINT { X = p.X, Y = p.Y };
        else User32.GetCursorPos(out pt);
        return OnMonitor(registry, User32.MonitorFromPoint(pt, User32.MONITOR_DEFAULTTONEAREST));
    }

    private static IReadOnlyList<MonitorEntry> OnMonitor(MonitorRegistry registry, IntPtr hmonitor) =>
        registry.Monitors.Where(m => m.Physical.HMonitor == hmonitor).ToList();

    private static IReadOnlyList<MonitorEntry> One(MonitorEntry? monitor) =>
        monitor is null ? Array.Empty<MonitorEntry>() : new[] { monitor };

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);
}
