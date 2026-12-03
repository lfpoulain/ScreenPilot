using ScreenPilot.App.Infrastructure;
using ScreenPilot.App.Input;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Monitors;
using ScreenPilot.Core;

namespace ScreenPilot.App.Settings;

public sealed record Choice(string Value, string Label);

/// <summary>Page « Luminosité » : pas, accélération, écran visé, molette. Chaque changement est enregistré tout de suite.</summary>
public sealed class BrightnessSettingsViewModel : ObservableObject
{
    private readonly ConfigStore _config;
    private readonly MonitorRegistry _registry;

    public BrightnessSettingsViewModel(ConfigStore config, MonitorRegistry registry)
    {
        _config = config;
        _registry = registry;
        Reload();
    }

    public IReadOnlyList<Choice> ModifierChoices { get; } = new[]
    {
        new Choice("Ctrl+Alt", "Ctrl + Alt"),
        new Choice("Ctrl+Shift", L.T("Ctrl + Maj")),
        new Choice("Alt+Shift", L.T("Alt + Maj")),
        new Choice("Ctrl+Win", "Ctrl + Win"),
        new Choice("Alt+Win", "Alt + Win"),
    };

    public IReadOnlyList<Choice> TargetChoices { get; private set; } = Array.Empty<Choice>();

    private BrightnessConfig Current => _config.Current.Brightness;

    public int Step
    {
        get => Current.Step;
        set => Save(b => b.Step = Math.Clamp(value, 1, 25));
    }

    public int FineStep
    {
        get => Current.FineStep;
        set => Save(b => b.FineStep = Math.Clamp(value, 1, 10));
    }

    public bool Acceleration
    {
        get => Current.Acceleration;
        set => Save(b => b.Acceleration = value);
    }

    public Choice? Target
    {
        get => TargetChoices.FirstOrDefault(c => string.Equals(c.Value, Current.Target, StringComparison.OrdinalIgnoreCase))
               ?? TargetChoices.FirstOrDefault();
        set
        {
            if (value is not null) Save(b => b.Target = value.Value);
        }
    }

    public bool WheelEnabled
    {
        get => Current.Wheel.Enabled;
        set => Save(b => b.Wheel.Enabled = value);
    }

    public Choice? WheelModifiers
    {
        get => ModifierChoices.FirstOrDefault(c => HotkeyCombo.Normalize(c.Value + "+F13") == HotkeyCombo.Normalize(Current.Wheel.Modifiers + "+F13"))
               ?? ModifierChoices[0];
        set
        {
            if (value is not null) Save(b => b.Wheel.Modifiers = value.Value);
        }
    }

    public bool TrayWheel
    {
        get => Current.Wheel.TrayIcon;
        set => Save(b => b.Wheel.TrayIcon = value);
    }

    public void Reload()
    {
        var config = _config.Current;
        var choices = new List<Choice>
        {
            new(BrightnessTargets.UnderCursor, L.T("Écran sous le curseur")),
            new(BrightnessTargets.ActiveWindow, L.T("Écran de la fenêtre active")),
            new(BrightnessTargets.All, L.T("Tous les écrans")),
        };
        choices.AddRange(_registry.Monitors.Select(m => new Choice(m.Key.ToString(), L.F("Toujours : {0}", DisplayNames.MonitorName(config, m)))));

        // Écran fixe débranché : on le garde dans la liste pour ne pas perdre le réglage.
        if (choices.All(c => !string.Equals(c.Value, config.Brightness.Target, StringComparison.OrdinalIgnoreCase)))
            choices.Add(new Choice(config.Brightness.Target, L.F("Toujours : {0}", L.F("{0} (non connecté)", config.Brightness.Target))));

        TargetChoices = choices;
        Raise(nameof(TargetChoices));
        Raise(string.Empty);
    }

    private void Save(Action<BrightnessConfig> change)
    {
        _config.Update(c => change(c.Brightness));
        Raise(string.Empty);
    }
}
