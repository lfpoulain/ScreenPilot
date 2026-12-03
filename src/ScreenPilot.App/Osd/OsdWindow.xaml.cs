using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;
using ScreenPilot.App.Infrastructure;

namespace ScreenPilot.App.Osd;

/// <summary>
/// OSD façon Windows : nom de l'écran et barre de luminosité, en bas au centre de l'écran concerné.
/// Ne prend jamais le focus et laisse passer les clics (WS_EX_NOACTIVATE | WS_EX_TRANSPARENT).
/// </summary>
public partial class OsdWindow : Window
{
    private const int GWL_EXSTYLE = -20;
    private const int WS_EX_TRANSPARENT = 0x20, WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000;

    /// <summary>Distance entre le bas de l'OSD et le bas de la zone de travail, en DIP.</summary>
    private const double BottomOffsetDip = 48;

    private readonly DispatcherTimer _hideTimer;
    private readonly TimeSpan _brightnessHideAfter;
    private IntPtr _monitor;

    public OsdWindow(TimeSpan hideAfter)
    {
        InitializeComponent();
        _brightnessHideAfter = hideAfter;
        _hideTimer = new DispatcherTimer { Interval = hideAfter };
        _hideTimer.Tick += (_, _) =>
        {
            _hideTimer.Stop();
            Hide();
        };
        SourceInitialized += (_, _) =>
        {
            var hwnd = new WindowInteropHelper(this).Handle;
            SetWindowLong(hwnd, GWL_EXSTYLE, GetWindowLong(hwnd, GWL_EXSTYLE) | WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW | WS_EX_TRANSPARENT);
        };
        SizeChanged += (_, _) => Place();
        DpiChanged += (_, _) => Dispatcher.BeginInvoke(Place, DispatcherPriority.Loaded);
    }

    public void ShowBrightness(IntPtr monitor, string name, int value, int max, bool available)
    {
        MessagePanel.Visibility = Visibility.Collapsed;
        BrightnessPanel.Visibility = Visibility.Visible;
        NameText.Text = name;
        UnavailableText.Visibility = available ? Visibility.Collapsed : Visibility.Visible;
        ValueText.Text = available ? value.ToString() : "–";
        var ratio = available && max > 0 ? Math.Clamp(value / (double)max, 0, 1) : 0;
        FillScale.ScaleX = ratio;
        SunIcon.Opacity = available ? 1 : 0.5;
        ShowOn(monitor, _brightnessHideAfter);
    }

    /// <summary>Message de confirmation (source, profil, retour).</summary>
    public void ShowMessage(IntPtr monitor, Wpf.Ui.Controls.SymbolRegular symbol, string title, string detail, TimeSpan duration)
    {
        BrightnessPanel.Visibility = Visibility.Collapsed;
        MessagePanel.Visibility = Visibility.Visible;
        MessageIcon.Symbol = symbol;
        MessageTitle.Text = title;
        MessageDetail.Text = detail;
        MessageDetail.Visibility = string.IsNullOrEmpty(detail) ? Visibility.Collapsed : Visibility.Visible;
        ShowOn(monitor, duration);
    }

    private void ShowOn(IntPtr monitor, TimeSpan duration)
    {
        _hideTimer.Interval = duration;
        if (!IsVisible || monitor != _monitor)
        {
            _monitor = monitor;
            var hwnd = new WindowInteropHelper(this).EnsureHandle();
            if (User32.TryGetMonitorInfo(monitor, out var info))
                User32.SetWindowPos(hwnd, User32.HWND_TOPMOST, info.rcWork.Left, info.rcWork.Top, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
            Show();
        }
        Place();
        _hideTimer.Stop();
        _hideTimer.Start();
    }

    private void Place()
    {
        var hwnd = new WindowInteropHelper(this).Handle;
        if (hwnd == IntPtr.Zero || !User32.TryGetMonitorInfo(_monitor, out var info)) return;

        var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
        var width = (int)Math.Round(ActualWidth * scale);
        var height = (int)Math.Round(ActualHeight * scale);
        var work = info.rcWork;
        var x = work.Left + (work.Right - work.Left - width) / 2;
        var y = work.Bottom - height - (int)Math.Round(BottomOffsetDip * User32.ScaleForMonitor(_monitor));
        User32.SetWindowPos(hwnd, User32.HWND_TOPMOST, x, y, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")]
    private static extern int GetWindowLong(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW")]
    private static extern int SetWindowLong(IntPtr hWnd, int nIndex, int dwNewLong);
}
