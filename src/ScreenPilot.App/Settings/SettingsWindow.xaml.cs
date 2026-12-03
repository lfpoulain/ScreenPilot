using Wpf.Ui.Appearance;
using Wpf.Ui.Controls;

namespace ScreenPilot.App.Settings;

/// <summary>Fenêtre de réglages (NavigationView WPF-UI). Les modifications sont enregistrées au fil de l'eau.</summary>
public partial class SettingsWindow : FluentWindow
{
    private readonly MonitorsSettingsViewModel _monitors;

    internal SettingsWindow(MonitorsSettingsViewModel monitors, BrightnessSettingsViewModel brightness, ProfilesSettingsViewModel profiles,
        ShortcutsSettingsViewModel shortcuts, AdvancedSettingsViewModel advanced, GeneralSettingsViewModel general)
    {
        InitializeComponent();
        _monitors = monitors;

        var pages = new PageProvider(new MonitorsPage(monitors), new BrightnessPage(brightness), new ProfilesPage(profiles), new ShortcutsPage(shortcuts), new AdvancedPage(advanced), new GeneralPage(general));
        Navigation.SetServiceProvider(pages);
        Loaded += (_, _) => Navigation.Navigate(typeof(MonitorsPage));
        Closing += (_, _) =>
        {
            _monitors.FlushPendingSaves();
            shortcuts.EndCapture();
        };
        SystemThemeWatcher.Watch(this);
    }

    /// <summary>Les pages sont créées une fois, avec leur view-model.</summary>
    private sealed class PageProvider : IServiceProvider
    {
        private readonly Dictionary<Type, object> _pages;

        public PageProvider(params object[] pages) => _pages = pages.ToDictionary(p => p.GetType());

        public object? GetService(Type serviceType) => _pages.TryGetValue(serviceType, out var page) ? page : null;
    }
}
