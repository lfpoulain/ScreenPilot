using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Ddc;
using Serilog;

namespace ScreenPilot.Core.Monitors;

/// <summary>Un écran connu à l'issue d'une énumération.</summary>
public sealed class MonitorEntry
{
    internal MonitorEntry(int index, MonitorKey key, PhysicalMonitor physical, string name, MonitorCapabilities? capabilities, MonitorQueue queue)
    {
        Index = index;
        Key = key;
        Physical = physical;
        Name = name;
        Capabilities = capabilities;
        Queue = queue;
    }

    public int Index { get; internal set; }
    public MonitorKey Key { get; }
    public PhysicalMonitor Physical { get; }

    /// <summary>Nom affiché : nom EDID, sinon description dxva2. Le nom choisi par l'utilisateur passe par <see cref="Config.DisplayNames"/>.</summary>
    public string Name { get; }

    public MonitorCapabilities? Capabilities { get; internal set; }
    public MonitorQueue Queue { get; }

    internal Task<MonitorStatus>? Detection;

    /// <summary>
    /// Écran disparu de l'énumération juste après un changement de source fait d'ici (perte du hotplug) :
    /// son handle et sa file sont gardés pour pouvoir le ramener tant qu'il répond encore.
    /// </summary>
    public bool IsDetached { get; internal set; }

    /// <summary>Source sur laquelle ramener un écran détaché (celle de ce PC avant le changement).</summary>
    public byte? ReturnInput { get; internal set; }

    /// <summary>Le retour a échoué : l'écran n'écoute plus le DDC sur l'entrée qu'il a quittée.</summary>
    public bool ReturnFailed { get; internal set; }

    public override string ToString() => $"{Index} {Name} ({Key}){(IsDetached ? " [détaché]" : "")}";
}

/// <summary>
/// Énumère les écrans, leur attribue une <see cref="MonitorKey"/> stable, charge leurs capabilities
/// (cache puis écran) et crée une <see cref="MonitorQueue"/> par écran.
/// </summary>
public sealed class MonitorRegistry : IDisposable
{
    private readonly IDdcBackend _backend;
    private readonly CapabilitiesCache _cache;
    private readonly StateStore _state;
    private readonly ILogger _log;
    private readonly DdcTiming? _timing;
    private readonly SemaphoreSlim _refreshLock = new(1, 1);
    private readonly object _switchLock = new();
    private readonly Dictionary<MonitorKey, (DateTime At, byte? Previous)> _recentSwitches = new();
    private IReadOnlyList<MonitorEntry> _monitors = Array.Empty<MonitorEntry>();

    /// <summary>Un écran qui disparaît moins de ce délai après un changement de source est gardé détaché.</summary>
    public TimeSpan DetachWindow { get; set; } = TimeSpan.FromSeconds(90);

    public MonitorRegistry(IDdcBackend backend, CapabilitiesCache cache, StateStore state, ILogger log, DdcTiming? timing = null)
    {
        _backend = backend;
        _cache = cache;
        _state = state;
        _log = log.ForContext<MonitorRegistry>();
        _timing = timing;
    }

    public IReadOnlyList<MonitorEntry> Monitors => _monitors;

