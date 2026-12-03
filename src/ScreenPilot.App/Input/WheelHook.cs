using System.Runtime.InteropServices;
using System.Windows.Input;
using System.Windows.Threading;
using Serilog;

namespace ScreenPilot.App.Input;

public enum WheelOrigin
{
    /// <summary>Modificateur(s) + molette n'importe où.</summary>
    Global,

    /// <summary>Molette au-dessus de l'icône de la zone de notification, sans modificateur.</summary>
    TrayIcon,
}

/// <param name="Sign">+1 vers le haut, -1 vers le bas.</param>
/// <param name="Fine">Shift en plus des modificateurs configurés : pas fin.</param>
/// <param name="X">Position du curseur, pixels physiques.</param>
public readonly record struct WheelNotch(int Sign, bool Fine, WheelOrigin Origin, int X, int Y);

/// <summary>
/// Hook souris bas niveau (WH_MOUSE_LL) sur un thread dédié avec sa propre boucle de messages.
/// Le callback ne fait que lire les modificateurs (GetAsyncKeyState), poster l'événement au thread UI
/// et rendre la main : aucun appel DDC ici, sinon Windows désinstalle le hook (délai LowLevelHooksTimeout).
/// La molette captée est consommée pour ne pas faire défiler la fenêtre dessous.
/// Limite Windows (UIPI) : rien n'est reçu quand une fenêtre lancée en administrateur a le focus.
/// </summary>
internal sealed class WheelHook : IDisposable
{
    private const int WH_MOUSE_LL = 14;
    private const int WM_MOUSEWHEEL = 0x020A;
    private const int WM_QUIT = 0x0012;
    private const int WHEEL_DELTA = 120;
    private const int VK_SHIFT = 0x10, VK_CONTROL = 0x11, VK_MENU = 0x12, VK_LWIN = 0x5B, VK_RWIN = 0x5C;

    private readonly Dispatcher _ui;
    private readonly ILogger _log;
    private readonly HookProc _proc;
    private Thread? _thread;
    private uint _threadId;

    // Lus par le callback (thread du hook), écrits par le thread UI : instantané immuable remplacé en bloc.
    private volatile Settings _settings = new(false, ModifierKeys.None, false, null);
    private int _accumulated;

    public WheelHook(Dispatcher ui, ILogger log)
    {
        _ui = ui;
        _log = log.ForContext<WheelHook>();
        _proc = Callback; // gardé vivant : le GC ne doit pas collecter le délégué passé à Windows
    }

    /// <summary>Levé sur le thread UI, un appel par cran (120 unités, molettes haute résolution cumulées).</summary>
    public event Action<WheelNotch>? Notch;

    public void Configure(bool globalEnabled, ModifierKeys modifiers, bool trayEnabled)
    {
        var current = _settings;
        _settings = current with { GlobalEnabled = globalEnabled && modifiers != ModifierKeys.None, Modifiers = modifiers, TrayEnabled = trayEnabled };
        var needed = _settings.GlobalEnabled || _settings.TrayEnabled;
        if (needed && _thread is null) Start();
        else if (!needed && _thread is not null) Stop();
    }

    /// <summary>Rectangle de l'icône, mis à jour au survol de celle-ci ; null si inconnu.</summary>
    public void SetTrayRect(RECT? rect) => _settings = _settings with { TrayRect = rect };

    public void Dispose() => Stop();

