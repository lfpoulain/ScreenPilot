using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenPilot.App.Infrastructure;

/// <summary>
/// Thème des fenêtres. WPF-UI n'applique le mode sombre DWM (barre de titre, teinte du Mica ou de l'acrylique)
/// qu'à Application.MainWindow ; ScreenPilot n'en a pas. Sans ça, le fond est calculé en clair sous une
/// interface sombre : gris délavé, textes secondaires peu lisibles.
/// </summary>
internal static class WindowTheme
{
    public static void Attach(FluentWindow window)
    {
        void Apply() => WindowBackgroundManager.UpdateBackground(window, ApplicationThemeManager.GetAppTheme(), window.WindowBackdropType);
        void OnChanged(ApplicationTheme theme, System.Windows.Media.Color accent) => window.Dispatcher.BeginInvoke(Apply);

        window.SourceInitialized += (_, _) => Apply();
        ApplicationThemeManager.Changed += OnChanged;
        window.Closed += (_, _) => ApplicationThemeManager.Changed -= OnChanged;
        SystemThemeWatcher.Watch(window, window.WindowBackdropType, true);
    }
}
