using System.CommandLine;
using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using ScreenPilot.Core.Commands;
using ScreenPilot.Core.Config;
using ScreenPilot.Core.Ddc;
using ScreenPilot.Core.Monitors;
using Serilog;

namespace ScreenPilot.App.Cli;

/// <summary>
/// CLI : <c>screenpilot list | input | brightness | caps</c>.
/// Étape 1 : pilote le DDC directement. Le relais par named pipe vers l'app lancée arrive à l'étape 5.
/// </summary>
internal static class CliApp
{
    public const int ExitOk = 0;
    public const int ExitMonitorNotFound = 1;
    public const int ExitNoDdcResponse = 2;
    public const int ExitInvalidArgument = 3;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    public static async Task<int> RunAsync(string[] args, ILogger log)
    {
        var json = new Option<bool>("--json") { Description = "Sortie JSON", Recursive = true };
        var fake = new Option<bool>("--fake-monitors") { Description = "Utiliser des écrans simulés (sans matériel)", Recursive = true };

        var root = new RootCommand("ScreenPilot : source d'entrée et luminosité des écrans en DDC/CI");
        root.Options.Add(json);
        root.Options.Add(fake);

        // list
        var list = new Command("list", "Écrans, clé, source, luminosité, sources disponibles");
        list.SetAction((pr, ct) => WithContext(pr, json, fake, log, ctx => ListAsync(ctx, ct)));
        root.Subcommands.Add(list);

        // input <écran> <source>
        var inputMonitor = MonitorArgument();
        var inputSource = new Argument<string>("source") { Description = "Nom MCCS (HDMI1, DP1…) ou code hexa (0x11, 11)" };
        var input = new Command("input", "Change la source d'entrée") { inputMonitor, inputSource };
        input.SetAction((pr, ct) => WithContext(pr, json, fake, log,
            ctx => InputAsync(ctx, pr.GetValue(inputMonitor)!, pr.GetValue(inputSource)!, ct)));
        root.Subcommands.Add(input);

        // brightness <écran> [valeur]
        var brightnessMonitor = MonitorArgument();
        var brightnessValue = new Argument<string?>("valeur")
        {
            Description = "0-100, ou relatif : +10 / -10. Sans valeur : lecture",
            Arity = ArgumentArity.ZeroOrOne,
        };
        var brightness = new Command("brightness", "Lit ou règle la luminosité") { brightnessMonitor, brightnessValue };
        brightness.SetAction((pr, ct) => WithContext(pr, json, fake, log,
            ctx => BrightnessAsync(ctx, pr.GetValue(brightnessMonitor)!, pr.GetValue(brightnessValue), ct)));
        root.Subcommands.Add(brightness);

        // caps <écran> [--refresh]
        var capsMonitor = MonitorArgument();
        var refresh = new Option<bool>("--refresh") { Description = "Relire l'écran au lieu du cache (1 à 3 s)" };
        var caps = new Command("caps", "Chaîne capabilities brute") { capsMonitor, refresh };
        caps.SetAction((pr, ct) => WithContext(pr, json, fake, log,
            ctx => CapsAsync(ctx, pr.GetValue(capsMonitor)!, pr.GetValue(refresh), ct)));
        root.Subcommands.Add(caps);

        var parse = root.Parse(args);
        if (parse.Errors.Count > 0)
        {
            foreach (var error in parse.Errors) Console.Error.WriteLine(error.Message);
            Console.Error.WriteLine("Voir : screenpilot --help");
            return ExitInvalidArgument;
        }

        log.Information("CLI : {Args}", string.Join(' ', args));
        return await parse.InvokeAsync().ConfigureAwait(false);
    }

    private static Argument<string> MonitorArgument() =>
        new("écran") { Description = "Nom, clé (AUS-27A1-…) ou index (0, 1…)" };

    private static async Task<int> WithContext(
        ParseResult pr, Option<bool> json, Option<bool> fake, ILogger log, Func<CliContext, Task<int>> body)
    {
        await using var ctx = new CliContext(pr.GetValue(json), pr.GetValue(fake), log);
        await ctx.Registry.RefreshAsync().ConfigureAwait(false);
        return await body(ctx).ConfigureAwait(false);
    }

