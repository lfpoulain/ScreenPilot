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

    public int Index { get; }
    public MonitorKey Key { get; }
    public PhysicalMonitor Physical { get; }

    /// <summary>Nom affiché : nom EDID, sinon description dxva2. Le renommage utilisateur arrive à l'étape 3.</summary>
    public string Name { get; }

    public MonitorCapabilities? Capabilities { get; internal set; }
    public MonitorQueue Queue { get; }

    internal Task<MonitorStatus>? Detection;

    public override string ToString() => $"{Index} {Name} ({Key})";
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
    private IReadOnlyList<MonitorEntry> _monitors = Array.Empty<MonitorEntry>();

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
            foreach (var old in _monitors) old.Queue.Dispose();
            _monitors = Array.Empty<MonitorEntry>();

            var physicals = await Task.Run(_backend.Enumerate, ct).ConfigureAwait(false);
            var entries = await Task.WhenAll(physicals.Select((p, i) => BuildEntryAsync(p, i, ct))).ConfigureAwait(false);

            foreach (var dup in entries.GroupBy(e => e.Key).Where(g => g.Count() > 1))
                _log.Warning("Clé d'écran en double {Key} : {Count} écrans la partagent", dup.Key, dup.Count());

            _monitors = entries;
            _log.Information("{Count} écran(s) : {Monitors}", entries.Length, string.Join(", ", entries.Select(e => e.ToString())));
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
        Task.WhenAll(_monitors.Select(m => EnsureDetectedAsync(m, ct)));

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
        foreach (var m in _monitors) m.Queue.Dispose();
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

        _state.Update(key, s => s with { Status = MonitorStatus.Unknown });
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