    public async Task RefreshAsync(CancellationToken ct = default)
    {
        await _refreshLock.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Candidats au détachement : écrans déjà détachés, ou dont on vient de changer la source.
            // Leur handle est protégé avant que l'énumération ne détruise les autres.
            var keep = _monitors.Where(m => m.IsDetached || RecentlySwitched(m.Key, out _)).ToList();
            foreach (var m in keep) _backend.Retain(m.Physical);
            foreach (var old in _monitors.Except(keep)) old.Queue.Dispose();
            _monitors = Array.Empty<MonitorEntry>();

            var physicals = await Task.Run(_backend.Enumerate, ct).ConfigureAwait(false);
            var entries = (await Task.WhenAll(physicals.Select((p, i) => BuildEntryAsync(p, i, ct))).ConfigureAwait(false)).ToList();

            foreach (var dup in entries.GroupBy(e => e.Key).Where(g => g.Count() > 1))
                _log.Warning("Clé d'écran en double {Key} : {Count} écrans la partagent", dup.Key, dup.Count());

            foreach (var old in keep)
            {
                if (entries.Any(e => e.Key == old.Key))
                {
                    // Toujours là (ou revenu) : l'ancien handle ne sert plus.
                    old.Queue.Dispose();
                    _backend.Release(old.Physical);
                    continue;
                }

                if (!old.IsDetached)
                {
                    RecentlySwitched(old.Key, out var previous);
                    old.IsDetached = true;
                    old.ReturnInput = previous;
                    old.ReturnFailed = false;
                    _log.Information("{Monitor} a disparu après un changement de source : gardé détaché (retour vers 0x{Input:X2})", old.Name, previous);
                }
                old.Index = entries.Count;
                entries.Add(old);
                _state.Update(old.Key, s => s with { Status = MonitorStatus.OnOtherSource });
            }

            _monitors = entries;
            _log.Information("{Count} écran(s) : {Monitors}", entries.Count, string.Join(", ", entries.Select(e => e.ToString())));
        }
        finally
        {
            _refreshLock.Release();
        }
    }

    /// <summary>
    /// Trouve un écran par index (« 0 »), clé (« AUS-27A1-… »), nom choisi par l'utilisateur, puis nom EDID ou modèle,
    /// sans tenir compte de la casse. Renvoie null si rien ne correspond ou si un nom désigne plusieurs écrans.
    /// </summary>
    public MonitorEntry? Resolve(string query, Func<MonitorEntry, string?>? customName = null)
    {
        var q = query.Trim();
        var monitors = _monitors;

        if (int.TryParse(q, out var index))
            return index >= 0 && index < monitors.Count ? monitors[index] : null;

        var byKey = monitors.FirstOrDefault(m => string.Equals(m.Key.ToString(), q, StringComparison.OrdinalIgnoreCase));
        if (byKey is not null) return byKey;

        if (customName is not null)
        {
            var byCustom = monitors.Where(m => string.Equals(customName(m), q, StringComparison.OrdinalIgnoreCase)).ToList();
            if (byCustom.Count == 1) return byCustom[0];
            if (byCustom.Count > 1) return null;
        }

        var byName = monitors.Where(m =>
                string.Equals(m.Name, q, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Physical.Edid?.FriendlyName, q, StringComparison.OrdinalIgnoreCase)
                || string.Equals(m.Capabilities?.Model, q, StringComparison.OrdinalIgnoreCase))
            .ToList();
        return byName.Count == 1 ? byName[0] : null;
    }

    /// <summary>
    /// Détermine si l'écran parle DDC, une seule fois par énumération : capabilities en cache = oui sans
    /// aucun échange ; sinon lecture des capabilities, puis à défaut une lecture de luminosité.
    /// Fait à la demande pour qu'un écran muet (1 à 2 s d'essais) ne ralentisse pas les commandes des autres.
    /// </summary>
    public Task<MonitorStatus> EnsureDetectedAsync(MonitorEntry entry, CancellationToken ct = default)
    {
        var existing = Volatile.Read(ref entry.Detection);
        if (existing is not null) return existing;

        var task = DetectAsync(entry, ct);
        return Interlocked.CompareExchange(ref entry.Detection, task, null) ?? task;
    }

    public Task EnsureAllDetectedAsync(CancellationToken ct = default) =>
        Task.WhenAll(_monitors.Where(m => !m.IsDetached).Select(m => EnsureDetectedAsync(m, ct)));

    public MonitorEntry? FindByKey(MonitorKey key) => _monitors.FirstOrDefault(m => m.Key == key);

    /// <summary>Appelé après chaque changement de source réussi (voir <see cref="DetachWindow"/>).</summary>
    public void NoteInputSwitch(MonitorEntry entry, byte? previous)
    {
        lock (_switchLock)
        {
            // Plusieurs bascules successives : on garde la source d'origine (celle de ce PC).
            var origin = _recentSwitches.TryGetValue(entry.Key, out var existing) && DateTime.UtcNow - existing.At < DetachWindow
                ? existing.Previous ?? previous
                : previous;
            _recentSwitches[entry.Key] = (DateTime.UtcNow, origin);
        }
    }

    internal void NoteReturnResult(MonitorEntry entry, bool succeeded)
    {
        if (!entry.IsDetached) return;
        entry.ReturnFailed = !succeeded;
        _state.Update(entry.Key, s => s with { Status = MonitorStatus.OnOtherSource });
    }

    private bool RecentlySwitched(MonitorKey key, out byte? previous)
    {
        lock (_switchLock)
        {
            if (_recentSwitches.TryGetValue(key, out var s) && DateTime.UtcNow - s.At < DetachWindow)
            {
                previous = s.Previous;
                return true;
            }
            previous = null;
            return false;
        }
    }

    /// <summary>Chaîne capabilities brute, depuis le cache sauf si <paramref name="refresh"/>.</summary>
    public async Task<MonitorCapabilities> ReadCapabilitiesAsync(MonitorEntry entry, bool refresh, CancellationToken ct = default)
    {
        if (!refresh && entry.Capabilities is { } cached) return cached;

        var raw = await entry.Queue.GetCapabilitiesAsync(ct).ConfigureAwait(false);
        var caps = CapabilitiesParser.Parse(raw);
        entry.Capabilities = caps;
        _cache.Save(entry.Key, raw);
        return caps;
    }

    public void Dispose()
    {
        foreach (var m in _monitors)
        {
            m.Queue.Dispose();
            if (m.IsDetached) _backend.Release(m.Physical);
        }
        _monitors = Array.Empty<MonitorEntry>();
    }

    private async Task<MonitorEntry> BuildEntryAsync(PhysicalMonitor physical, int index, CancellationToken ct)
    {
        var name = physical.Edid?.FriendlyName is { Length: > 0 } friendly
            ? friendly
            : string.IsNullOrWhiteSpace(physical.Description) ? $"Écran {index}" : physical.Description;

        var queue = new MonitorQueue(_backend, physical, name, _log, _timing);
        MonitorKey? edidKey = physical.Edid is null ? null : MonitorKey.FromEdid(physical.Edid);
        var caps = edidKey is { } k ? _cache.TryLoad(k) : null;

        if (edidKey is null)
        {
            // Sans EDID, la clé de repli a besoin du modèle annoncé dans les capabilities.
            try
            {
                var raw = await queue.GetCapabilitiesAsync(ct).ConfigureAwait(false);
                caps = CapabilitiesParser.Parse(raw);
            }
            catch (DdcException ex)
            {
                _log.Information("Capabilities illisibles pour {Monitor} : {Error}", name, ex.Message);
            }
        }

        var key = edidKey ?? MonitorKey.Fallback(caps?.Model ?? name, index);
        if (edidKey is null)
        {
            _log.Warning("Pas d'EDID pour {Monitor}, clé de repli {Key}", name, key);
            if (caps is not null) _cache.Save(key, caps.Raw);
        }

        // La source a pu changer sans nous pendant que l'écran était ailleurs (Mac débranché, retour
        // automatique de l'écran) : on l'oublie, elle sera relue au besoin.
        _state.Update(key, s => s with { Status = MonitorStatus.Unknown, Input = null, InputRaw = null });
        return new MonitorEntry(index, key, physical, name, caps, queue);
    }

    private async Task<MonitorStatus> DetectAsync(MonitorEntry entry, CancellationToken ct)
    {
        var status = MonitorStatus.Ok;
        if (entry.Capabilities is null)
        {
            try
            {
                await ReadCapabilitiesAsync(entry, refresh: true, ct).ConfigureAwait(false);
            }
            catch (DdcException ex)
            {
                _log.Information("Capabilities illisibles pour {Monitor} : {Error}", entry.Name, ex.Message);
                status = await ProbeAsync(entry.Queue, ct).ConfigureAwait(false);
            }
        }

        _state.Update(entry.Key, s => s with { Status = status });
        return status;
    }

    /// <summary>Écran sans capabilities : une lecture de luminosité dit s'il parle quand même DDC.</summary>
    private static async Task<MonitorStatus> ProbeAsync(MonitorQueue queue, CancellationToken ct)
    {
        try
        {
            await queue.GetVcpAsync(VcpCodes.Brightness, ct).ConfigureAwait(false);
            return MonitorStatus.Ok;
        }
        catch (DdcException)
        {
            return MonitorStatus.NoDdc;
        }
    }
}