    private static async Task<int> ListAsync(CliContext ctx, CancellationToken ct)
    {
        // Une file par écran : détection puis lecture en parallèle d'un écran à l'autre.
        var rows = (await Task.WhenAll(ctx.Registry.Monitors.Select(async m =>
        {
            var status = await ctx.Registry.EnsureDetectedAsync(m, ct).ConfigureAwait(false);
            var state = ctx.State.Get(m.Key);
            if (status == MonitorStatus.Ok)
            {
                try
                {
                    state = await ctx.Commands.ReadStateAsync(m, ct).ConfigureAwait(false);
                }
                catch (DdcException)
                {
                    state = ctx.State.Get(m.Key);
                }
            }
            return MonitorReport.From(m, state, ctx.Config);
        })).ConfigureAwait(false)).ToList();

        if (ctx.Json)
        {
            ctx.WriteJson(rows);
            return ExitOk;
        }

        if (rows.Count == 0)
        {
            Console.WriteLine("Aucun écran trouvé.");
            return ExitOk;
        }

        var table = rows.Select(r => new[]
        {
            r.Index.ToString(CultureInfo.InvariantCulture),
            r.Name,
            r.Key,
            r.Status == "ok" ? r.Input?.Label ?? "?" : StatusText(r.Status),
            r.Brightness is { } b ? $"{b}/{r.BrightnessMax}" : "-",
            r.Inputs.Any(i => !i.Hidden) ? string.Join(", ", r.Inputs.Where(i => !i.Hidden).Select(i => i.Label)) : "-",
        }).ToList();
        WriteTable(new[] { "#", "Nom", "Clé", "Source", "Luminosité", "Sources dispo" }, table);
        return ExitOk;
    }

    private static async Task<int> InputAsync(CliContext ctx, string monitorQuery, string sourceText, CancellationToken ct)
    {
        if (ctx.Resolve(monitorQuery) is not { } monitor) return ExitMonitorNotFound;
        if (!DisplayNames.TryResolveInput(ctx.Config, monitor.Key, sourceText, out var source))
        {
            Console.Error.WriteLine($"Source invalide : « {sourceText} ». Attendu un nom choisi dans les réglages, un nom MCCS (HDMI1, DP1…) ou un code hexa (0x11).");
            return ExitInvalidArgument;
        }
        if (await ctx.RequireDdcAsync(monitor, ct).ConfigureAwait(false) is { } refused) return refused;

        try
        {
            var state = await ctx.Commands.SetInputAsync(monitor, source, ct).ConfigureAwait(false);
            if (ctx.Json) ctx.WriteJson(MonitorReport.From(monitor, state, ctx.Config));
            else Console.WriteLine($"{ctx.NameOf(monitor)} -> {DisplayNames.InputLabel(ctx.Config, monitor.Key, source)}");
            return ExitOk;
        }
        catch (DdcException ex)
        {
            return ctx.DdcFailure(monitor, ex);
        }
    }

    private static async Task<int> BrightnessAsync(CliContext ctx, string monitorQuery, string? valueText, CancellationToken ct)
    {
        int value = 0;
        var relative = false;
        if (valueText is not null)
        {
            var t = valueText.Trim();
            relative = t.StartsWith('+') || t.StartsWith('-');
            if (!int.TryParse(t, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value)
                || (!relative && value is < 0 or > 100))
            {
                Console.Error.WriteLine($"Valeur invalide : « {valueText} ». Attendu 0-100, +N ou -N.");
                return ExitInvalidArgument;
            }
        }

        if (ctx.Resolve(monitorQuery) is not { } monitor) return ExitMonitorNotFound;
        if (await ctx.RequireDdcAsync(monitor, ct).ConfigureAwait(false) is { } refused) return refused;

        try
        {
            var state = valueText is null
                ? await ctx.Commands.ReadStateAsync(monitor, ct).ConfigureAwait(false)
                : await ctx.Commands.SetBrightnessAsync(monitor, value, relative, ct).ConfigureAwait(false);
            if (ctx.Json) ctx.WriteJson(MonitorReport.From(monitor, state, ctx.Config));
            else Console.WriteLine($"{ctx.NameOf(monitor)} : luminosité {state.Brightness}/{state.BrightnessMax}");
            return ExitOk;
        }
        catch (DdcException ex)
        {
            return ctx.DdcFailure(monitor, ex);
        }
    }

    private static async Task<int> CapsAsync(CliContext ctx, string monitorQuery, bool refresh, CancellationToken ct)
    {
        if (ctx.Resolve(monitorQuery) is not { } monitor) return ExitMonitorNotFound;

        try
        {
            var caps = await ctx.Registry.ReadCapabilitiesAsync(monitor, refresh, ct).ConfigureAwait(false);
            if (ctx.Json)
            {
                ctx.WriteJson(new
                {
                    monitor = ctx.NameOf(monitor),
                    key = monitor.Key.ToString(),
                    model = caps.Model,
                    mccsVersion = caps.MccsVersion,
                    vcp = caps.Vcp.OrderBy(kv => kv.Key).ToDictionary(
                        kv => InputSources.Hex(kv.Key),
                        kv => kv.Value.Select(InputSources.Hex).ToArray()),
                    raw = caps.Raw,
                });
            }
            else
            {
                Console.WriteLine(caps.Raw);
            }
            return ExitOk;
        }
        catch (DdcException ex)
        {
            return ctx.DdcFailure(monitor, ex);
        }
    }

