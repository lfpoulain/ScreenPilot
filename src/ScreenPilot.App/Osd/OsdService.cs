using ScreenPilot.Core.Commands;

namespace ScreenPilot.App.Osd;

/// <summary>Un OSD par écran physique (régler « tous les écrans » en affiche un sur chacun), réutilisé d'un geste à l'autre.</summary>
internal sealed class OsdService : IDisposable
{
    public static readonly TimeSpan BrightnessHideAfter = TimeSpan.FromSeconds(1.5);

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

    /// <summary>Après une ré-énumération, les HMONITOR peuvent avoir changé.</summary>
    public void Reset()
    {
        foreach (var w in _windows.Values) w.Close();
        _windows.Clear();
    }

    public void Dispose() => Reset();
}
