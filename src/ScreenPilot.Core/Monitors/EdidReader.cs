using System.Management;
using Serilog;

namespace ScreenPilot.Core.Monitors;

/// <summary>Identité d'un écran lue dans l'EDID via WMI (<c>root\wmi:WmiMonitorID</c>).</summary>
/// <param name="InstanceName">Ex. <c>DISPLAY\AUS27A1\5&amp;1a2b3c&amp;0&amp;UID4352_0</c>.</param>
public sealed record EdidInfo(
    string Manufacturer,
    string ProductCode,
    string Serial,
    string? FriendlyName,
    string InstanceName);

public static class EdidReader
{
    public static IReadOnlyList<EdidInfo> ReadAll(ILogger log)
    {
        var result = new List<EdidInfo>();
        try
        {
            using var searcher = new ManagementObjectSearcher(@"root\wmi", "SELECT * FROM WmiMonitorID");
            using var collection = searcher.Get();
            foreach (var obj in collection)
            {
                using var mo = (ManagementObject)obj;
                var info = new EdidInfo(
                    Decode(mo["ManufacturerName"] as ushort[]),
                    Decode(mo["ProductCodeID"] as ushort[]),
                    Decode(mo["SerialNumberID"] as ushort[]),
                    NullIfEmpty(Decode(mo["UserFriendlyName"] as ushort[])),
                    mo["InstanceName"] as string ?? "");
                log.Debug("EDID WMI : {Edid}", info);
                result.Add(info);
            }
        }
        catch (Exception ex) when (ex is ManagementException or UnauthorizedAccessException or System.Runtime.InteropServices.COMException)
        {
            log.Warning(ex, "Lecture EDID via WMI impossible, repli sur les capabilities");
        }
        return result;
    }

    /// <summary>Associe un chemin d'interface (<see cref="Ddc.PhysicalMonitor.DevicePath"/>) à son EDID.</summary>
    public static EdidInfo? Match(IReadOnlyList<EdidInfo> all, string devicePath)
    {
        var normalized = NormalizeDevicePath(devicePath);
        if (normalized is null) return null;
        return all.FirstOrDefault(e => NormalizeInstanceName(e.InstanceName) == normalized);
    }

    /// <summary><c>\\?\DISPLAY#AUS27A1#5&amp;1a&amp;0&amp;UID4352#{guid}</c> → <c>DISPLAY\AUS27A1\5&amp;1A&amp;0&amp;UID4352</c>.</summary>
    public static string? NormalizeDevicePath(string? devicePath)
    {
        if (string.IsNullOrWhiteSpace(devicePath)) return null;
        var p = devicePath.StartsWith(@"\\?\", StringComparison.Ordinal) ? devicePath[4..] : devicePath;
        var parts = p.Split('#');
        if (parts.Length < 3) return null;
        return $@"{parts[0]}\{parts[1]}\{parts[2]}".ToUpperInvariant();
    }

    /// <summary><c>DISPLAY\AUS27A1\5&amp;1a&amp;0&amp;UID4352_0</c> → <c>DISPLAY\AUS27A1\5&amp;1A&amp;0&amp;UID4352</c>.</summary>
    public static string NormalizeInstanceName(string instanceName)
    {
        var s = instanceName;
        var underscore = s.LastIndexOf('_');
        if (underscore > 0 && int.TryParse(s.AsSpan(underscore + 1), out _)) s = s[..underscore];
        return s.ToUpperInvariant();
    }

    public static string Decode(ushort[]? data) =>
        data is null ? "" : new string(data.TakeWhile(c => c != 0).Select(c => (char)c).ToArray()).Trim();

    private static string? NullIfEmpty(string s) => s.Length == 0 ? null : s;
}
