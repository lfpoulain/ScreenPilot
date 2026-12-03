using System.Diagnostics;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using ScreenPilot.App.Flyout;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.App.Tray;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;
using Wpf.Ui.Appearance;

namespace ScreenPilot.App;

/// <summary>Assemble le noyau DDC, l'icône de notification, le flyout et la surveillance des écrans.</summary>
internal sealed class AppHost : IDisposable
{
    private readonly AppOptions _options;
    private readonly ILogger _log;
    private readonly IDdcBackend _backend;
    private readonly MonitorRegistry _registry;
    private readonly FlyoutViewModel _flyoutVm;
    private readonly FlyoutWindow _flyout;
    private readonly TrayIconService _tray;
    private readonly DisplayWatcher _watcher;
    private readonly IdleTrimmer _trimmer;

    public AppHost(AppOptions options, ILogger log)
    {
        _options = options;
        _log = log.ForContext<AppHost>();
        _backend = options.FakeMonitors ? FakeDdcBackend.CreateDefault() : new Dxva2Backend(log);
        var state = new StateStore();
        var cache = options.FakeMonitors ? CapabilitiesCache.Disabled : new CapabilitiesCache(CapabilitiesCache.DefaultDirectory);
        _registry = new MonitorRegistry(_backend, cache, state, log);
        var commands = new CommandService(_registry, state, log);

        _flyoutVm = new FlyoutViewModel(_registry, commands, state, log, Dispatcher.CurrentDispatcher);
        _flyout = new FlyoutWindow(_flyoutVm);
        _tray = new TrayIconService(
            toggleFlyout: () => _flyout.Toggle(),
            refresh: () => _ = _flyoutVm.RefreshAsync(),
            openLogs: OpenLogs,
            quit: () => Application.Current.Shutdown());

        _trimmer = new IdleTrimmer(TimeSpan.FromSeconds(5));
        _flyout.FlyoutOpened += _trimmer.Cancel;
        _flyout.FlyoutClosed += _trimmer.Schedule;

        _watcher = new DisplayWatcher();
        _watcher.DisplaysChanged += () =>
        {
            _log.Information("Configuration d'affichage modifiée ou sortie de veille : ré-énumération");
            _ = RefreshThenTrimAsync();
        };
        _watcher.ThemeChanged += () =>
        {
            _tray.UpdateTheme();
            ApplicationThemeManager.ApplySystemTheme();
        };
    }

    public async void Start()
    {
        if (_options.RenderFlyoutPath is { } path)
        {
            await RenderFlyoutAsync(path);
            return;
        }

        _tray.Show();
        await _flyoutVm.RefreshAsync();
        _trimmer.Schedule();
    }

    public void ShowFlyout() => _flyout.ShowFlyout();

    private async Task RefreshThenTrimAsync()
    {
        await _flyoutVm.RefreshAsync();
        if (!_flyout.IsVisible) _trimmer.Schedule();
    }

    public void Dispose()
    {
        _watcher.Dispose();
        _tray.Dispose();
        _flyout.Close();
        _registry.Dispose();
        _backend.Dispose();
    }

    private void OpenLogs()
    {
        Directory.CreateDirectory(AppLogging.LogDirectory);
        Process.Start(new ProcessStartInfo("explorer.exe", $"\"{AppLogging.LogDirectory}\"") { UseShellExecute = true });
    }

    /// <summary>Debug : ouvre le flyout hors écran, le rend dans un PNG (sans le fond acrylique) puis quitte.</summary>
    private async Task RenderFlyoutAsync(string path)
    {
        try
        {
            if (_options.RenderTheme is "light") ApplicationThemeManager.Apply(ApplicationTheme.Light);
            else if (_options.RenderTheme is "dark") ApplicationThemeManager.Apply(ApplicationTheme.Dark);

            _flyout.Left = -10000;
            _flyout.Top = -10000;
            _flyout.ShowActivated = false;
            _flyout.Show();
            _flyoutVm.OnOpened();
            await _flyoutVm.RefreshAsync();
            await Task.Delay(300);
            await Dispatcher.CurrentDispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);

            var content = (FrameworkElement)_flyout.Content;
            var dpi = VisualTreeHelper.GetDpi(_flyout);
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
            _log.Information("Flyout rendu dans {Path}", path);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Rendu du flyout en échec");
        }
        finally
        {
            Application.Current.Shutdown();
        }
    }
}
