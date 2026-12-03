using System.Windows;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using ScreenPilot.App.Infrastructure;
using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenPilot.App.Actions;

public sealed record ProfilePickerItem(int Number, string Name, string Summary);

/// <summary>
/// Sélecteur de profils façon Win+P : centré sur l'écran du curseur. Flèches ou nouvel appui sur le raccourci
/// pour choisir, Entrée / clic / 1-9 pour appliquer, Échap ou perte du focus pour annuler.
/// </summary>
public partial class ProfilePickerWindow : FluentWindow
{
    private readonly Action<string> _apply;
    private bool _closing;

    public ProfilePickerWindow(IReadOnlyList<ProfilePickerItem> items, int selected, Action<string> apply)
    {
        InitializeComponent();
        _apply = apply;
        List.ItemsSource = items;
        List.SelectedIndex = Math.Clamp(selected, 0, items.Count - 1);

        PreviewKeyDown += OnKey;
        List.MouseLeftButtonUp += (_, e) =>
        {
            if (e.OriginalSource is DependencyObject d && ItemsControlFromContainer(d) is not null) ApplySelected();
        };
        Deactivated += (_, _) => CloseQuietly();
        SystemThemeWatcher.Watch(this);
    }

    public bool IsOpen => IsVisible && !_closing;

    /// <summary>Nouvel appui sur le raccourci pendant l'ouverture : profil suivant.</summary>
    public void SelectNext()
    {
        if (List.Items.Count == 0) return;
        List.SelectedIndex = (List.SelectedIndex + 1) % List.Items.Count;
        FocusSelected();
    }

    public void ShowOnCursorMonitor()
    {
        User32.GetCursorPos(out var cursor);
        var monitor = User32.MonitorFromPoint(cursor, User32.MONITOR_DEFAULTTONEAREST);
        var hwnd = new WindowInteropHelper(this).EnsureHandle();
        if (User32.TryGetMonitorInfo(monitor, out var info))
            User32.SetWindowPos(hwnd, User32.HWND_TOPMOST, info.rcWork.Left, info.rcWork.Top, 0, 0, User32.SWP_NOSIZE | User32.SWP_NOACTIVATE);
        Show();
        UpdateLayout();
        if (User32.TryGetMonitorInfo(monitor, out info))
        {
            var scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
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
        FocusSelected();
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        switch (key)
        {
            case Key.Escape:
                CloseQuietly();
                e.Handled = true;
                break;
            case Key.Enter or Key.Space:
                ApplySelected();
                e.Handled = true;
                break;
            case >= Key.D1 and <= Key.D9:
                ApplyNumber(key - Key.D0);
                e.Handled = true;
                break;
            case >= Key.NumPad1 and <= Key.NumPad9:
                ApplyNumber(key - Key.NumPad0);
                e.Handled = true;
                break;
        }
    }

    private void ApplyNumber(int number)
    {
        if (number > List.Items.Count) return;
        List.SelectedIndex = number - 1;
        ApplySelected();
    }

    private void ApplySelected()
    {
        if (List.SelectedItem is not ProfilePickerItem item) return;
        CloseQuietly();
        _apply(item.Name);
    }

    private void CloseQuietly()
    {
        if (_closing) return;
        _closing = true;
        Close();
    }

    private void FocusSelected()
    {
        List.ScrollIntoView(List.SelectedItem);
        List.UpdateLayout();
        if (List.ItemContainerGenerator.ContainerFromIndex(List.SelectedIndex) is UIElement container) container.Focus();
    }

    private System.Windows.Controls.ItemsControl? ItemsControlFromContainer(DependencyObject source) =>
        System.Windows.Controls.ItemsControl.ContainerFromElement(List, source) is not null ? List : null;
}
