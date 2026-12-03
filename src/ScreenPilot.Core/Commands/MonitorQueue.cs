using System.Diagnostics;
using ScreenPilot.Core.Ddc;
using Serilog;

namespace ScreenPilot.Core.Commands;

/// <summary>
/// File de commandes DDC d'un écran physique : un thread dédié, ordre FIFO, délais minimaux entre commandes,
/// nouvel essai avec backoff, et fusion des écritures répétées (seule la dernière valeur part).
/// C'est le seul chemin vers <see cref="IDdcBackend"/> ; aucun appel ne bloque l'appelant.
/// </summary>
public sealed class MonitorQueue : IDisposable
{
    private readonly IDdcBackend _backend;
    private readonly DdcTiming _timing;
    private readonly ILogger _log;
    private readonly object _lock = new();
    private readonly LinkedList<WorkItem> _items = new();
    private readonly Dictionary<byte, CoalescedWrite> _pendingCoalesced = new();
    private readonly Dictionary<byte, TimeSpan> _lastCoalescedWrite = new();
    private readonly Stopwatch _clock = Stopwatch.StartNew();
    private readonly Thread _thread;
    private TimeSpan _readyAt = TimeSpan.Zero;
    private bool _stopping;

    public MonitorQueue(IDdcBackend backend, PhysicalMonitor physical, string label, ILogger log, DdcTiming? timing = null)
    {
        _backend = backend;
        Physical = physical;
        Label = label;
        _timing = timing ?? DdcTiming.Default;
        _log = log.ForContext<MonitorQueue>();
        _thread = new Thread(Run) { IsBackground = true, Name = $"DDC {label}" };
        _thread.Start();
    }

    public PhysicalMonitor Physical { get; }

    public string Label { get; }

    public Task<VcpValue> GetVcpAsync(byte code, CancellationToken ct = default) =>
        Enqueue(new Operation<VcpValue>($"get 0x{code:X2}", isSet: false, () => _backend.GetVcp(Physical, code), ct));

    public Task SetVcpAsync(byte code, uint value, CancellationToken ct = default) =>
        Enqueue(new Operation<bool>($"set 0x{code:X2}={value}", isSet: true, () =>
        {
            _backend.SetVcp(Physical, code, value);
            return true;
        }, ct));

    public Task<string> GetCapabilitiesAsync(CancellationToken ct = default) =>
        Enqueue(new Operation<string>("caps", isSet: false, () => _backend.GetCapabilities(Physical), ct));

    /// <summary>
    /// Écriture fusionnée (slider, molette) : si une écriture du même code attend encore, sa valeur est remplacée.
    /// Au maximum une écriture par <see cref="DdcTiming.CoalesceInterval"/> et par code.
    /// La tâche se termine quand la valeur (ou une plus récente) a été écrite.
    /// </summary>
    public Task SetCoalesced(byte code, uint value)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            if (_pendingCoalesced.TryGetValue(code, out var existing))
            {
                existing.Value = value;
                return existing.Completion;
            }