    private void Start()
    {
        var ready = new ManualResetEventSlim();
        _thread = new Thread(() =>
        {
            _threadId = GetCurrentThreadId();
            var hook = SetWindowsHookEx(WH_MOUSE_LL, _proc, GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) _log.Error("Hook molette non installé (Win32 {Error})", Marshal.GetLastWin32Error());
            else _log.Information("Hook molette installé");
            ready.Set();
            while (GetMessage(out _, IntPtr.Zero, 0, 0) > 0)
            {
            }
            if (hook != IntPtr.Zero) UnhookWindowsHookEx(hook);
        })
        {
            IsBackground = true,
            Name = "Hook molette",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
        ready.Wait(TimeSpan.FromSeconds(2));
    }

    private void Stop()
    {
        if (_thread is null) return;
        PostThreadMessage(_threadId, WM_QUIT, IntPtr.Zero, IntPtr.Zero);
        _thread.Join(TimeSpan.FromSeconds(2));
        _thread = null;
        _log.Information("Hook molette retiré");
    }

    private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
    {
        if (nCode >= 0 && wParam == WM_MOUSEWHEEL)
        {
            var data = Marshal.PtrToStructure<MSLLHOOKSTRUCT>(lParam);
            var settings = _settings;
            WheelOrigin? origin = null;
            var fine = false;

            if (settings.TrayEnabled && settings.TrayRect is { } r
                && data.pt.X >= r.Left && data.pt.X < r.Right && data.pt.Y >= r.Top && data.pt.Y < r.Bottom)
            {
                origin = WheelOrigin.TrayIcon;
            }
            else if (settings.GlobalEnabled && MatchModifiers(settings.Modifiers, out fine))
            {
                origin = WheelOrigin.Global;
            }

            if (origin is { } o)
            {
                var delta = (short)((data.mouseData >> 16) & 0xFFFF);
                _accumulated += delta;
                while (Math.Abs(_accumulated) >= WHEEL_DELTA)
                {
                    var sign = Math.Sign(_accumulated);
                    _accumulated -= sign * WHEEL_DELTA;
                    var notch = new WheelNotch(sign, fine, o, data.pt.X, data.pt.Y);
                    _ui.BeginInvoke(() => Notch?.Invoke(notch));
                }
                return new IntPtr(1); // consommé
            }
            _accumulated = 0;
        }
        return CallNextHookEx(IntPtr.Zero, nCode, wParam, lParam);
    }

    /// <summary>
    /// Les modificateurs configurés doivent tous être enfoncés, et aucun autre, sauf Shift
    /// (quand il n'est pas déjà requis) qui donne le pas fin.
    /// </summary>
    private static bool MatchModifiers(ModifierKeys required, out bool fine)
    {
        var pressed = ModifierKeys.None;
        if (Down(VK_CONTROL)) pressed |= ModifierKeys.Control;
        if (Down(VK_MENU)) pressed |= ModifierKeys.Alt;
        if (Down(VK_SHIFT)) pressed |= ModifierKeys.Shift;
        if (Down(VK_LWIN) || Down(VK_RWIN)) pressed |= ModifierKeys.Windows;

        fine = false;
        if ((pressed & required) != required) return false;
        var extra = pressed & ~required;
        if (extra == ModifierKeys.None) return true;
        if (extra == ModifierKeys.Shift)
        {
            fine = true;
            return true;
        }
        return false;
    }

    private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

    private sealed record Settings(bool GlobalEnabled, ModifierKeys Modifiers, bool TrayEnabled, RECT? TrayRect);

    [StructLayout(LayoutKind.Sequential)]
    public struct RECT
    {
        public int Left, Top, Right, Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSLLHOOKSTRUCT
    {
        public POINT pt;
        public uint mouseData;
        public uint flags;
        public uint time;
        public IntPtr dwExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MSG
    {
        public IntPtr hwnd;
        public uint message;
        public IntPtr wParam;
        public IntPtr lParam;
        public uint time;
        public POINT pt;
    }

    private delegate IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern IntPtr SetWindowsHookEx(int idHook, HookProc lpfn, IntPtr hMod, uint dwThreadId);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnhookWindowsHookEx(IntPtr hhk);

    [DllImport("user32.dll")]
    private static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll")]
    private static extern int GetMessage(out MSG lpMsg, IntPtr hWnd, uint wMsgFilterMin, uint wMsgFilterMax);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostThreadMessage(uint idThread, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("kernel32.dll")]
    private static extern uint GetCurrentThreadId();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? lpModuleName);
}
