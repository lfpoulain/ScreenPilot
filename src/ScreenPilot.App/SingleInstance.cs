namespace ScreenPilot.App;

/// <summary>
/// Instance unique par session utilisateur (mutex nommé). Un second lancement sans argument
/// demande à la première instance d'ouvrir son flyout, puis quitte.
/// Les commandes CLI, elles, passent par le named pipe (<see cref="Ipc.CliPipeServer"/>).
/// </summary>
internal sealed class SingleInstance : IDisposable
{
    private readonly Mutex _mutex;
    private readonly EventWaitHandle _showEvent;
    private readonly RegisteredWaitHandle _wait;

    private SingleInstance(Mutex mutex, EventWaitHandle showEvent)
    {
        _mutex = mutex;
        _showEvent = showEvent;
        _wait = ThreadPool.RegisterWaitForSingleObject(showEvent, (_, _) => ShowRequested?.Invoke(), null, Timeout.Infinite, executeOnlyOnce: false);
    }

    public event Action? ShowRequested;

    /// <summary>Null si une autre instance tourne déjà (elle a alors été priée d'ouvrir son flyout).</summary>
    public static SingleInstance? TryAcquire(string name)
    {
        var mutex = new Mutex(initiallyOwned: true, $@"Local\{name}.Instance", out var createdNew);
        var showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, $@"Local\{name}.Show");
        if (createdNew) return new SingleInstance(mutex, showEvent);

        showEvent.Set();
        showEvent.Dispose();
        mutex.Dispose();
        return null;
    }

    public void Dispose()
    {
        _wait.Unregister(null);
        _showEvent.Dispose();
        _mutex.ReleaseMutex();
        _mutex.Dispose();
    }
}
