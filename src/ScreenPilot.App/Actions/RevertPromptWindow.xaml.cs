using System.Windows.Interop;
using System.Windows;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core;
using Wpf.Ui.Controls;

namespace ScreenPilot.App.Actions;

/// <summary>Confirmation façon « changement de résolution » de Windows : sans réponse, les écrans reviennent.</summary>
public partial class RevertPromptWindow : FluentWindow
{
    public RevertPromptWindow(Action keep, Action revert)
    {
        InitializeComponent();
        KeepButton.Click += (_, _) => keep();
        RevertButton.Click += (_, _) => revert();
        WindowTheme.Attach(this);
    }

    /// <param name="remaining">Part du délai restante, de 1 à 0.</param>
    public void Update(IEnumerable<string> lines, int secondsLeft, double remaining)
    {
        Details.Text = string.Join(Environment.NewLine, lines);
        CountdownBar.Value = Math.Clamp(remaining, 0, 1);
        Countdown.Text = secondsLeft <= 1
            ? L.T("Retour automatique dans 1 seconde.")
            : L.F("Retour automatique dans {0} secondes.", secondsLeft);
    }

    /// <summary>Centre la fenêtre dans la zone de travail de l'écran donné, puis l'active.</summary>
    public void ShowOn(IntPtr monitor)
    {
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (User32.TryGetMonitorInfo(monitor, out var info))
            User32.SetWindowPos(hwnd, User32.HWND_TOPMOST, info.rcWork.Left, info.rcWork.Top, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Show();
        UpdateLayout();
        if (User32.TryGetMonitorInfo(monitor, out info))
        {
            var scale = System.Windows.Media.VisualTreeHelper.GetDpi(this).DpiScaleX;
            var width = (int)Math.Round(ActualWidth * scale);
            var height = (int)Math.Round(ActualHeight * scale);
            var work = info.rcWork;
            User32.SetWindowPos(hwnd, User32.HWND_TOPMOST,
                work.Left + (work.Right - work.Left - width) / 2,
                work.Top + (work.Bottom - work.Top - height) / 2,
                0, 0, User32.SWP_NOSIZE);
        }
        Activate();
        User32.SetForegroundWindow(hwnd);
    }
}