    private static string StatusText(string status) => status switch
    {
        "noDdc" => "non pilotable (DDC/CI désactivé dans l'OSD ? adaptateur, dock ?)",
        "noResponse" => "sans réponse",
        _ => "?",
    };

    private static void WriteTable(string[] headers, List<string[]> rows)
    {
        var widths = headers.Select((h, i) => Math.Max(h.Length, rows.Max(r => r[i].Length))).ToArray();
        Console.WriteLine(string.Join("  ", headers.Select((h, i) => h.PadRight(widths[i]))).TrimEnd());
        foreach (var row in rows)
            Console.WriteLine(string.Join("  ", row.Select((c, i) => c.PadRight(widths[i]))).TrimEnd());
    }

    /// <param name="Name">Nom MCCS (« HDMI1 ») ou code hexa.</param>
    /// <param name="Label">Nom affiché : nom choisi, sinon « HDMI1 (11) ».</param>
    internal sealed record InputReport(string Code, string Name, string? CustomName, string Label, bool Hidden, bool Manual);

    internal sealed record MonitorReport(
        int Index,
        string Name,
        string EdidName,
        string Key,
        string? Model,
        string Status,
        InputReport? Input,
        string? InputRaw,
        int? Brightness,
        int? BrightnessMax,
        IReadOnlyList<InputReport> Inputs)
    {
        public static MonitorReport From(MonitorEntry m, MonitorState s, AppConfig config)
        {
            var inputs = DisplayNames.Inputs(config, m, includeHidden: true).Select(Report).ToList();
            InputReport? active = null;
            if (s.Input is { } code)
                active = inputs.FirstOrDefault(i => i.Code == InputSources.Hex(code))
                    ?? new InputReport(InputSources.Hex(code), InputSources.DefaultName(code), null,
                        DisplayNames.InputLabel(config, m.Key, code), false, false);

            return new MonitorReport(
                m.Index,
                DisplayNames.MonitorName(config, m),
                m.Name,
                m.Key.ToString(),
                m.Capabilities?.Model,
                JsonNamingPolicy.CamelCase.ConvertName(s.Status.ToString()),
                active,
                s.InputRaw is { } raw ? $"0x{raw:X2}" : null,
                s.Brightness,
                s.BrightnessMax,
                inputs);
        }

        private static InputReport Report(InputView v) =>
            new(InputSources.Hex(v.Code), InputSources.DefaultName(v.Code), v.CustomName, v.Label, v.Hidden, v.Manual);
    }

    private sealed class CliContext : IAsyncDisposable
    {
        private readonly IDdcBackend _backend;

        public CliContext(bool json, bool fake, ILogger log)
        {
            Json = json;
            _backend = fake ? FakeDdcBackend.CreateDefault() : new Dxva2Backend(log);
            State = new StateStore();
            var cache = fake ? CapabilitiesCache.Disabled : new CapabilitiesCache(CapabilitiesCache.DefaultDirectory);
            Registry = new MonitorRegistry(_backend, cache, State, log);
            Commands = new CommandService(Registry, State, log);
            Config = new ConfigStore(AppPaths.ConfigPath, log).Load();
        }

        public bool Json { get; }
        public StateStore State { get; }
        public MonitorRegistry Registry { get; }
        public CommandService Commands { get; }

        /// <summary>Lue une fois : le CLI ne modifie jamais la config.</summary>
        public AppConfig Config { get; }

        public string NameOf(MonitorEntry monitor) => DisplayNames.MonitorName(Config, monitor);

        public MonitorEntry? Resolve(string query)
        {
            var monitor = Registry.Resolve(query, m => Config.Find(m.Key.ToString())?.Name);
            if (monitor is not null) return monitor;

            Console.Error.WriteLine($"Écran introuvable ou ambigu : « {query} ». Écrans disponibles :");
            foreach (var m in Registry.Monitors) Console.Error.WriteLine($"  {m.Index}  {NameOf(m)}  ({m.Key})");
            return null;
        }

        public async Task<int?> RequireDdcAsync(MonitorEntry monitor, CancellationToken ct)
        {
            if (await Registry.EnsureDetectedAsync(monitor, ct).ConfigureAwait(false) != MonitorStatus.NoDdc) return null;
            Console.Error.WriteLine($"{NameOf(monitor)} ne répond pas en DDC/CI (désactivé dans l'OSD ? adaptateur, dock ?).");
            return ExitNoDdcResponse;
        }

        public int DdcFailure(MonitorEntry monitor, DdcException ex)
        {
            Console.Error.WriteLine($"{NameOf(monitor)} : pas de réponse DDC ({ex.Message}).");
            return ExitNoDdcResponse;
        }

        public void WriteJson<T>(T value) => Console.WriteLine(JsonSerializer.Serialize(value, JsonOptions));

        public ValueTask DisposeAsync()
        {
            Registry.Dispose();
            _backend.Dispose();
            return ValueTask.CompletedTask;
        }
    }
}
