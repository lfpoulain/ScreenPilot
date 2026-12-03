using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Ddc;
using Serilog;

namespace ScreenPilot.Core.Tests;

public class MonitorQueueTests
{
    private static readonly ILogger Log = new LoggerConfiguration().CreateLogger();
    private static readonly TimeSpan Tolerance = TimeSpan.FromMilliseconds(8);

    private static (FakeDdcBackend Backend, FakeMonitor Monitor, MonitorQueue Queue) Create(TimeSpan? latency = null)
    {
        var backend = new FakeDdcBackend();
        var monitor = new FakeMonitor
        {
            Description = "Test",
            Latency = latency ?? TimeSpan.Zero,
            CapabilitiesLatency = TimeSpan.Zero,
            Capabilities = "(vcp(10 60(0F 11)))",
        };
        monitor.Values[VcpCodes.Brightness] = (50, 100);
        monitor.Values[VcpCodes.InputSource] = (0x0F, 0x13);
        backend.Monitors.Add(monitor);
        var physical = backend.Enumerate().Single();
        return (backend, monitor, new MonitorQueue(backend, physical, "Test", Log));
    }

    [Fact]
    public async Task Commands_run_in_fifo_order()
    {
        var (backend, _, queue) = Create();
        using (queue)
        {
            var tasks = new List<Task>
            {
                queue.SetVcpAsync(VcpCodes.Brightness, 10),
                queue.GetVcpAsync(VcpCodes.InputSource),
                queue.SetVcpAsync(VcpCodes.Brightness, 20),
                queue.GetVcpAsync(VcpCodes.Brightness),
            };
            await Task.WhenAll(tasks);
        }

        var ops = backend.Calls.Select(c => $"{c.Operation} {c.Code:X2} {c.Value}").ToArray();
        Assert.Equal(new[] { "set 10 10", "get 60 ", "set 10 20", "get 10 " }, ops);
    }

    [Fact]
    public async Task Respects_minimum_gaps_between_commands()
    {
        var (backend, _, queue) = Create();
        using (queue)
        {
            await Task.WhenAll(
                queue.GetVcpAsync(VcpCodes.Brightness),
                queue.GetVcpAsync(VcpCodes.Brightness),
                queue.SetVcpAsync(VcpCodes.Brightness, 30),
                queue.GetVcpAsync(VcpCodes.Brightness));
        }

        var calls = backend.Calls;
        Assert.True(calls[1].At - calls[0].At >= TimeSpan.FromMilliseconds(50) - Tolerance, "50 ms après une lecture");
        Assert.True(calls[2].At - calls[1].At >= TimeSpan.FromMilliseconds(50) - Tolerance, "50 ms après une lecture");
        Assert.True(calls[3].At - calls[2].At >= TimeSpan.FromMilliseconds(100) - Tolerance, "100 ms après une écriture");
    }

    [Fact]
    public async Task Retries_then_succeeds()
    {
        var (backend, monitor, queue) = Create();
        monitor.FailNextCalls = 2;
        using (queue)
        {
            var value = await queue.GetVcpAsync(VcpCodes.Brightness);
            Assert.Equal(50u, value.Current);
        }

        var calls = backend.Calls;
        Assert.Equal(3, calls.Count);
        Assert.Equal(new[] { false, false, true }, calls.Select(c => c.Succeeded));
        Assert.True(calls[1].At - calls[0].At >= TimeSpan.FromMilliseconds(100) - Tolerance);
        Assert.True(calls[2].At - calls[1].At >= TimeSpan.FromMilliseconds(200) - Tolerance);
    }

    [Fact]
    public async Task Gives_up_after_three_retries()
    {
        var (backend, monitor, queue) = Create();
        monitor.DdcSupported = false;
        using (queue)
        {
            await Assert.ThrowsAsync<DdcException>(() => queue.GetVcpAsync(VcpCodes.Brightness));
        }

        Assert.Equal(4, backend.Calls.Count);
    }

    [Fact]
    public async Task Coalesced_writes_keep_only_the_latest_value()
    {
        var (backend, monitor, queue) = Create(TimeSpan.FromMilliseconds(10));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        using (queue)
        {
            Task last = Task.CompletedTask;
            for (uint v = 1; v <= 60; v++)
            {
                last = queue.SetCoalesced(VcpCodes.Brightness, v);
                await Task.Delay(2); // 2 ms demandés, souvent 15 ms réels : la borne dépend du temps écoulé
            }
            await last;
        }

        // Au plus une écriture par tranche de 100 ms, plus la première et la dernière : bien moins que les 60 valeurs.
        var writes = backend.Calls.Where(c => c.Operation == "set").ToList();
        Assert.InRange(writes.Count, 1, (int)(clock.ElapsedMilliseconds / 100) + 2);
        Assert.True(writes.Count < 30, $"{writes.Count} écritures pour 60 valeurs : la fusion ne fonctionne pas");
        Assert.Equal(60u, writes[^1].Value);
        Assert.Equal(60u, monitor.Values[VcpCodes.Brightness].Current);
        for (var i = 1; i < writes.Count; i++)
            Assert.True(writes[i].At - writes[i - 1].At >= TimeSpan.FromMilliseconds(100) - Tolerance, "10 écritures/s max");
    }

    [Fact]
    public async Task Cancelled_command_is_skipped()
    {
        var (backend, _, queue) = Create(TimeSpan.FromMilliseconds(100));
        using var cts = new CancellationTokenSource();
        using (queue)
        {
            var first = queue.GetVcpAsync(VcpCodes.Brightness);
            var second = queue.SetVcpAsync(VcpCodes.Brightness, 99, cts.Token);
            cts.Cancel();
            await first;
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => second);
        }

        Assert.DoesNotContain(backend.Calls, c => c.Operation == "set");
    }

    [Fact]
    public async Task Dispose_fails_pending_commands()
    {
        var (_, _, queue) = Create(TimeSpan.FromMilliseconds(100));
        var first = queue.GetVcpAsync(VcpCodes.Brightness);
        var pending = queue.GetVcpAsync(VcpCodes.Brightness);
        await Task.Delay(20);

        queue.Dispose();

        await first;
        await Assert.ThrowsAsync<ObjectDisposedException>(() => pending);
        Assert.Throws<ObjectDisposedException>(() => { _ = queue.SetCoalesced(VcpCodes.Brightness, 1); });
    }
}
