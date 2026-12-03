using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenPilot.App.Flyout;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.App.Input;
using ScreenPilot.App.Osd;
using ScreenPilot.App.Settings;
using ScreenPilot.App.Tray;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;
using Wpf.Ui.Appearance;

namespace ScreenPilot.App;

/// <summary>Assemble le noyau DDC, la config, l'icône de notification, le flyout, les réglages et la surveillance des écrans.</summary>
internal sealed class AppHost : IDisposable
{
    private readonly AppOptions _options;
    private readonly ILogger _log;
    private readonly ILogger _rootLog;
    private readonly IDdcBackend _backend;
    private readonly StateStore _state;
    private readonly MonitorRegistry _registry;
    private readonly ConfigStore _config;
    private readonly FlyoutViewModel _flyoutVm;
    private readonly FlyoutWindow _flyout;
    private readonly TrayIconService _tray;
    private readonly DisplayWatcher _watcher;
    private readonly IdleTrimmer _trimmer;
    private readonly CommandService _commands;
    private readonly BrightnessController _brightness;
    private readonly OsdService _osd;
    private readonly HotkeyManager _hotkeys;
    private readonly WheelHook _wheel;
    private SettingsWindow? _settings;
    private MonitorsSettingsViewModel? _settingsMonitors;
    private BrightnessSettingsViewModel? _settingsBrightness;
    private ShortcutsSettingsViewModel? _settingsShortcuts;

    public AppHost(AppOptions options, ILogger log)
    {
        _options = options;
        _rootLog = log;
        _log = log.ForContext<AppHost>();
        _backend = options.FakeMonitors ? FakeDdcBackend.CreateDefault() : new Dxva2Backend(log);
        _state = new StateStore();
        var cache = options.FakeMonitors ? CapabilitiesCache.Disabled : new CapabilitiesCache(CapabilitiesCache.DefaultDirectory);
        _registry = new MonitorRegistry(_backend, cache, _state, log);
        _commands = new CommandService(_registry, _state, log);
        _config = new ConfigStore(AppPaths.ConfigPath, log);
        _config.Load();

        var dispatcher = Dispatcher.CurrentDispatcher;
        _brightness = new BrightnessController(_commands, () => _config.Current, log);
        _osd = new OsdService();
        _brightness.Feedback += f => dispatcher.BeginInvoke(() => _osd.Show(f));

        _hotkeys = new HotkeyManager(log);
        _hotkeys.Pressed += OnHotkey;
        _wheel = new WheelHook(dispatcher, log);
        _wheel.Notch += OnWheel;
        _config.Changed += _ => dispatcher.BeginInvoke(ApplyInputSettings);

        _flyoutVm = new FlyoutViewModel(_registry, _commands, _brightness, _state, _config, log, dispatcher);
        _flyout = new FlyoutWindow(_flyoutVm);
        _tray = new TrayIconService(
            toggleFlyout: () => _flyout.Toggle(),
            openSettings: OpenSettings,
            refresh: () => _ = RefreshAsync(),
            openLogs: OpenLogs,
            quit: () => Application.Current.Shutdown());
        _tray.Hovered += () => _wheel.SetTrayRect(_tray.GetIconRect());

        _trimmer = new IdleTrimmer(TimeSpan.FromSeconds(5));
        _flyout.FlyoutOpened += _trimmer.Cancel;
        _flyout.FlyoutClosed += ScheduleTrimIfIdle;

        _watcher = new DisplayWatcher();
        _watcher.DisplaysChanged += () =>
        {
            _log.Information("Configuration d'affichage modifiée ou sortie de veille : ré-énumération");
            _ = RefreshAsync();
        };
        _watcher.ThemeChanged += () =>
        {
            _tray.UpdateTheme();
            ApplicationThemeManager.ApplySystemTheme();
        };
    }

    public async void Start()
    {
        if (_options.RenderTarget is { } target && _options.RenderPath is { } path)
        {
            await RenderAsync(target, path);
            return;
        }

        _tray.Show();
        ApplyInputSettings();
        await RefreshAsync();
    }

    public void ShowFlyout() => _flyout.ShowFlyout();

