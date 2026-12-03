using System.Collections.ObjectModel;
using System.Windows.Threading;
using ScreenPilot.App.Infrastructure;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.App.Flyout;

public sealed class FlyoutViewModel : ObservableObject
{
    private readonly MonitorRegistry _registry;
    private readonly CommandService _commands;
    private readonly ConfigStore _config;
    private readonly BrightnessController _brightness;
    private readonly Func<MonitorEntry, byte, Task<bool>> _switchInput;
    private readonly Action<string> _applyProfile;
    private readonly ILogger _log;
    private readonly Dispatcher _dispatcher;
    private readonly ProportionalLink<MonitorCardViewModel> _link = new();

    /// <summary>Dernières cibles du slider commun : un écart ensuite vient d'ailleurs (raccourci, profil…).</summary>
    private readonly Dictionary<MonitorCardViewModel, double> _allTargets = new();
    private bool _settingFromAll;
    private double _allBrightness;
    private bool _linkProportional;
    private bool _isBusy;
    private bool _isOpen;
    private bool _refreshing;
    private bool _refreshAgain;
    private bool _applyingAll;
    private DateTime _lastAllChange = DateTime.MinValue;

    public FlyoutViewModel(MonitorRegistry registry, CommandService commands, BrightnessController brightness,
        Func<MonitorEntry, byte, Task<bool>> switchInput, Action<string> applyProfile,
        StateStore state, ConfigStore config, ILogger log, Dispatcher dispatcher,
        Action? openSettings = null)
    {
        RefreshCommand = new RelayCommand(() => _ = RefreshAsync());
        OpenSettingsCommand = new RelayCommand(() => openSettings?.Invoke());
        _brightness = brightness;
        _switchInput = switchInput;
        _applyProfile = applyProfile;
        _registry = registry;
        _commands = commands;
        _config = config;
        _linkProportional = config.Current.Flyout.Proportional;
        RebuildProfiles();
        _log = log.ForContext<FlyoutViewModel>();
        _dispatcher = dispatcher;

        // Le StateStore publie depuis les threads DDC : on repasse sur le thread UI.
        state.Changed += s =>
        {
            if (_dispatcher.CheckAccess()) OnStateChanged(s);
            else _dispatcher.BeginInvoke(() => OnStateChanged(s));
        };

        config.Changed += c =>
        {
            void Apply()
            {
                foreach (var card in Monitors) card.OnConfigChanged();
                RebuildProfiles();
                Set(ref _linkProportional, c.Flyout.Proportional, nameof(LinkProportional));
            }

            if (_dispatcher.CheckAccess()) Apply();
            else _dispatcher.BeginInvoke(Apply);
        };
    }

    public ObservableCollection<MonitorCardViewModel> Monitors { get; } = new();

    public System.Windows.Input.ICommand RefreshCommand { get; }

    public System.Windows.Input.ICommand OpenSettingsCommand { get; }

    /// <summary>Profils activables d'un clic depuis le flyout.</summary>
    public ObservableCollection<ProfileChipViewModel> Profiles { get; } = new();

    public bool HasProfiles => Profiles.Count > 0;

    public void RebuildProfiles()
    {
        Profiles.Clear();
        foreach (var name in _config.Current.Profiles.Keys.OrderBy(n => n, StringComparer.CurrentCultureIgnoreCase))
            Profiles.Add(new ProfileChipViewModel(name, () => _applyProfile(name)));
        Raise(nameof(HasProfiles));
    }

    public bool IsBusy
    {
        get => _isBusy;
        private set => Set(ref _isBusy, value);
    }

    public bool IsEmpty => Monitors.Count == 0 && !IsBusy;

    /// <summary>Slider « tous les écrans » : visible dès que deux écrans sont pilotables.</summary>
    public bool ShowAllSlider => Monitors.Count(m => m.IsControllable && m.HasBrightness) > 1;

    /// <summary>
    /// Pourcentage commun. Mode identique : chaque écran prend ce pourcentage.
    /// Mode proportionnel : chaque écran garde son écart relatif, mesuré au début du geste.
    /// </summary>
    public double AllBrightness
    {
        get => _allBrightness;
        set
        {
            if (!Set(ref _allBrightness, Math.Round(value)) || _applyingAll) return;
            _lastAllChange = DateTime.UtcNow;
            ApplyAll(_allBrightness);
        }
    }

    public bool LinkProportional
    {
        get => _linkProportional;
        set
        {
            if (!Set(ref _linkProportional, value)) return;
            ResetLink();
            if (_config.Current.Flyout.Proportional != value) _config.Update(c => c.Flyout.Proportional = value);
        }
    }

