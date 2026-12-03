using System.Runtime.InteropServices;
using System.Windows.Interop;
using ScreenPilot.Core.Commands;
using Serilog;

namespace ScreenPilot.App.Input;

public enum HotkeyStatus
{
    Active,
    InvalidCombo,
    InvalidCommand,
    Duplicate,

    /// <summary>Combinaison déjà prise par une autre application (ou par Windows).</summary>
    AlreadyUsed,

    /// <summary>Suspendu pendant la saisie d'un raccourci dans les réglages.</summary>
    Suspended,
}

/// <summary>
/// Raccourcis globaux via RegisterHotKey (pas de hook clavier). Sans MOD_NOREPEAT : une touche tenue
/// envoie des répétitions, que le contrôleur de luminosité transforme en variation continue et accélérée.
/// </summary>
internal sealed class HotkeyManager : IDisposable
{
    private const int WM_HOTKEY = 0x0312;
    private const int ERROR_HOTKEY_ALREADY_REGISTERED = 1409;

    private readonly ILogger _log;
    private readonly HwndSource _window;
    private readonly Dictionary<int, (string Combo, string Command)> _registered = new();
    private IReadOnlyDictionary<string, string> _bindings = new Dictionary<string, string>();
    private int _nextId = 1;
    private bool _suspended;

    public HotkeyManager(ILogger log)
    {
        _log = log.ForContext<HotkeyManager>();
        // Fenêtre message-only : WM_HOTKEY est posté à la fenêtre qui a enregistré le raccourci.
        _window = new HwndSource(new HwndSourceParameters("ScreenPilot.Hotkeys") { ParentWindow = new IntPtr(-3) });
        _window.AddHook(WndProc);
    }

    /// <summary>Combinaison canonique et commande, sur le thread UI.</summary>
    public event Action<string, string>? Pressed;

    public event Action? StatusesChanged;

    public IReadOnlyDictionary<string, HotkeyStatus> Statuses { get; private set; } = new Dictionary<string, HotkeyStatus>();

    /// <summary>Remplace tous les raccourcis. Les clés du résultat sont les combinaisons telles qu'écrites dans la config.</summary>
    public void Apply(IReadOnlyDictionary<string, string> bindings)
    {
        _bindings = bindings;
        UnregisterAll();
        var statuses = new Dictionary<string, HotkeyStatus>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var (comboText, command) in bindings)
        {
            if (!HotkeyCombo.TryParse(comboText, out var combo))
            {
                statuses[comboText] = HotkeyStatus.InvalidCombo;
                continue;
            }
            if (HotkeyCommandParser.Parse(command) is null)
            {
                statuses[comboText] = HotkeyStatus.InvalidCommand;
                continue;
            }
            if (!seen.Add(combo.ToString()))
            {
                statuses[comboText] = HotkeyStatus.Duplicate;
                continue;
            }
            if (_suspended)
            {
                statuses[comboText] = HotkeyStatus.Suspended;
                continue;
            }

            var id = _nextId++;
            if (RegisterHotKey(_window.Handle, id, combo.NativeModifiers, (uint)combo.VirtualKey))
            {
                _registered[id] = (combo.ToString(), command);
                statuses[comboText] = HotkeyStatus.Active;
            }
            else
            {
                var error = Marshal.GetLastWin32Error();
                _log.Warning("Raccourci {Combo} non enregistré (Win32 {Error})", combo, error);
                statuses[comboText] = error == ERROR_HOTKEY_ALREADY_REGISTERED ? HotkeyStatus.AlreadyUsed : HotkeyStatus.InvalidCombo;
            }
        }

        Statuses = statuses;
        _log.Information("Raccourcis : {Active} actif(s) sur {Total}", statuses.Count(s => s.Value == HotkeyStatus.Active), statuses.Count);
        StatusesChanged?.Invoke();
    }

    /// <summary>Pendant la saisie d'une combinaison dans les réglages, sinon Windows la consommerait.</summary>
    public void Suspend()
    {
        if (_suspended) return;
        _suspended = true;
        Apply(_bindings);
    }

    public void Resume()
    {
        if (!_suspended) return;
        _suspended = false;
        Apply(_bindings);
    }

    public void Dispose()
    {
        UnregisterAll();
        _window.RemoveHook(WndProc);
        _window.Dispose();
    }

    private void UnregisterAll()
    {
        foreach (var id in _registered.Keys) UnregisterHotKey(_window.Handle, id);
        _registered.Clear();
    }

    private IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg == WM_HOTKEY && _registered.TryGetValue(wParam.ToInt32(), out var binding))
        {
            handled = true;
            Pressed?.Invoke(binding.Combo, binding.Command);
        }
        return IntPtr.Zero;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr hWnd, int id, uint fsModifiers, uint vk);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr hWnd, int id);
}
