using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;
using H.NotifyIcon;
using Microsoft.Win32;
using Wpf.Ui.Controls;
using MenuItem = Wpf.Ui.Controls.MenuItem;

namespace ScreenPilot.App.Tray;

/// <summary>Icône de la zone de notification : clic gauche = flyout, clic droit = menu.</summary>
internal sealed class TrayIconService : IDisposable
{
    private readonly TaskbarIcon _icon;

    public TrayIconService(Action toggleFlyout, Action openSettings, Action refresh, Action openLogs, Action quit)
    {
        var menu = new ContextMenu();
        menu.Items.Add(Item("Réglages…", SymbolRegular.Settings24, openSettings));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Rafraîchir les écrans", SymbolRegular.ArrowSync24, refresh));
        menu.Items.Add(Item("Ouvrir les logs", SymbolRegular.DocumentText24, openLogs));
        menu.Items.Add(new Separator());
        menu.Items.Add(Item("Quitter", SymbolRegular.Dismiss24, quit));

        _icon = new TaskbarIcon
        {
            ToolTipText = "ScreenPilot",
            NoLeftClickDelay = true,
            ContextMenu = menu,
        };
        _icon.TrayLeftMouseUp += (_, _) => toggleFlyout();
        _icon.TrayMouseMove += (_, _) => Hovered?.Invoke();
        UpdateTheme();
    }

    /// <summary>Le curseur passe sur l'icône : bon moment pour relire son rectangle (appel coûteux vers l'Explorateur).</summary>
    public event Action? Hovered;

    /// <summary>Rectangle de l'icône en pixels physiques, ou null (icône masquée dans le menu de débordement…).</summary>
    public Input.WheelHook.RECT? GetIconRect()
    {
        var id = new NOTIFYICONIDENTIFIER
        {
            cbSize = (uint)System.Runtime.InteropServices.Marshal.SizeOf<NOTIFYICONIDENTIFIER>(),
            hWnd = _icon.TrayIcon?.WindowHandle ?? IntPtr.Zero,
            guidItem = _icon.Id,
        };
        return Shell_NotifyIconGetRect(ref id, out var rect) == 0 && rect.Right > rect.Left ? rect : null;
    }

    [System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential)]
    private struct NOTIFYICONIDENTIFIER
    {
        public uint cbSize;
        public IntPtr hWnd;
        public uint uID;
        public Guid guidItem;
    }

    [System.Runtime.InteropServices.DllImport("shell32.dll")]
    private static extern int Shell_NotifyIconGetRect(ref NOTIFYICONIDENTIFIER identifier, out Input.WheelHook.RECT iconLocation);

    public void Show() => _icon.ForceCreate(enablesEfficiencyMode: false);

    /// <summary>Glyphe blanc sur barre des tâches sombre, foncé sur barre claire.</summary>
    public void UpdateTheme()
    {
        var file = TaskbarUsesLightTheme() ? "tray-light.ico" : "tray-dark.ico";
        _icon.IconSource = new BitmapImage(new Uri($"pack://application:,,,/Assets/{file}"));
    }

    public void Dispose() => _icon.Dispose();

    private static MenuItem Item(string header, SymbolRegular symbol, Action action)
    {
        var item = new MenuItem { Header = header, Icon = new SymbolIcon { Symbol = symbol } };
        item.Click += (_, _) => action();
        return item;
    }

    private static bool TaskbarUsesLightTheme()
    {
        using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        return key?.GetValue("SystemUsesLightTheme") is int value && value != 0;
    }
}