    public void OnOpened()
    {
        _isOpen = true;
        if (!_refreshing) _ = ReadAllAsync();
    }

    public void OnClosed() => _isOpen = false;

    /// <summary>Ré-énumère, reconstruit les cartes, détecte le DDC et relit l'état si le flyout est ouvert.</summary>
    public async Task RefreshAsync()
    {
        if (_refreshing)
        {
            _refreshAgain = true;
            return;
        }

        _refreshing = true;
        IsBusy = true;
        Raise(nameof(IsEmpty));
        try
        {
            do
            {
                _refreshAgain = false;
                await _registry.RefreshAsync();
                Rebuild();
                await _registry.EnsureAllDetectedAsync();
                if (_isOpen) await ReadAllAsync();
            }
            while (_refreshAgain);
        }
        catch (Exception ex)
        {
            _log.Error(ex, "Rafraîchissement des écrans en échec");
        }
        finally
        {
            _refreshing = false;
            IsBusy = false;
            Raise(nameof(IsEmpty));
        }
    }

    private async Task ReadAllAsync()
    {
        await Task.WhenAll(Monitors.ToList().Select(m => m.ReadAsync()));
        UpdateAllFromCards();
    }

    private void Rebuild()
    {
        foreach (var card in Monitors) card.UserChangedBrightness -= OnCardChanged;
        Monitors.Clear();
        foreach (var entry in _registry.Monitors)
        {
            var card = new MonitorCardViewModel(entry, _commands, _brightness, _switchInput, _commands.State.Get(entry.Key), () => _config.Current, _log);
            card.UserChangedBrightness += OnCardChanged;
            Monitors.Add(card);
        }
        ResetLink();
        Raise(nameof(ShowAllSlider));
        Raise(nameof(IsEmpty));
    }

    private void OnStateChanged(MonitorState state)
    {
        var card = Monitors.FirstOrDefault(m => m.Key == state.Key);
        if (card is null) return;
        card.ApplyState(state);
        Raise(nameof(ShowAllSlider));

        // Luminosité changée hors du slider commun (raccourci, molette, profil, autre app) : nouvelles proportions.
        // Pendant le geste et juste après, les écritures fusionnées publient des valeurs intermédiaires.
        if (_link.IsActive && DateTime.UtcNow - _lastAllChange > TimeSpan.FromSeconds(2)
            && (!_allTargets.TryGetValue(card, out var target) || Math.Abs(card.BrightnessPercent - target) > 1.5))
            ResetLink();
        UpdateAllFromCards();
    }

    private void OnCardChanged(MonitorCardViewModel card)
    {
        if (_settingFromAll) return;
        ResetLink();
        UpdateAllFromCards();
    }

    private void ResetLink()
    {
        _link.Reset();
        _allTargets.Clear();
    }

    private void ApplyAll(double percent)
    {
        var cards = Monitors.Where(m => m.IsControllable && m.HasBrightness).ToList();
        if (cards.Count == 0) return;

        var targets = LinkProportional
            ? _link.Targets(cards.ToDictionary(c => c, c => c.BrightnessPercent), percent)
            : cards.ToDictionary(c => c, _ => percent);

        _settingFromAll = true;
        try
        {
            foreach (var (card, target) in targets)
            {
                card.SetPercent(target);
                _allTargets[card] = card.BrightnessPercent;
            }
        }
        finally
        {
            _settingFromAll = false;
        }
    }

    /// <summary>
    /// Le slider commun affiche la moyenne des écrans, sauf pendant que l'utilisateur le manipule et tant que
    /// des proportions sont mémorisées (près de 0 ou 100 %, la moyenne ne correspond plus à sa position).
    /// </summary>
    private void UpdateAllFromCards()
    {
        if (DateTime.UtcNow - _lastAllChange < TimeSpan.FromSeconds(1)) return;
        if (LinkProportional && _link.IsActive) return;
        var cards = Monitors.Where(m => m.IsControllable && m.HasBrightness).ToList();
        if (cards.Count == 0) return;

        _applyingAll = true;
        try
        {
            AllBrightness = cards.Average(c => c.BrightnessPercent);
        }
        finally
        {
            _applyingAll = false;
        }
    }
}

public sealed class ProfileChipViewModel
{
    public ProfileChipViewModel(string name, Action apply)
    {
        Name = name;
        ApplyCommand = new RelayCommand(apply);
    }

    public string Name { get; }

    public System.Windows.Input.ICommand ApplyCommand { get; }
}