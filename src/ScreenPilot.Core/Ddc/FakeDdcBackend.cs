using System.Diagnostics;
using ScreenPilot.Core.Monitors;

namespace ScreenPilot.Core.Ddc;

/// <summary>Écran simulé pour <see cref="FakeDdcBackend"/>.</summary>
public sealed class FakeMonitor
{
    public required string Description { get; init; }
    public EdidInfo? Edid { get; init; }
    public string Capabilities { get; set; } = "";
    public Dictionary<byte, (uint Current, uint Maximum)> Values { get; } = new();

    /// <summary>Latence de chaque commande.</summary>
    public TimeSpan Latency { get; set; } = TimeSpan.FromMilliseconds(20);

    /// <summary>Latence de la lecture des capabilities.</summary>
    public TimeSpan CapabilitiesLatency { get; set; } = TimeSpan.FromMilliseconds(200);

    /// <summary>Faux = écran qui ne parle pas DDC (DisplayLink, TV…).</summary>
    public bool DdcSupported { get; set; } = true;

    /// <summary>Nombre de commandes à faire échouer avant de répondre normalement.</summary>
    public int FailNextCalls { get; set; }

    /// <summary>
    /// Après un changement de source, l'écran disparaît de l'énumération ; il réapparaît quand on le ramène
    /// sur <see cref="HomeInput"/> (la source de ce PC).
    /// </summary>
    public bool DisappearOnInputChange { get; set; }

    /// <summary>Source de ce PC ; null = la source courante au premier changement.</summary>
    public byte? HomeInput { get; set; }

    /// <summary>Faux = l'écran n'écoute plus le DDC une fois sur une autre source (« retour impossible depuis ce PC »).</summary>
    public bool RespondsWhileAway { get; set; } = true;

    public bool Present { get; set; } = true;
}

public sealed record FakeCall(TimeSpan At, string Monitor, string Operation, byte? Code, uint? Value, bool Succeeded);

/// <summary>
/// Backend simulé : latence, échecs, codes non standard, disparition après changement de source.
/// Utilisé par les tests et par l'option <c>--fake-monitors</c>.
/// </summary>
public sealed class FakeDdcBackend : IDdcBackend
{
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly object _lock = new();
    private readonly List<FakeCall> _calls = new();
    private readonly Dictionary<nint, FakeMonitor> _handles = new();
    private readonly HashSet<nint> _retained = new();
    private nint _nextHandle = 1;

    public List<FakeMonitor> Monitors { get; } = new();

    public int EnumerateCount { get; private set; }

    public IReadOnlyList<FakeCall> Calls
    {
        get { lock (_lock) return _calls.ToList(); }
    }

    public IReadOnlyList<PhysicalMonitor> Enumerate()
    {
        lock (_lock)
        {
            EnumerateCount++;
            foreach (var h in _handles.Keys.Where(h => !_retained.Contains(h)).ToList()) _handles.Remove(h);
            var result = new List<PhysicalMonitor>();
            for (var i = 0; i < Monitors.Count; i++)
            {
                var m = Monitors[i];
                if (!m.Present) continue;
                var handle = _nextHandle++;
                _handles[handle] = m;
                var path = m.Edid is null
                    ? $@"\\?\DISPLAY#FAKE{i}#0&0&0&UID{i}#{{fake}}"
                    : $@"\\?\{EdidReader.NormalizeInstanceName(m.Edid.InstanceName).Replace('\\', '#')}#{{fake}}";
                result.Add(new PhysicalMonitor(handle, m.Description, path, i + 1000, $@"\\.\DISPLAY{i + 1}", m.Edid));
            }
            return result;
        }
    }

    public VcpValue GetVcp(PhysicalMonitor monitor, byte code)
    {
        var m = Begin(monitor, out var label);
        Thread.Sleep(m.Latency);
        lock (_lock)
        {
            var ok = TryConsumeFailure(m) && m.Values.TryGetValue(code, out _);
            Record(label, "get", code, null, ok);
            if (!ok) throw new DdcException($"[fake] Lecture VCP 0x{code:X2} sans réponse");
            var (current, max) = m.Values[code];
            return new VcpValue(current, max, 1);
        }
    }

    public void SetVcp(PhysicalMonitor monitor, byte code, uint value)
    {
        var m = Begin(monitor, out var label);
        Thread.Sleep(m.Latency);
        lock (_lock)
        {
            var ok = TryConsumeFailure(m) && m.Values.ContainsKey(code);
            Record(label, "set", code, value, ok);
            if (!ok) throw new DdcException($"[fake] Écriture VCP 0x{code:X2}={value} sans réponse");
            var max = m.Values[code].Maximum;
            if (code == VcpCodes.InputSource) m.HomeInput ??= (byte)m.Values[code].Current;
            m.Values[code] = (value, max);
            if (code == VcpCodes.InputSource && m.DisappearOnInputChange) m.Present = value == m.HomeInput;
        }
    }

