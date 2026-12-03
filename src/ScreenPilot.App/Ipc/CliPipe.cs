using System.Buffers.Binary;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ScreenPilot.App.Cli;
using Serilog;

namespace ScreenPilot.App.Ipc;

internal sealed record CliRequest(string[] Args);

internal sealed record CliResponse(int ExitCode, string Stdout, string Stderr);

/// <summary>Nom du pipe et cadrage des messages : longueur sur 4 octets (little-endian) puis JSON UTF-8.</summary>
internal static class CliPipeProtocol
{
    /// <summary>Par session Windows : deux utilisateurs connectés ne se parlent pas.</summary>
    public static string PipeName => $"ScreenPilot.Cli.{Environment.UserName}.{System.Diagnostics.Process.GetCurrentProcess().SessionId}";

    public const string AppMutexName = @"Local\ScreenPilot.Instance";

    private const int MaxMessageBytes = 4 * 1024 * 1024;

    public static async Task WriteAsync<T>(Stream stream, T message, CancellationToken ct)
    {
        var payload = JsonSerializer.SerializeToUtf8Bytes(message);
        var header = new byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(header, payload.Length);
        await stream.WriteAsync(header, ct).ConfigureAwait(false);
        await stream.WriteAsync(payload, ct).ConfigureAwait(false);
        await stream.FlushAsync(ct).ConfigureAwait(false);
    }

    public static async Task<T?> ReadAsync<T>(Stream stream, CancellationToken ct)
    {
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, ct).ConfigureAwait(false);
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        if (length is < 0 or > MaxMessageBytes) throw new InvalidDataException($"Message de {length} octets refusé");
        var payload = new byte[length];
        await stream.ReadExactlyAsync(payload, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize<T>(payload);
    }
}

/// <summary>Côté CLI : transmet la commande à l'app si elle tourne.</summary>
internal static class CliPipeClient
{
    /// <returns>La réponse de l'app, ou null si elle ne tourne pas (exécution locale).</returns>
    public static async Task<CliResponse?> TrySendAsync(string[] args, ILogger log)
    {
        // Pas d'app : on le sait sans attendre le délai de connexion.
        if (!Mutex.TryOpenExisting(CliPipeProtocol.AppMutexName, out var mutex)) return null;
        mutex.Dispose();

        try
        {
            await using var pipe = new NamedPipeClientStream(".", CliPipeProtocol.PipeName, PipeDirection.InOut,
                PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
            await pipe.ConnectAsync(1500).ConfigureAwait(false);
            await CliPipeProtocol.WriteAsync(pipe, new CliRequest(args), CancellationToken.None).ConfigureAwait(false);

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
            var response = await CliPipeProtocol.ReadAsync<CliResponse>(pipe, timeout.Token).ConfigureAwait(false);
            log.Information("CLI transmis à l'app : {Args} -> {Exit}", string.Join(' ', args), response?.ExitCode);
            return response;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or OperationCanceledException or JsonException)
        {
            log.Warning(ex, "App injoignable par le pipe, exécution locale");
            return null;
        }
    }
}

/// <summary>Côté app : exécute les commandes CLI reçues sur l'hôte de l'app.</summary>
internal sealed class CliPipeServer : IDisposable
{
    private readonly Func<ICliHost> _hostFactory;
    private readonly ILogger _log;
    private readonly CancellationTokenSource _stop = new();
    private Task? _loop;

    public CliPipeServer(Func<ICliHost> hostFactory, ILogger log)
    {
        _hostFactory = hostFactory;
        _log = log.ForContext<CliPipeServer>();
    }

    public void Start() => _loop = Task.Run(() => AcceptLoopAsync(_stop.Token));

    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _loop?.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
        }
        _stop.Dispose();
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        _log.Information("Pipe CLI à l'écoute : {Pipe}", CliPipeProtocol.PipeName);
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream pipe;
            try
            {
                pipe = new NamedPipeServerStream(CliPipeProtocol.PipeName, PipeDirection.InOut, NamedPipeServerStream.MaxAllowedServerInstances,
                    PipeTransmissionMode.Byte, PipeOptions.Asynchronous | PipeOptions.CurrentUserOnly);
                await pipe.WaitForConnectionAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (IOException ex)
            {
                _log.Error(ex, "Pipe CLI indisponible");
                await Task.Delay(1000, ct).ConfigureAwait(false);
                continue;
            }

            _ = HandleAsync(pipe, ct); // une connexion par commande, traitées en parallèle
        }
    }

    private async Task HandleAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                var request = await CliPipeProtocol.ReadAsync<CliRequest>(pipe, ct).ConfigureAwait(false);
                if (request?.Args is not { Length: > 0 } args) return;

                var output = new StringWriter();
                var error = new StringWriter();
                int exit;
                try
                {
                    exit = await CliApp.RunAsync(args, _log, output, error, _ => _hostFactory()).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    _log.Error(ex, "Commande CLI {Args} en échec dans l'app", string.Join(' ', args));
                    error.WriteLine($"Erreur dans l'app : {ex.Message}");
                    exit = 99;
                }

                await CliPipeProtocol.WriteAsync(pipe, new CliResponse(exit, output.ToString(), error.ToString()), ct).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or OperationCanceledException or EndOfStreamException)
            {
                _log.Warning("Connexion CLI interrompue : {Error}", ex.Message);
            }
        }
    }
}
