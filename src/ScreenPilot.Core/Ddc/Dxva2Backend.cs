using System.Runtime.InteropServices;
using System.Text;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Ddc;

/// <summary>Backend réel : dxva2.dll pour le DDC/CI, user32.dll pour l'énumération, WMI pour l'EDID.</summary>
public sealed class Dxva2Backend : IDdcBackend
{
    private readonly ILogger _log;
    private readonly object _lock = new();
    private List<PhysicalMonitor> _current = new();
    private readonly HashSet<nint> _retained = new();

    public Dxva2Backend(ILogger log)
    {
        _log = log.ForContext<Dxva2Backend>();
    }

    public IReadOnlyList<PhysicalMonitor> Enumerate()
    {
        lock (_lock)
        {
            DestroyAll();

            var edid = EdidReader.ReadAll(_log);
            var hmonitors = new List<IntPtr>();
            NativeMethods.MonitorEnumProc proc = (IntPtr h, IntPtr hdc, ref NativeMethods.RECT r, IntPtr d) =>
            {
                hmonitors.Add(h);
                return true;
            };
            if (!NativeMethods.EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, proc, IntPtr.Zero))
                _log.Warning("EnumDisplayMonitors a échoué");
            GC.KeepAlive(proc);

            var result = new List<PhysicalMonitor>();
            foreach (var hmon in hmonitors)
            {
                var info = new NativeMethods.MONITORINFOEX { cbSize = Marshal.SizeOf<NativeMethods.MONITORINFOEX>() };
                var gdiName = NativeMethods.GetMonitorInfo(hmon, ref info) ? info.szDevice : "";
                var devicePaths = GetActiveMonitorDevicePaths(gdiName);

                if (!NativeMethods.GetNumberOfPhysicalMonitorsFromHMONITOR(hmon, out var count) || count == 0)
                {
                    _log.Warning("Aucun écran physique pour {Gdi} (Win32 {Error})", gdiName, Marshal.GetLastWin32Error());
                    continue;
                }

                var physical = new NativeMethods.PHYSICAL_MONITOR[count];
                if (!NativeMethods.GetPhysicalMonitorsFromHMONITOR(hmon, count, physical))
                {
                    _log.Warning("GetPhysicalMonitorsFromHMONITOR a échoué pour {Gdi} (Win32 {Error})", gdiName, Marshal.GetLastWin32Error());
                    continue;
                }

                for (var i = 0; i < count; i++)
                {
                    var path = i < devicePaths.Count ? devicePaths[i] : "";
                    var pm = new PhysicalMonitor(
                        physical[i].hPhysicalMonitor,
                        physical[i].szPhysicalMonitorDescription ?? "",
                        path,
                        hmon,
                        gdiName,
                        EdidReader.Match(edid, path));
                    _log.Debug("Écran trouvé : {Gdi} « {Description} » {Path} EDID={Edid}", gdiName, pm.Description, path, pm.Edid);
                    result.Add(pm);
                }
            }

            _current = result;
            return result;
        }
    }

    public VcpValue GetVcp(PhysicalMonitor monitor, byte code)
    {
        if (!NativeMethods.GetVCPFeatureAndVCPFeatureReply(monitor.Handle, code, out var type, out var current, out var max))
            throw new DdcException($"Lecture VCP 0x{code:X2} sans réponse", Marshal.GetLastWin32Error());
        return new VcpValue(current, max, type);
    }

    public void SetVcp(PhysicalMonitor monitor, byte code, uint value)
    {
        if (!NativeMethods.SetVCPFeature(monitor.Handle, code, value))
            throw new DdcException($"Écriture VCP 0x{code:X2}={value} sans réponse", Marshal.GetLastWin32Error());
    }

    public string GetCapabilities(PhysicalMonitor monitor)
    {
        if (!NativeMethods.GetCapabilitiesStringLength(monitor.Handle, out var length) || length == 0)
            throw new DdcException("Longueur des capabilities illisible", Marshal.GetLastWin32Error());

        var buffer = new byte[length];
        if (!NativeMethods.CapabilitiesRequestAndCapabilitiesReply(monitor.Handle, buffer, length))
            throw new DdcException("Lecture des capabilities sans réponse", Marshal.GetLastWin32Error());

        return Encoding.ASCII.GetString(buffer).TrimEnd('\0');
    }

    public void Retain(PhysicalMonitor monitor)
    {
        lock (_lock) _retained.Add(monitor.Handle);
    }

    public void Release(PhysicalMonitor monitor)
    {
        lock (_lock)
        {
            if (_retained.Remove(monitor.Handle)) NativeMethods.DestroyPhysicalMonitor(monitor.Handle);
        }
    }

    public void Dispose()
    {
        lock (_lock)
        {
            DestroyAll();
            foreach (var handle in _retained) NativeMethods.DestroyPhysicalMonitor(handle);
            _retained.Clear();
        }
    }

    /// <summary>Détruit les handles de l'énumération précédente, sauf ceux protégés par <see cref="Retain"/>.</summary>
    private void DestroyAll()
    {
        foreach (var m in _current)
        {
            if (_retained.Contains(m.Handle)) continue;
            if (!NativeMethods.DestroyPhysicalMonitor(m.Handle))
                _log.Debug("DestroyPhysicalMonitor a échoué pour {Description}", m.Description);
        }
        _current = new List<PhysicalMonitor>();
    }

    /// <summary>Chemins d'interface des moniteurs actifs branchés sur une sortie GDI, dans l'ordre Windows.</summary>
    private static List<string> GetActiveMonitorDevicePaths(string gdiName)
    {
        var paths = new List<string>();
        if (string.IsNullOrEmpty(gdiName)) return paths;

        for (uint i = 0; ; i++)
        {
            var dd = new NativeMethods.DISPLAY_DEVICE { cb = Marshal.SizeOf<NativeMethods.DISPLAY_DEVICE>() };
            if (!NativeMethods.EnumDisplayDevices(gdiName, i, ref dd, NativeMethods.EDD_GET_DEVICE_INTERFACE_NAME)) break;
            if ((dd.StateFlags & NativeMethods.DISPLAY_DEVICE_ACTIVE) != 0) paths.Add(dd.DeviceID);
        }
        return paths;
    }
}
