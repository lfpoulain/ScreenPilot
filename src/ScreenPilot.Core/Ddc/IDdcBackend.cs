using ScreenPilot.Core.Monitors;

namespace ScreenPilot.Core.Ddc;

/// <summary>
/// Accès matériel DDC/CI. Appels synchrones et potentiellement lents (jusqu'à plusieurs secondes) :
/// ils ne doivent être faits que depuis le thread worker d'une <see cref="Commands.MonitorQueue"/>.
/// Les erreurs DDC lèvent <see cref="DdcException"/>.
/// </summary>
public interface IDdcBackend : IDisposable
{
    /// <summary>Énumère les écrans physiques. Détruit les handles de l'énumération précédente.</summary>
    IReadOnlyList<PhysicalMonitor> Enumerate();

    VcpValue GetVcp(PhysicalMonitor monitor, byte code);

    void SetVcp(PhysicalMonitor monitor, byte code, uint value);

    /// <summary>Chaîne capabilities MCCS brute (1 à 3 s sur un vrai écran).</summary>
    string GetCapabilities(PhysicalMonitor monitor);

    /// <summary>Protège ce handle : les énumérations suivantes ne le détruisent pas (écran détaché).</summary>
    void Retain(PhysicalMonitor monitor);

    /// <summary>Fin de protection : le handle est détruit.</summary>
    void Release(PhysicalMonitor monitor);
}

/// <param name="Handle">Handle physique dxva2, valide jusqu'à la prochaine énumération.</param>
/// <param name="DevicePath">Chemin d'interface du moniteur (EnumDisplayDevices + EDD_GET_DEVICE_INTERFACE_NAME).</param>
/// <param name="GdiDeviceName">Nom GDI de la sortie, ex. <c>\\.\DISPLAY1</c>.</param>
/// <param name="Edid">Identité lue dans l'EDID, ou null si introuvable.</param>
public sealed record PhysicalMonitor(
    nint Handle,
    string Description,
    string DevicePath,
    nint HMonitor,
    string GdiDeviceName,
    EdidInfo? Edid);

/// <param name="Current">Valeur courante brute (non masquée).</param>
/// <param name="Maximum">Valeur maximale annoncée par l'écran.</param>
/// <param name="CodeType">MC_VCP_CODE_TYPE : 0 = momentané, 1 = paramètre.</param>
public readonly record struct VcpValue(uint Current, uint Maximum, uint CodeType);