    public void OpenSettings()
    {
        _trimmer.Cancel();
        if (_settings is null)
        {
            _settingsMonitors = new MonitorsSettingsViewModel(_registry, _state, _config, _rootLog);
            _settingsMonitors.Reload();
            _settingsBrightness = new BrightnessSettingsViewModel(_config, _registry);
            _settingsShortcuts = new ShortcutsSettingsViewModel(_config, _registry, _hotkeys);
            _settings = new SettingsWindow(_settingsMonitors, _settingsBrightness, _settingsShortcuts, new GeneralSettingsViewModel(_config, _rootLog));
            _settings.Closed += (_, _) =>
            {
                _settings = null;
                _settingsMonitors = null;
                _settingsBrightness = null;
                _settingsShortcuts = null;
                ScheduleTrimIfIdle();
            };
        }

        _settings.Show();
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    public void Dispose()
    {
        _wheel.Dispose();
        _hotkeys.Dispose();
        _osd.Dispose();
        _watcher.Dispose();
        _tray.Dispose();
        _settings?.Close();
        _flyout.Close();
        _registry.Dispose();
        _backend.Dispose();
    }

    private async Task RefreshAsync()
    {
        _osd.Reset();
        _wheel.SetTrayRect(null); // l'icône a pu bouger (barre des tâches sur un autre écran)
        await _flyoutVm.RefreshAsync();
        _settingsMonitors?.Reload();
        _settingsBrightness?.Reload();
        _settingsShortcuts?.Reload();
        ScheduleTrimIfIdle();
    }

    /// <summary>Raccourcis, molette globale et molette sur l'icône, depuis la config courante.</summary>
    private void ApplyInputSettings()
    {
        var config = _config.Current;
        _hotkeys.Apply(config.Hotkeys);
        var wheel = config.Brightness.Wheel;
        var modifiers = HotkeyCombo.TryParse(wheel.Modifiers + "+F13", out var combo) ? combo.Modifiers : System.Windows.Input.ModifierKeys.None;
        _wheel.Configure(wheel.Enabled, modifiers, wheel.TrayIcon);
    }

    private void OnHotkey(string combo, string command)
    {
        switch (HotkeyCommandParser.Parse(command))
        {
            case BrightnessAction b:
                Adjust(BrightnessTargets.Resolve(_registry, _state, _config.Current, b.Monitor), b.Sign, b.Step, b.Amount);
                break;
            default:
                _log.Information("Raccourci {Combo} : « {Command} » sera géré à l'étape 5 (sources et profils)", combo, command);
                break;
        }
    }

    private void OnWheel(WheelNotch notch)
    {
        var targets = BrightnessTargets.Resolve(_registry, _state, _config.Current, null, (notch.X, notch.Y));
        Adjust(targets, notch.Sign, notch.Fine ? StepKind.Fine : StepKind.Normal, 0);
    }

    private void Adjust(IReadOnlyList<MonitorEntry> targets, int sign, StepKind step, int amount)
    {
        if (targets.Count == 0)
        {
            _log.Debug("Luminosité : aucun écran pilotable visé");
            return;
        }
        _ = _brightness.AdjustAsync(targets, sign, step, amount);
    }

    private void ScheduleTrimIfIdle()
    {
        if (!_flyout.IsVisible && _settings is null) _trimmer.Schedule();
    }

    private void OpenLogs()
    {
        Directory.CreateDirectory(AppLogging.LogDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppLogging.LogDirectory}\"") { UseShellExecute = true });
    }

    /// <summary>
    /// Debug : ouvre le flyout ou les réglages hors écran, les rend dans un PNG (sans Mica ni acrylique) puis quitte.
    /// Cibles : flyout, settings (page Écrans), general.
    /// </summary>
    private async Task RenderAsync(string target, string path)
    {
        try
        {
            if (_options.RenderTheme is "light") ApplicationThemeManager.Apply(ApplicationTheme.Light);
            else if (_options.RenderTheme is "dark") ApplicationThemeManager.Apply(ApplicationTheme.Dark);

            Window window;
            if (target == "flyout")
            {
                window = _flyout;
                _flyout.Left = -10000;
                _flyout.Top = -10000;
                _flyout.ShowActivated = false;
                _flyout.Show();
                _flyoutVm.OnOpened();
                await _flyoutVm.RefreshAsync();
            }
            else
            {
                await _flyoutVm.RefreshAsync();
                OpenSettings();
                window = _settings!;
                window.Left = -10000;
                window.Top = -10000;
                await Task.Delay(300);
                var page = target switch
                {
                    "general" => typeof(GeneralPage),
                    "brightness" => typeof(BrightnessPage),
                    "shortcuts" => typeof(ShortcutsPage),
                    _ => null,
                };
                if (page is not null) _settings!.Navigation.Navigate(page);
            }

            await Task.Delay(500);
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

            var content = (FrameworkElement)window.Content;
            var dpi = VisualTreeHelper.GetDpi(window);
            var width = (int)Math.Ceiling(content.ActualWidth * dpi.DpiScaleX);
            var height = (int)Math.Ceiling(content.ActualHeight * dpi.DpiScaleY);
            var visual = new DrawingVisual();
            using (var dc = visual.RenderOpen())
            {
                var background = (Brush)Application.Current.Resources["ApplicationBackgroundBrush"];
                dc.DrawRectangle(background, null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
                dc.DrawRectangle(new VisualBrush(content), null, new Rect(0, 0, content.ActualWidth, content.ActualHeight));
            }
            var bitmap = new RenderTargetBitmap(width, height, dpi.PixelsPerInchX, dpi.PixelsPerInchY, PixelFormats.Pbgra32);
            bitmap.Render(visual);
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bitmap));
            await using (var file = File.Create(path)) encoder.Save(file);
            _log.Information("{Target} rendu dans {Path}", target, path);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Rendu {Target} en échec", target);
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }
}
