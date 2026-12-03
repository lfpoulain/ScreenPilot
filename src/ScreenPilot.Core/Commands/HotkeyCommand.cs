using System.Globalization;

namespace ScreenPilot.Core.Commands;

public enum StepKind
{
    /// <summary>Pas normal (<c>brightness.step</c>), doublé par l'accélération.</summary>
    Normal,

    /// <summary>Pas fin (<c>brightness.fineStep</c>), jamais accéléré.</summary>
    Fine,

    /// <summary>Quantité écrite dans la commande (« +10 »).</summary>
    Fixed,
}

/// <summary>Action associée à un raccourci, avec la même syntaxe que la CLI.</summary>
public abstract record HotkeyAction
{
    public abstract string Format();
}

/// <param name="Monitor">Écran visé (clé, nom ou index) ; null = cible par défaut des réglages.</param>
/// <param name="Sign">+1 ou -1.</param>
public sealed record BrightnessAction(string? Monitor, int Sign, StepKind Step, int Amount = 0) : HotkeyAction
{
    public override string Format()
    {
        var sign = Sign < 0 ? "-" : "+";
        var delta = Step switch
        {
            StepKind.Normal => sign + "step",
            StepKind.Fine => sign + "fineStep",
            _ => sign + Amount.ToString(CultureInfo.InvariantCulture),
        };
        return Monitor is null ? $"brightness {delta}" : $"brightness {Monitor} {delta}";
    }
}

/// <summary>Changement de source (exécuté à partir de l'étape 5).</summary>
public sealed record InputAction(string Monitor, string Input) : HotkeyAction
{
    public override string Format() => $"input {Monitor} {Input}";
}

/// <summary>Application directe d'un profil.</summary>
public sealed record ProfileAction(string Profile) : HotkeyAction
{
    public override string Format() => $"profile {Profile}";
}

/// <summary>Ouvre le sélecteur de profils (façon Win+P) ; un nouvel appui passe au profil suivant.</summary>
public sealed record ProfilePickerAction : HotkeyAction
{
    public const string Command = "profiles";

    public override string Format() => Command;
}

public static class HotkeyCommandParser
{
    /// <summary>
    /// <c>brightness [écran] +step|-step|+fineStep|-fineStep|+N|-N</c>, <c>input &lt;écran&gt; &lt;source&gt;</c>,
    /// <c>profile &lt;nom&gt;</c>, <c>profiles</c> (sélecteur). Un nom d'écran peut contenir des espaces. Null si la commande est invalide.
    /// </summary>
    public static HotkeyAction? Parse(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return null;
        var tokens = text.Trim().Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var verb = tokens[0].ToLowerInvariant();

        switch (verb)
        {
            case "brightness" when tokens.Length >= 2:
            {
                var delta = tokens[^1];
                var monitor = tokens.Length > 2 ? string.Join(' ', tokens[1..^1]) : null;
                return ParseDelta(delta) is var (sign, step, amount) && sign != 0
                    ? new BrightnessAction(monitor, sign, step, amount)
                    : null;
            }
            case "input" when tokens.Length >= 3:
                return new InputAction(string.Join(' ', tokens[1..^1]), tokens[^1]);
            case "profile" when tokens.Length >= 2:
                return new ProfileAction(string.Join(' ', tokens[1..]));
            case ProfilePickerAction.Command when tokens.Length == 1:
                return new ProfilePickerAction();
            default:
                return null;
        }
    }

    private static (int Sign, StepKind Step, int Amount) ParseDelta(string delta)
    {
        if (delta.Length < 2 || delta[0] is not ('+' or '-')) return (0, StepKind.Normal, 0);
        var sign = delta[0] == '-' ? -1 : 1;
        var rest = delta[1..];
        if (rest.Equals("step", StringComparison.OrdinalIgnoreCase)) return (sign, StepKind.Normal, 0);
        if (rest.Equals("fineStep", StringComparison.OrdinalIgnoreCase)) return (sign, StepKind.Fine, 0);
        return int.TryParse(rest, NumberStyles.None, CultureInfo.InvariantCulture, out var amount) && amount is > 0 and <= 100
            ? (sign, StepKind.Fixed, amount)
            : (0, StepKind.Normal, 0);
    }
}