    public string GetCapabilities(PhysicalMonitor monitor)
    {
        var m = Begin(monitor, out var label);
        Thread.Sleep(m.CapabilitiesLatency);
        lock (_lock)
        {
            var ok = TryConsumeFailure(m) && m.Capabilities.Length > 0;
            Record(label, "caps", null, null, ok);
            if (!ok) throw new DdcException("[fake] Capabilities sans réponse");
            return m.Capabilities;
        }
    }

    public void Dispose()
    {
    }

    private FakeMonitor Begin(PhysicalMonitor monitor, out string label)
    {
        lock (_lock)
        {
            if (!_handles.TryGetValue(monitor.Handle, out var m))
                throw new DdcException("[fake] Handle invalide", 6);
            label = m.Description;
            return m;
        }
    }

    public void Retain(PhysicalMonitor monitor)
    {
        lock (_lock) _retained.Add(monitor.Handle);
    }

    public void Release(PhysicalMonitor monitor)
    {
        lock (_lock)
        {
            if (_retained.Remove(monitor.Handle)) _handles.Remove(monitor.Handle);
        }
    }

    private static bool TryConsumeFailure(FakeMonitor m)
    {
        if (!m.DdcSupported) return false;
        if (!m.Present && !m.RespondsWhileAway) return false;
        if (m.FailNextCalls <= 0) return true;
        m.FailNextCalls--;
        return false;
    }

    private void Record(string label, string op, byte? code, uint? value, bool ok) =>
        _calls.Add(new FakeCall(_clock.Elapsed, label, op, code, value, ok));

    /// <summary>Trois écrans types : un ProArt PA27A, un LG à codes non standard, un écran DisplayLink sans DDC.</summary>
    public static FakeDdcBackend CreateDefault()
    {
        var backend = new FakeDdcBackend();

        var proart = new FakeMonitor
        {
            Description = "ProArt PA27A (simulé)",
            Edid = new EdidInfo("AUS", "27A1", "FAKE000001", "PA27A", @"DISPLAY\AUS27A1\5&fake&0&UID4352_0"),
            Capabilities = "(prot(monitor)type(lcd)model(PA27A)cmds(01 02 03 07 0C E3 F3)vcp(02 04 05 08 10 12 14(05 06 08 0B) 16 18 1A 60(0F 10 11 12 13) 62 6C 6E 70 8D(01 02) AC AE B6 C6 C8 C9 D6(01 04) DF)mccs_ver(2.2))",
            Latency = TimeSpan.FromMilliseconds(30),
            CapabilitiesLatency = TimeSpan.FromMilliseconds(400),
        };
        proart.Values[VcpCodes.Brightness] = (50, 100);
        proart.Values[VcpCodes.Contrast] = (50, 100);
        proart.Values[VcpCodes.InputSource] = (0x0F, 0x13);
        proart.Values[VcpCodes.Volume] = (30, 100);
        proart.Values[VcpCodes.PowerMode] = (1, 5);
        backend.Monitors.Add(proart);

        var lg = new FakeMonitor
        {
            Description = "LG 27UL850 (simulé)",
            Edid = new EdidInfo("GSM", "5B7F", "0", "LG HDR 4K", @"DISPLAY\GSM5B7F\5&fake&0&UID4357_0"),
            Capabilities = "(prot(monitor)type(LCD)model(27UL850)cmds(01 02 03 0C E3 F3)vcp(02 04 05 08 10 12 14(05 08 0B) 16 18 1A 52 60(11 12 0F 10) AC AE B2 B6 C0 C6 C8 C9 D6(01 04) DF 62 8D F4 F5(00 01 02) F6(00 01 02) 4D 4E 4F 15(01 07 08 09 10 11 13 14 28 29 32 48) F7(00 01 02 03) F8(00 01) F9 E4 E5 E6 E7 E8 E9 EA EB EF FD(00 01) FE(00 01 02) FF)mccs_ver(2.1)mswhql(1))",
            DisappearOnInputChange = true,
        };
        lg.Values[VcpCodes.Brightness] = (80, 100);
        lg.Values[VcpCodes.Contrast] = (70, 100);
        lg.Values[VcpCodes.InputSource] = (0xD0, 0xFF); // code constructeur, absent de la liste annoncée
        backend.Monitors.Add(lg);

        backend.Monitors.Add(new FakeMonitor
        {
            Description = "Dell via DisplayLink (simulé)",
            Edid = new EdidInfo("DEL", "A0A4", "ABC123", "DELL P2419H", @"DISPLAY\DELA0A4\5&fake&0&UID8192_0"),
            DdcSupported = false,
            Latency = TimeSpan.FromMilliseconds(5),
            CapabilitiesLatency = TimeSpan.FromMilliseconds(5),
        });

        return backend;
    }
}
