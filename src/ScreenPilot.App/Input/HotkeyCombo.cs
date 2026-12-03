using System.Windows.Input;

namespace ScreenPilot.App.Input;

/// <summary>
/// Combinaison de touches au format de la config : « Ctrl+Alt+Shift+Up », « Ctrl+Alt+1 », « Ctrl+Alt+F1 ».
/// Forme canonique : Ctrl, Alt, Shift, Win puis la touche.
/// </summary>
public readonly record struct HotkeyCombo(ModifierKeys Modifiers, Key Key)
{
    public const uint MOD_ALT = 0x1;
    public const uint MOD_CONTROL = 0x2;
    public const uint MOD_SHIFT = 0x4;
    public const uint MOD_WIN = 0x8;

    public uint NativeModifiers =>
        (Modifiers.HasFlag(ModifierKeys.Alt) ? MOD_ALT : 0)
        | (Modifiers.HasFlag(ModifierKeys.Control) ? MOD_CONTROL : 0)
        | (Modifiers.HasFlag(ModifierKeys.Shift) ? MOD_SHIFT : 0)
        | (Modifiers.HasFlag(ModifierKeys.Windows) ? MOD_WIN : 0);

    public int VirtualKey => KeyInterop.VirtualKeyFromKey(Key);

    /// <summary>
    /// Sans modificateur, seules les touches de fonction F1 à F24 sont acceptées : une lettre seule serait
    /// volée à toutes les applications. Windows refuse F12 seule (réservée au débogueur).
    /// </summary>
    public bool IsValid =>
        Key != Key.None && !IsModifierKey(Key)
        && (Modifiers != ModifierKeys.None || IsFunctionKey(Key));

    public bool IsBareFunctionKey => Modifiers == ModifierKeys.None && IsFunctionKey(Key);

    public static bool IsFunctionKey(Key key) => key is >= Key.F1 and <= Key.F24;

    public override string ToString()
    {
        var parts = new List<string>(5);
        if (Modifiers.HasFlag(ModifierKeys.Control)) parts.Add("Ctrl");
        if (Modifiers.HasFlag(ModifierKeys.Alt)) parts.Add("Alt");
        if (Modifiers.HasFlag(ModifierKeys.Shift)) parts.Add("Shift");
        if (Modifiers.HasFlag(ModifierKeys.Windows)) parts.Add("Win");
        parts.Add(KeyName(Key));
        return string.Join('+', parts);
    }

    public static bool TryParse(string? text, out HotkeyCombo combo)
    {
        combo = default;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var modifiers = ModifierKeys.None;
        Key? key = null;
        foreach (var raw in text.Split('+', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries))
        {
            switch (raw.ToLowerInvariant())
            {
                case "ctrl" or "control" or "ctl":
                    modifiers |= ModifierKeys.Control;
                    break;
                case "alt":
                    modifiers |= ModifierKeys.Alt;
                    break;
                case "shift" or "maj":
                    modifiers |= ModifierKeys.Shift;
                    break;
                case "win" or "windows":
                    modifiers |= ModifierKeys.Windows;
                    break;
                default:
                    if (key is not null || !TryParseKey(raw, out var k)) return false;
                    key = k;
                    break;
            }
        }
        if (key is null) return false;
        combo = new HotkeyCombo(modifiers, key.Value);
        return combo.IsValid;
    }

    /// <summary>Forme canonique, ou null si invalide (sert de clé de config).</summary>
    public static string? Normalize(string? text) => TryParse(text, out var c) ? c.ToString() : null;

    public static bool IsModifierKey(Key key) => key is Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt
        or Key.LeftShift or Key.RightShift or Key.LWin or Key.RWin or Key.System;

    private static string KeyName(Key key) => key switch
    {
        >= Key.D0 and <= Key.D9 => ((int)(key - Key.D0)).ToString(),
        Key.Prior => "PageUp",
        Key.Next => "PageDown",
        _ => key.ToString(),
    };

    private static bool TryParseKey(string text, out Key key)
    {
        if (text.Length == 1 && char.IsAsciiDigit(text[0]))
        {
            key = Key.D0 + (text[0] - '0');
            return true;
        }
        switch (text.ToLowerInvariant())
        {
            case "pageup":
                key = Key.PageUp;
                return true;
            case "pagedown":
                key = Key.PageDown;
                return true;
            case "haut":
                key = Key.Up;
                return true;
            case "bas":
                key = Key.Down;
                return true;
        }
        return Enum.TryParse(text, ignoreCase: true, out key) && Enum.IsDefined(key);
    }
}