            var item = new CoalescedWrite(this, code, value);
            _pendingCoalesced[code] = item;
            _items.AddLast(item);
            Monitor.PulseAll(_lock);
            return item.Completion;
        }
    }

    /// <summary>Arrête le thread après la commande en cours ; les commandes en attente échouent.</summary>
    public void Dispose()
    {
        List<WorkItem> abandoned;
        lock (_lock)
        {
            if (_stopping) return;
            _stopping = true;
            abandoned = _items.ToList();
            _items.Clear();
            _pendingCoalesced.Clear();
            Monitor.PulseAll(_lock);
        }

        foreach (var item in abandoned) item.Fail(new ObjectDisposedException(nameof(MonitorQueue)));
        if (Thread.CurrentThread != _thread) _thread.Join(TimeSpan.FromSeconds(5));
    }

    private Task<T> Enqueue<T>(Operation<T> op)
    {
        lock (_lock)
        {
            ObjectDisposedException.ThrowIf(_stopping, this);
            _items.AddLast(op);
            Monitor.PulseAll(_lock);
        }
        return op.Task;
    }

    private void Run()
    {
        while (true)
        {
            WorkItem item;
            lock (_lock)
            {
                while (_items.Count == 0 && !_stopping) Monitor.Wait(_lock);
                if (_stopping) return;
                item = _items.First!.Value;
                _items.RemoveFirst();
            }

            if (item.IsCancelled)
            {
                item.Cancel();
                continue;
            }

            if (item is CoalescedWrite cw)
            {
                if (_lastCoalescedWrite.TryGetValue(cw.Code, out var last)) WaitUntil(last + _timing.CoalesceInterval);
                WaitUntil(_readyAt);
                lock (_lock)
                {
                    // À partir d'ici la valeur est figée : un nouvel appel crée une nouvelle écriture.
                    _pendingCoalesced.Remove(cw.Code);
                    cw.Freeze();
                }
                _lastCoalescedWrite[cw.Code] = _clock.Elapsed;
            }
            else
            {
                WaitUntil(_readyAt);
            }

            Execute(item);
        }
    }

    private void Execute(WorkItem item)
    {
        var sw = Stopwatch.StartNew();
        Exception? lastError = null;
        var attempts = 0;

        for (var attempt = 0; attempt <= _timing.RetryBackoff.Count; attempt++)
        {
            if (attempt > 0)
            {
                Thread.Sleep(_timing.RetryBackoff[attempt - 1]);
                if (IsStopping()) break;
            }
            attempts++;

            try
            {
                var result = item.Execute();
                _readyAt = _clock.Elapsed + (item.IsSet ? _timing.AfterSet : _timing.MinGap);
                _log.Debug("DDC {Monitor} {Operation} -> {Result} en {Ms} ms ({Attempts} essai(s))",
                    Label, item.Description, result, sw.ElapsedMilliseconds, attempts);
                item.Succeed(result);
                return;
            }
            catch (DdcException ex)
            {
                lastError = ex;
                _readyAt = _clock.Elapsed + (item.IsSet ? _timing.AfterSet : _timing.MinGap);
            }
            catch (Exception ex)
            {
                // Erreur inattendue (bug, handle détruit) : pas de nouvel essai.
                lastError = ex;
                break;
            }
        }

        _log.Debug("DDC {Monitor} {Operation} ÉCHEC en {Ms} ms ({Attempts} essai(s)) : {Error}",
            Label, item.Description, sw.ElapsedMilliseconds, attempts, lastError?.Message);
        item.Fail(lastError ?? new DdcException("Commande abandonnée"));
    }

    private bool IsStopping()
    {
        lock (_lock) return _stopping;
    }

    private void WaitUntil(TimeSpan deadline)
    {
        var delay = deadline - _clock.Elapsed;
        if (delay > TimeSpan.Zero) Thread.Sleep(delay);
    }

    private abstract class WorkItem
    {
        public abstract string Description { get; }
        public abstract bool IsSet { get; }
        public virtual bool IsCancelled => false;
        public abstract object? Execute();
        public abstract void Succeed(object? result);
        public abstract void Fail(Exception error);
        public virtual void Cancel() { }
    }

    private sealed class Operation<T> : WorkItem
    {
        private readonly Func<T> _action;
        private readonly CancellationToken _ct;
        private readonly TaskCompletionSource<T> _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public Operation(string description, bool isSet, Func<T> action, CancellationToken ct)
        {
            Description = description;
            IsSet = isSet;
            _action = action;
            _ct = ct;
        }

        public Task<T> Task => _tcs.Task;
        public override string Description { get; }
        public override bool IsSet { get; }
        public override bool IsCancelled => _ct.IsCancellationRequested;
        public override object? Execute() => _action();
        public override void Succeed(object? result) => _tcs.TrySetResult((T)result!);
        public override void Fail(Exception error) => _tcs.TrySetException(error);
        public override void Cancel() => _tcs.TrySetCanceled(_ct);
    }

    private sealed class CoalescedWrite : WorkItem
    {
        private readonly MonitorQueue _queue;
        private readonly TaskCompletionSource _tcs = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private uint _frozenValue;

        public CoalescedWrite(MonitorQueue queue, byte code, uint value)
        {
            _queue = queue;
            Code = code;
            Value = value;
        }

        public byte Code { get; }

        /// <summary>Modifiable sous le verrou de la file tant que l'écriture n'est pas partie.</summary>
        public uint Value { get; set; }

        public Task Completion => _tcs.Task;
        public override string Description => $"set 0x{Code:X2}={_frozenValue} (fusionné)";
        public override bool IsSet => true;

        public void Freeze() => _frozenValue = Value;

        public override object? Execute()
        {
            _queue._backend.SetVcp(_queue.Physical, Code, _frozenValue);
            return _frozenValue;
        }

        public override void Succeed(object? result) => _tcs.TrySetResult();
        public override void Fail(Exception error) => _tcs.TrySetException(error);
    }
}
