using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenPilot.App.Infrastructure;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenPilot.App.Flyout;

/// <summary>Panneau façon centre de contrôle, ancré au-dessus de la barre des tâches, fermé à la perte de focus.</summary>
public partial class FlyoutWindow : FluentWindow
{
    private readonly FlyoutViewModel _vm;
    private DateTime _lastHidden = DateTime.MinValue;

    public event Action? FlyoutOpened;

    public event Action? FlyoutClosed;

    public FlyoutWindow(FlyoutViewModel vm)
    {
        InitializeComponent();
        _vm = vm;
        DataContext = vm;
        Deactivated += (_, _) => HideFlyout();
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key == Key.Escape) HideFlyout();
        };
        SizeChanged += (_, _) =>
        {
            if (IsVisible) PositionNearTray();
        };
        SystemThemeWatcher.Watch(this);
    }

    /// <summary>
    /// Clic sur l'icône : la perte de focus a déjà caché le flyout juste avant le clic,
    /// on ne le rouvre donc pas s'il vient de se fermer.
    /// </summary>
    public void Toggle()
    {
        if (IsVisible) HideFlyout();
        else if (DateTime.UtcNow - _lastHidden > TimeSpan.FromMilliseconds(300)) ShowFlyout();
    }

    public void ShowFlyout()
    {
        if (!IsVisible)
        {
            Show();
            PositionNearTray();
            // Deuxième passe : si la fenêtre a changé d'écran, WPF a pu la redimensionner (DPI).
            Dispatcher.BeginInvoke(PositionNearTray, DispatcherPriority.Loaded);
            _vm.OnOpened();
            FlyoutOpened?.Invoke();
        }
        Activate();
        User32.SetForegroundWindow(new WindowInteropHelper(this).Handle);
    }

    public void HideFlyout()
    {
        if (!IsVisible) return;
        Hide();
        _lastHidden = DateTime.UtcNow;
        _vm.OnClosed();
        FlyoutClosed?.Invoke();
    }

    private void Card_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: MonitorCardViewModel card })
        {
            card.Nudge(e.Delta > 0 ? 5 : -5);
            e.Handled = true;
        }
    }

    /// <summary>Coin de la zone de travail de l'écran sous le curseur, du côté de la barre des tâches.</summary>
    private void PositionNearTray()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero) return;

        User32.GetCursorPos(out var cursor);
        var monitor = User32.MonitorFromPoint(cursor, User32.MONITOR_DEFAULTTONEAREST);
        var info = new User32.MONITORINFO { cbSize = System.Runtime.InteropServices.Marshal.SizeOf<User32.MONITORINFO>() };
        if (!User32.GetMonitorInfo(monitor, ref info)) return;
        User32.GetWindowRect(hwnd, out var rect);

        var width = rect.Right - rect.Left;
        var height = rect.Bottom - rect.Top;
        var margin = (int)Math.Round(12 * VisualTreeHelper.GetDpi(this).DpiScaleX);
        var work = info.rcWork;
        var full = info.rcMonitor;

        int x, y;
        if (work.Top > full.Top)
        {
            // Barre des tâches en haut
            x = work.Right - width - margin;
            y = work.Top + margin;
        }
        else if (work.Left > full.Left)
        {
            // Barre des tâches à gauche
            x = work.Left + margin;
            y = work.Bottom - height - margin;
        }
        else
        {
            // En bas (cas courant) ou à droite
            x = work.Right - width - margin;
            y = work.Bottom - height - margin;
        }

        User32.SetWindowPos(hwnd, User32.HWND_TOPMOST, x, y, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
    }
}
