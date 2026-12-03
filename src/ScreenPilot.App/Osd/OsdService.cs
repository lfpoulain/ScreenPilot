using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Commands;
using Wpf.Ui.Controls;

namespace ScreenPilot.App.Osd;

/// <summary>Un OSD par écran physique (régler « tous les écrans » en affiche un sur chacun), réutilisé d'un geste à l'autre.</summary>
internal sealed class OsdService : IDisposable
{
    public static readonly TimeSpan BrightnessHideAfter = TimeSpan.FromSeconds(1.5);
    public static readonly TimeSpan MessageHideAfter = TimeSpan.FromSeconds(2);

    private readonly Dictionary<IntPtr, OsdWindow> _windows = new();

    /// <summary>À appeler sur le thread UI.</summary>
    public void Show(BrightnessFeedback feedback)
    {
        if (!feedback.ShowOsd) return;
        var hmonitor = feedback.Monitor.Physical.HMonitor;
        if (!_windows.TryGetValue(hmonitor, out var window))
        {
            window = new OsdWindow(BrightnessHideAfter);
            _windows[hmonitor] = window;
        }
        window.ShowBrightness(hmonitor, feedback.Name, feedback.Value, feedback.Max, feedback.Available);
    }

    /// <summary>Message de 2 s en bas au centre de l'écran sous le curseur (ou de l'écran donné).</summary>
    public void ShowMessage(SymbolRegular symbol, string title, string detail = "", IntPtr? monitor = null)
    {
        IntPtr hmonitor;
        if (monitor is { } m) hmonitor = m;
        else
        {
            User32.GetCursorPos(out var pt);
            hmonitor = User32.MonitorFromPoint(pt, User32.MONITOR_DEFAULTTONEAREST);
        }
        if (!_windows.TryGetValue(hmonitor, out var window))
        {
            window = new OsdWindow(BrightnessHideAfter);
            _windows[hmonitor] = window;
        }
        window.ShowMessage(hmonitor, symbol, title, detail, MessageHideAfter);
    }

    /// <summary>Après une ré-énumération, les HMONITOR peuvent avoir changé.</summary>
    public void Reset()
    {
        foreach (var w in _windows.Values) w.Close();
        _windows.Clear();
    }

    public void Dispose() => Reset();
}
