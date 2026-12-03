namespace ScreenPilot.Core.Ddc;

/// <summary>Échec d'un échange DDC/CI (écran muet, code non supporté, handle invalide…).</summary>
public class DdcException : Exception
{
    public int Win32Error { get; }

    public DdcException(string message, int win32Error = 0, Exception? inner = null)
        : base(win32Error == 0 ? message : $"{message} (Win32 0x{win32Error:X8})", inner)
    {
        Win32Error = win32Error;
    }
}
