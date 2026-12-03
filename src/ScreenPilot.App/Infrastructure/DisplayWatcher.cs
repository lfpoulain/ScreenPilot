using System.Runtime.InteropServices;
using System.Windows.Interop;
using System.Windows.Threading;

namespace ScreenPilot.App.Infrastructure;

/// <summary>
/// Fenêtre cachée (top-level, pour recevoir les messages diffusés) qui signale :
/// changement de configuration d'affichage ou sortie de veille (avec un debounce de 2 s),
/// et changement de thème clair/sombre.
/// </summary>
internal sealed class DisplayWatcher : IDisposable
{
    private readonly HwndSource _source;
    private readonly DispatcherTimer _debounce;

    public DisplayWatcher()
    {
        _debounce = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _debounce.Tick += (_, _) =>
        {
            _debounce.Stop();
            DisplaysChanged?.Invoke();
        };

        _source = new HwndSource(new HwndSourceParameters("ScreenPilot.DisplayWatcher")
        {
            Width = 0,
            Height = 0,
            WindowStyle = 0,
        });
        _source.AddHook(WndProc);
    }

    /// <summary>Après 2 s de calme suivant un changement d'écrans ou un réveil.</summary>
    public event Action? DisplaysChanged;

    public event Action? ThemeChanged;

    public void Dispose()
    {
        _debounce.Stop();
        _source.RemoveHook(WndProc);
        _source.Dispose();
    }

    private void Restart()
    {
        _debounce.Stop();
        _debounce.Start();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        switch (msg)
        {
            case User32.WM_DISPLAYCHANGE:
                Restart();
                break;
            case User32.WM_POWERBROADCAST when (int)wParam is User32.PBT_APMRESUMEAUTOMATIC or User32.PBT_APMRESUMESUSPEND:
                Restart();
                break;
            case User32.WM_SETTINGCHANGE when lParam != IntPtr.Zero
                && Marshal.PtrToStringUni(lParam) == "ImmersiveColorSet":
                ThemeChanged?.Invoke();
                break;
        }
        return IntPtr.Zero;
    }
}
