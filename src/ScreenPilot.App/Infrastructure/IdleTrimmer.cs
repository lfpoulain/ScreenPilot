using System.Diagnostics;
using System.Runtime;
using System.Runtime.InteropServices;
using System.Windows.Threading;

namespace ScreenPilot.App.Infrastructure;

/// <summary>
/// Objectif spec : moins de 60 Mo au repos. Quelques secondes après le retour au repos (flyout fermé,
/// démarrage terminé), on compacte le tas et on rend la plage de travail au système ; les pages
/// reviennent à la demande à la prochaine ouverture du flyout.
/// </summary>
internal sealed class IdleTrimmer
{
    private readonly DispatcherTimer _timer;

    public IdleTrimmer(TimeSpan delay)
    {
        _timer = new DispatcherTimer(DispatcherPriority.ApplicationIdle) { Interval = delay };
        _timer.Tick += (_, _) =>
        {
            _timer.Stop();
            Trim();
        };
    }

    public void Schedule()
    {
        _timer.Stop();
        _timer.Start();
    }

    public void Cancel() => _timer.Stop();

    private static void Trim()
    {
        GCSettings.LargeObjectHeapCompactionMode = GCLargeObjectHeapCompactionMode.CompactOnce;
        GC.Collect(GC.MaxGeneration, GCCollectionMode.Aggressive, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        using var process = Process.GetCurrentProcess();
        SetProcessWorkingSetSize(process.Handle, -1, -1);
    }

    [DllImport("kernel32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetProcessWorkingSetSize(IntPtr process, nint minimum, nint maximum);
}
