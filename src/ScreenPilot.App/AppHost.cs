using System.Diagnostics;
using System.Windows.Media.Imaging;
using System.Windows.Media;
using System.Windows.Threading;
using System.Windows;
using ScreenPilot.App.Actions;
using ScreenPilot.App.Cli;
using ScreenPilot.App.Flyout;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.App.Input;
using ScreenPilot.App.Ipc;
using ScreenPilot.App.Osd;
using ScreenPilot.App.Settings;
using ScreenPilot.App.Tray;
using ScreenPilot.Core;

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
    private readonly ProfileService _profiles;
    private readonly InputSwitcher _switcher;
    private readonly CliPipeServer _pipe;
    private readonly Updates.UpdateService _updates;
    private SettingsWindow? _settings;
    private MonitorsSettingsViewModel? _settingsMonitors;
    private BrightnessSettingsViewModel? _settingsBrightness;
    private ShortcutsSettingsViewModel? _settingsShortcuts;
    private ProfilesSettingsViewModel? _settingsProfiles;
    private AdvancedSettingsViewModel? _settingsAdvanced;

    public AppHost(AppOptions options, ILogger log)
    {
        _options = options;
        _rootLog = log;
        _log = log.ForContext<AppHost>();
        _backend = options.FakeMonitors
            ? FakeDdcBackend.CreateDefault()
            : new InternalPanelBackend(new Dxva2Backend(log), new WmiInternalBrightness(), log);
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
        _config.Changed += c => dispatcher.BeginInvoke(() =>
        {
            ApplyInputSettings();
            _settingsShortcuts?.OnConfigChanged(c);
        });

        _profiles = new ProfileService(_commands, () => _config.Current, log);
        _switcher = new InputSwitcher(_commands, _profiles, _config, _osd, log);
        _pipe = new CliPipeServer(() => new AppCliHost(this, dispatcher), log);
        _updates = new Updates.UpdateService(log, dispatcher);
        _updates.UpdateReady += version => dispatcher.BeginInvoke(() =>
            _osd.ShowMessage(Wpf.Ui.Controls.SymbolRegular.ArrowDownload24, L.F("ScreenPilot {0} est prêt", version),
                L.T("Installé à la fermeture, ou tout de suite depuis Réglages > Général.")));

        _flyoutVm = new FlyoutViewModel(_registry, _commands, _brightness,
            switchInput: (m, input) => _switcher.SwitchAsync(m, input, showOsd: false),
            applyProfile: name => _ = _switcher.ApplyProfileAsync(name),
            _state, _config, log, dispatcher,
            openSettings: () =>
            {
                _flyout?.HideFlyout();
                OpenSettings();
            });
        _flyout = new FlyoutWindow(_flyoutVm);
        _tray = new TrayIconService(
            toggleFlyout: () => _flyout.Toggle(),
            openSettings: OpenSettings,
            refresh: () => _ = RefreshAsync(),
            openLogs: OpenLogs,
            quit: () => Application.Current.Shutdown(),
            profileNames: () => _config.Current.Profiles.Keys.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase).ToList(),
            applyProfile: name => _ = _switcher.ApplyProfileAsync(name));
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
        _flyoutVm.RebuildProfiles();
        _pipe.Start();
        _updates.Start();
        await RefreshAsync();
        if (_options.OpenSettings) OpenSettings();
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
            _settingsProfiles = new ProfilesSettingsViewModel(_config, _commands, _profiles, name => _ = _switcher.ApplyProfileAsync(name));
            _settingsAdvanced = new AdvancedSettingsViewModel(_commands, _config, (m, input) => _switcher.SwitchAsync(m, input));
            _settings = new SettingsWindow(_settingsMonitors, _settingsBrightness, _settingsProfiles, _settingsShortcuts, _settingsAdvanced,
                new GeneralSettingsViewModel(_config, _updates, _rootLog)) { StartPage = _options.SettingsPage };
            _settings.Closed += (_, _) =>
            {
                _settings = null;
                _settingsMonitors = null;
                _settingsBrightness = null;
                _settingsShortcuts = null;
                _settingsProfiles = null;
                _settingsAdvanced = null;
                ScheduleTrimIfIdle();
            };
        }

        _settings.Show();
        if (_settings.WindowState == WindowState.Minimized) _settings.WindowState = WindowState.Normal;
        _settings.Activate();
    }

    public void Dispose()
    {
        _updates.Dispose();
        _pipe.Dispose();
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
        _settingsProfiles?.Reload();
        _settingsAdvanced?.Reload();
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
            case InputAction i:
                var config = _config.Current;
                var monitor = _registry.Resolve(i.Monitor, m => config.Find(m.Key.ToString())?.Name);
                if (monitor is null)
                    _osd.ShowMessage(Wpf.Ui.Controls.SymbolRegular.Warning24, L.F("Écran « {0} » introuvable", i.Monitor));
                else if (!DisplayNames.TryResolveInput(config, monitor.Key, i.Input, out var input))
                    _osd.ShowMessage(Wpf.Ui.Controls.SymbolRegular.Warning24, DisplayNames.MonitorName(config, monitor), L.F("Source « {0} » inconnue", i.Input));
                else
                    _ = _switcher.SwitchAsync(monitor, input);
                break;
            case ProfileAction p:
                _ = _switcher.ApplyProfileAsync(p.Profile);
                break;
            case ProfilePickerAction:
                _switcher.ShowProfilePicker();
                break;
            default:
                _log.Warning("Raccourci {Combo} : commande invalide « {Command} »", combo, command);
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
            else if (target is "osd" or "picker")
            {
                if (target == "osd")
                {
                    var osd = new OsdWindow(TimeSpan.FromMinutes(1));
                    osd.ShowBrightness(IntPtr.Zero, "ProArt", 65, 100, available: true);
                    window = osd;
                }
                else
                {
                    window = new ProfilePickerWindow(
                        [new(1, "Jour", "ProArt PC 70 % · LG UltraFine Mac mini 80 %"), new(2, "Mac sur ProArt", "ProArt Mac"), new(3, "Soir", "ProArt PC 30 % · LG UltraFine Console 25 %")],
                        1, _ => { }) { ShowActivated = false };
                    window.Show();
                }
                window.Left = -10000;
                window.Top = -10000;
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
                    "profiles" => typeof(ProfilesPage),
                    "advanced" => typeof(AdvancedPage),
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
    /// <summary>Commandes CLI reçues par le pipe : exécutées sur les écrans et les files de l'app.</summary>
    private sealed class AppCliHost : ICliHost
    {
        private readonly AppHost _app;
        private readonly Dispatcher _dispatcher;

        public AppCliHost(AppHost app, Dispatcher dispatcher)
        {
            _app = app;
            _dispatcher = dispatcher;
        }

        public MonitorRegistry Registry => _app._registry;
        public StateStore State => _app._state;
        public CommandService Commands => _app._commands;
        public AppConfig Config => _app._config.Current;
        public bool NeedsRefresh => false;

        public async Task<MonitorState> SwitchInputAsync(MonitorEntry monitor, byte input, CancellationToken ct)
        {
            var ok = await _dispatcher.InvokeAsync(() => _app._switcher.SwitchAsync(monitor, input)).Task.Unwrap().ConfigureAwait(false);
            if (!ok) throw new DdcException(L.T("l'écran n'a pas accepté la commande"));
            return State.Get(monitor.Key);
        }

        public Task<ProfileResult> ApplyProfileAsync(string name, CancellationToken ct) =>
            _dispatcher.InvokeAsync(() => _app._switcher.ApplyProfileAsync(name)).Task.Unwrap();

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}