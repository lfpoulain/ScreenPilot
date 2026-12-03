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
    private const int MarginDip = 12;

    private readonly FlyoutViewModel _vm;
    private DateTime _lastHidden = DateTime.MinValue;

    /// <summary>Écran choisi à l'ouverture (celui du curseur) ; garde le flyout au même endroit tant qu'il est ouvert.</summary>
    private IntPtr _targetMonitor;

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

        // Passage sur un écran d'un autre DPI : Windows redimensionne la fenêtre en gardant son coin haut-gauche,
        // sans changer sa taille en DIP (donc sans SizeChanged). Sans recalage, le bas passe sous la barre des tâches
        // ou laisse un vide au-dessus.
        DpiChanged += (_, _) =>
        {
            if (!IsVisible) return;
            ApplyMaxHeight();
            Dispatcher.BeginInvoke(PositionNearTray, DispatcherPriority.Loaded);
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
            User32.GetCursorPos(out var cursor);
            _targetMonitor = User32.MonitorFromPoint(cursor, User32.MONITOR_DEFAULTTONEAREST);

            // Fenêtre encore cachée posée sur l'écran cible : son DPI s'applique avant la mise en page.
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            if (User32.TryGetMonitorInfo(_targetMonitor, out var info))
                User32.SetWindowPos(hwnd, User32.HWND_TOPMOST, info.rcWork.Left, info.rcWork.Top, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            ApplyMaxHeight();

            Show();
            PositionNearTray();
            // Deuxième passe après la mise en page (cartes ajoutées, DPI appliqué).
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

    /// <summary>Le flyout ne dépasse jamais la zone de travail : au-delà, la liste des écrans défile.</summary>
    private void ApplyMaxHeight()
    {
        if (!User32.TryGetMonitorInfo(_targetMonitor, out var info)) return;
        var scale = User32.ScaleForMonitor(_targetMonitor);
        var workHeightDip = (info.rcWork.Bottom - info.rcWork.Top) / scale;
        MaxHeight = Math.Max(200, workHeightDip - 2 * MarginDip);
    }

    /// <summary>Coin de la zone de travail de l'écran cible, du côté de la barre des tâches, en pixels physiques.</summary>
    private void PositionNearTray()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !User32.TryGetMonitorInfo(_targetMonitor, out var info)) return;
        User32.GetWindowRect(hwnd, out var rect);

        // Taille WPF plutôt que GetWindowRect : pendant SizeChanged, la fenêtre Windows n'a pas encore été
        // redimensionnée (SizeToContent), et l'ancienne hauteur ferait déborder le flyout sous la barre des tâches.
        var wpfScale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var width = ActualWidth > 0 ? (int)Math.Round(ActualWidth * wpfScale) : rect.Right - rect.Left;
        var height = ActualHeight > 0 ? (int)Math.Round(ActualHeight * wpfScale) : rect.Bottom - rect.Top;
        var margin = (int)Math.Round(MarginDip * User32.ScaleForMonitor(_targetMonitor));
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

        // Jamais au-dessus du haut de la zone de travail, même si la hauteur n'est pas encore plafonnée.
        y = Math.Max(y, work.Top + margin);
        Serilog.Log.Debug("Flyout placé en ({X},{Y}) {W}x{H}, zone de travail ({WL},{WT})-({WR},{WB})",
            x, y, width, height, work.Left, work.Top, work.Right, work.Bottom);
        if (rect.Left == x && rect.Top == y) return;
        User32.SetWindowPos(hwnd, User32.HWND_TOPMOST, x, y, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
    }
}
