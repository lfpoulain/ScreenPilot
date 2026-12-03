using System.Management;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.Core.Ddc;

/// <summary>Dalle interne pilotable par WMI.</summary>
/// <param name="InstanceName">Ex. <c>DISPLAY\BOE0812\4&amp;1a2b&amp;0&amp;UID8388688_0</c>.</param>
public sealed record InternalPanel(string InstanceName, int Current);

/// <summary>Luminosité de l'écran interne d'un portable (WMI <c>WmiMonitorBrightness</c>).</summary>
public interface IInternalBrightness
{
    /// <summary>Dalles actives ; vide sur un poste fixe.</summary>
    IReadOnlyList<InternalPanel> List();

    int Get(string instanceName);

    void Set(string instanceName, int value);
}

/// <summary>
/// Ajoute l'écran interne au backend DDC : la luminosité (VCP 0x10) d'une dalle passe par WMI, à travers
/// la même file, le même cumul et le même OSD que les écrans externes. Les autres codes sont refusés.
/// </summary>
public sealed class InternalPanelBackend : IDdcBackend
{
    public const string Capabilities = "(prot(monitor)type(lcd)model(Écran interne)vcp(10))";
    public static string DefaultName => L.T("Écran interne");

    private readonly IDdcBackend _inner;
    private readonly IInternalBrightness _wmi;
    private readonly ILogger _log;
    private readonly object _lock = new();
    private Dictionary<nint, string> _panels = new();

    public InternalPanelBackend(IDdcBackend inner, IInternalBrightness wmi, ILogger log)
    {
        _inner = inner;
        _wmi = wmi;
        _log = log.ForContext<InternalPanelBackend>();
    }

    public IReadOnlyList<PhysicalMonitor> Enumerate()
    {
        var physicals = _inner.Enumerate();
        IReadOnlyList<InternalPanel> panels;
        try
        {
            panels = _wmi.List();
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            panels = Array.Empty<InternalPanel>();
            _log.Debug("Pas de luminosité WMI : {Error}", ex.Message);
        }

        var map = new Dictionary<nint, string>();
        var result = new List<PhysicalMonitor>(physicals.Count);
        foreach (var p in physicals)
        {
            var instance = p.Edid?.InstanceName is { Length: > 0 } i ? EdidReader.NormalizeInstanceName(i) : null;
            var panel = instance is null ? null : panels.FirstOrDefault(x => EdidReader.NormalizeInstanceName(x.InstanceName) == instance);
            if (panel is null)
            {
                result.Add(p);
                continue;
            }

            map[p.Handle] = panel.InstanceName;
            var edid = p.Edid! with { FriendlyName = p.Edid!.FriendlyName ?? DefaultName };
            result.Add(p with { Edid = edid });
            _log.Information("Écran interne détecté : {Instance} (luminosité {Current} via WMI)", panel.InstanceName, panel.Current);
        }

        lock (_lock) _panels = map;
        return result;
    }

    public VcpValue GetVcp(PhysicalMonitor monitor, byte code)
    {
        if (!TryPanel(monitor, out var instance)) return _inner.GetVcp(monitor, code);
        if (code != VcpCodes.Brightness) throw new DdcException($"Écran interne : seule la luminosité est réglable (0x{code:X2} refusé)");
        return new VcpValue((uint)Wmi(() => _wmi.Get(instance)), 100, 1);
    }

    public void SetVcp(PhysicalMonitor monitor, byte code, uint value)
    {
        if (!TryPanel(monitor, out var instance))
        {
            _inner.SetVcp(monitor, code, value);
            return;
        }
        if (code != VcpCodes.Brightness) throw new DdcException($"Écran interne : seule la luminosité est réglable (0x{code:X2} refusé)");
        Wmi(() =>
        {
            _wmi.Set(instance, (int)Math.Min(value, 100));
            return 0;
        });
    }

    public string GetCapabilities(PhysicalMonitor monitor) =>
        TryPanel(monitor, out _) ? Capabilities : _inner.GetCapabilities(monitor);

    public void Retain(PhysicalMonitor monitor) => _inner.Retain(monitor);

    public void Release(PhysicalMonitor monitor) => _inner.Release(monitor);

    public void Dispose() => _inner.Dispose();

    private bool TryPanel(PhysicalMonitor monitor, out string instance)
    {
        lock (_lock)
        {
            if (_panels.TryGetValue(monitor.Handle, out var i))
            {
                instance = i;
                return true;
            }
        }
        instance = "";
        return false;
    }

    /// <summary>Les erreurs WMI deviennent des erreurs DDC : la file les retente et l'UI les affiche pareil.</summary>
    private static int Wmi(Func<int> call)
    {
        try
        {
            return call();
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException or InvalidOperationException)
        {
            throw new DdcException("Luminosité WMI indisponible : " + ex.Message, 0, ex);
        }
    }
}

/// <summary>Implémentation réelle : <c>root\wmi</c>, classes WmiMonitorBrightness et WmiMonitorBrightnessMethods.</summary>
public sealed class WmiInternalBrightness : IInternalBrightness
{
    public IReadOnlyList<InternalPanel> List()
    {
        var result = new List<InternalPanel>();
        using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT InstanceName, CurrentBrightness, Active FROM WmiMonitorBrightness");
        using var collection = searcher.Get();
        foreach (var obj in collection)
        {
            using var mo = (ManagementObject)obj;
            if (mo["Active"] is false) continue;
            result.Add(new InternalPanel(mo["InstanceName"] as string ?? "", Convert.ToInt32(mo["CurrentBrightness"])));
        }
        return result;
    }

    public int Get(string instanceName) =>
        List().FirstOrDefault(p => p.InstanceName == instanceName)?.Current
        ?? throw new InvalidOperationException($"Dalle {instanceName} introuvable");

    public void Set(string instanceName, int value)
    {
        var escaped = instanceName.Replace("\\", "\\\\").Replace("'", "\\'");
        using var searcher = new ManagementObjectSearcher(@"root\wmi", $"SELECT * FROM WmiMonitorBrightnessMethods WHERE InstanceName = '{escaped}'");
        using var collection = searcher.Get();
        foreach (var obj in collection)
        {
            using var mo = (ManagementObject)obj;
            mo.InvokeMethod("WmiSetBrightness", new object[] { (uint)0, (byte)Math.Clamp(value, 0, 100) });
            return;
        }
        throw new InvalidOperationException($"Dalle {instanceName} introuvable");
    }
}
