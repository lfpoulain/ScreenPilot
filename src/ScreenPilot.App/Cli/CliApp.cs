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
/// CLI : <c>screenpilot list | input | brightness | caps | profile</c>.
/// Si l'app tourne, la commande lui est transmise par named pipe (ses files DDC, son retour automatique, son OSD) ;
/// sinon le CLI pilote le DDC lui-même.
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

    /// <summary>Point d'entrée du processus : relais vers l'app si elle tourne, sinon exécution locale.</summary>
    public static async Task<int> RunAsync(string[] args, ILogger log)
    {
        if (CanForward(args) && await Ipc.CliPipeClient.TrySendAsync(args, log).ConfigureAwait(false) is { } response)
        {
            Console.Out.Write(response.Stdout);
            Console.Error.Write(response.Stderr);
            return response.ExitCode;
        }
        return await RunAsync(args, log, Console.Out, Console.Error, fake => new LocalCliHost(fake, log)).ConfigureAwait(false);
    }

    /// <summary>Aide, erreurs de syntaxe et écrans simulés restent locaux ; le reste peut aller à l'app.</summary>
    private static bool CanForward(string[] args) =>
        args.Length > 0
        && !args.Any(a => a.Equals("--fake-monitors", StringComparison.OrdinalIgnoreCase)
                          || a is "-h" or "-?" or "/?" or "--help" or "--version");

    /// <summary>Exécution d'une commande sur un hôte donné (local, ou l'app côté serveur du pipe).</summary>
    public static async Task<int> RunAsync(string[] args, ILogger log, TextWriter output, TextWriter error, Func<bool, ICliHost> hostFactory)
    {
        var json = new Option<bool>("--json") { Description = "Sortie JSON", Recursive = true };
        var fake = new Option<bool>("--fake-monitors") { Description = "Utiliser des écrans simulés (sans matériel)", Recursive = true };

        var root = new RootCommand("ScreenPilot : source d'entrée et luminosité des écrans en DDC/CI");
        root.Options.Add(json);
        root.Options.Add(fake);

        // list
        var list = new Command("list", "Écrans, clé, source, luminosité, sources disponibles");
        list.SetAction((pr, ct) => WithContext(pr, json, fake, output, error, hostFactory, ctx => ListAsync(ctx, ct)));
        root.Subcommands.Add(list);

        // input <écran> <source>
        var inputMonitor = MonitorArgument();
        var inputSource = new Argument<string>("source") { Description = "Nom MCCS (HDMI1, DP1…) ou code hexa (0x11, 11)" };
        var input = new Command("input", "Change la source d'entrée") { inputMonitor, inputSource };
        input.SetAction((pr, ct) => WithContext(pr, json, fake, output, error, hostFactory,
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
        brightness.SetAction((pr, ct) => WithContext(pr, json, fake, output, error, hostFactory,
            ctx => BrightnessAsync(ctx, pr.GetValue(brightnessMonitor)!, pr.GetValue(brightnessValue), ct)));
        root.Subcommands.Add(brightness);

        // caps <écran> [--refresh]
        var capsMonitor = MonitorArgument();
        var refresh = new Option<bool>("--refresh") { Description = "Relire l'écran au lieu du cache (1 à 3 s)" };
        var caps = new Command("caps", "Chaîne capabilities brute") { capsMonitor, refresh };
        caps.SetAction((pr, ct) => WithContext(pr, json, fake, output, error, hostFactory,
            ctx => CapsAsync(ctx, pr.GetValue(capsMonitor)!, pr.GetValue(refresh), ct)));
        root.Subcommands.Add(caps);

        // vcp <écran> get <code> | set <code> <valeur>
        var vcpMonitor = MonitorArgument();
        var vcpOperation = new Argument<string>("opération") { Description = "get ou set" };
        var vcpCode = new Argument<string>("code") { Description = "Code VCP hexa (0x10, 60…)" };
        var vcpValue = new Argument<string?>("valeur") { Description = "Pour set : décimal ou 0x…", Arity = ArgumentArity.ZeroOrOne };
        var vcp = new Command("vcp", "Mode avancé : lit ou écrit un code VCP quelconque") { vcpMonitor, vcpOperation, vcpCode, vcpValue };
        vcp.SetAction((pr, ct) => WithContext(pr, json, fake, output, error, hostFactory,
            ctx => VcpAsync(ctx, pr.GetValue(vcpMonitor)!, pr.GetValue(vcpOperation)!, pr.GetValue(vcpCode)!, pr.GetValue(vcpValue), ct)));
        root.Subcommands.Add(vcp);

        // profile <nom>
        var profileName = new Argument<string[]>("nom") { Description = "Nom du profil (réglages > Profils)", Arity = ArgumentArity.OneOrMore };
        var profile = new Command("profile", "Applique un profil") { profileName };
        profile.SetAction((pr, ct) => WithContext(pr, json, fake, output, error, hostFactory,
            ctx => ProfileAsync(ctx, string.Join(' ', pr.GetValue(profileName)!), ct)));
        root.Subcommands.Add(profile);

        var parse = root.Parse(args);
        if (parse.Errors.Count > 0)
        {
            foreach (var e in parse.Errors) error.WriteLine(e.Message);
            error.WriteLine("Voir : screenpilot --help");
            return ExitInvalidArgument;
        }

        log.Information("CLI : {Args}", string.Join(' ', args));
        return await parse.InvokeAsync().ConfigureAwait(false);
    }

    private static Argument<string> MonitorArgument() =>
        new("écran") { Description = "Nom, clé (AUS-27A1-…) ou index (0, 1…)" };

    private static async Task<int> WithContext(
        ParseResult pr, Option<bool> json, Option<bool> fake, TextWriter output, TextWriter error,
        Func<bool, ICliHost> hostFactory, Func<CliContext, Task<int>> body)
    {
        await using var host = hostFactory(pr.GetValue(fake));
        if (host.NeedsRefresh) await host.Registry.RefreshAsync().ConfigureAwait(false);
        var ctx = new CliContext(pr.GetValue(json), host, output, error);
        return await body(ctx).ConfigureAwait(false);
    }

    private static async Task<int> ListAsync(CliContext ctx, CancellationToken ct)
    {
        // Une file par écran : détection puis lecture en parallèle d'un écran à l'autre.
        var rows = (await Task.WhenAll(ctx.Registry.Monitors.Select(async m =>
        {
            if (m.IsDetached) return MonitorReport.From(m, ctx.State.Get(m.Key), ctx.Config);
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
            ctx.Out.WriteLine("Aucun écran trouvé.");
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
        WriteTable(ctx.Out, new[] { "#", "Nom", "Clé", "Source", "Luminosité", "Sources dispo" }, table);
        return ExitOk;
    }

    private static async Task<int> InputAsync(CliContext ctx, string monitorQuery, string sourceText, CancellationToken ct)
    {
        if (ctx.Resolve(monitorQuery) is not { } monitor) return ExitMonitorNotFound;
        if (!DisplayNames.TryResolveInput(ctx.Config, monitor.Key, sourceText, out var source))
        {
            ctx.Err.WriteLine($"Source invalide : « {sourceText} ». Attendu un nom choisi dans les réglages, un nom MCCS (HDMI1, DP1…) ou un code hexa (0x11).");
            return ExitInvalidArgument;
        }
        if (await ctx.RequireDdcAsync(monitor, ct).ConfigureAwait(false) is { } refused) return refused;

        try
        {
            var state = await ctx.Host.SwitchInputAsync(monitor, source, ct).ConfigureAwait(false);
            if (ctx.Json) ctx.WriteJson(MonitorReport.From(monitor, state, ctx.Config));
            else ctx.Out.WriteLine($"{ctx.NameOf(monitor)} -> {DisplayNames.InputLabel(ctx.Config, monitor.Key, source)}");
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
                ctx.Err.WriteLine($"Valeur invalide : « {valueText} ». Attendu 0-100, +N ou -N.");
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
            else ctx.Out.WriteLine($"{ctx.NameOf(monitor)} : luminosité {state.Brightness}/{state.BrightnessMax}");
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
                ctx.Out.WriteLine(caps.Raw);
            }
            return ExitOk;
        }
        catch (DdcException ex)
        {
            return ctx.DdcFailure(monitor, ex);
        }
    }

    private static async Task<int> ProfileAsync(CliContext ctx, string name, CancellationToken ct)
    {
        var result = await ctx.Host.ApplyProfileAsync(name, ct).ConfigureAwait(false);
        if (!result.Found)
        {
            ctx.Err.WriteLine($"Profil introuvable : « {name} ». Profils : {string.Join(", ", ctx.Config.Profiles.Keys)}");
            return ExitInvalidArgument;
        }

        if (ctx.Json)
        {
            ctx.WriteJson(new { profile = result.Profile, applied = result.AllApplied, steps = result.Steps });
        }
        else
        {
            ctx.Out.WriteLine($"Profil « {result.Profile} » :");
            foreach (var s in result.Steps) ctx.Out.WriteLine($"  {(s.Applied ? "ok" : "--")}  {s.MonitorName} : {s.Detail}");
        }
        return result.Steps.Any(s => s.Detail == ProfileService.NoDdcResponse) ? ExitNoDdcResponse : ExitOk;
    }

    private static async Task<int> VcpAsync(CliContext ctx, string monitorQuery, string operation, string codeText, string? valueText, CancellationToken ct)
    {
        var set = operation.Equals("set", StringComparison.OrdinalIgnoreCase);
        if (!set && !operation.Equals("get", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Err.WriteLine($"Opération invalide : « {operation} ». Attendu get ou set.");
            return ExitInvalidArgument;
        }
        if (!IsHexCode(codeText) || !InputSources.TryParse(codeText, out var code))
        {
            ctx.Err.WriteLine($"Code VCP invalide : « {codeText} ». Attendu un octet hexa (0x10, 60…).");
            return ExitInvalidArgument;
        }
        uint value = 0;
        if (set && !TryParseValue(valueText, out value))
        {
            ctx.Err.WriteLine($"Valeur invalide : « {valueText} ». Attendu un entier (70) ou de l'hexa (0x11).");
            return ExitInvalidArgument;
        }

        if (ctx.Resolve(monitorQuery) is not { } monitor) return ExitMonitorNotFound;
        if (await ctx.RequireDdcAsync(monitor, ct).ConfigureAwait(false) is { } refused) return refused;

        try
        {
            if (set)
            {
                if (code == VcpCodes.InputSource && value <= 0xFF) await ctx.Host.SwitchInputAsync(monitor, (byte)value, ct).ConfigureAwait(false);
                else await ctx.Commands.WriteVcpAsync(monitor, code, value, ct).ConfigureAwait(false);
            }
            var read = await ctx.Commands.ReadVcpAsync(monitor, code, ct).ConfigureAwait(false);
            if (ctx.Json)
                ctx.WriteJson(new { monitor = ctx.NameOf(monitor), key = monitor.Key.ToString(), code = $"0x{code:X2}", current = read.Current, maximum = read.Maximum, type = read.CodeType == 0 ? "momentary" : "parameter" });
            else
                ctx.Out.WriteLine($"{ctx.NameOf(monitor)} : VCP 0x{code:X2} = {read.Current} (0x{read.Current:X}), max {read.Maximum}");
            return ExitOk;
        }
        catch (DdcException ex)
        {
            return ctx.DdcFailure(monitor, ex);
        }
    }

    /// <summary>Un code VCP s'écrit en hexa : « HDMI1 » est un nom de source, pas un code.</summary>
    private static bool IsHexCode(string text)
    {
        var t = text.Trim();
        if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t[2..];
        return t.Length is 1 or 2 && t.All(char.IsAsciiHexDigit);
    }

    private static bool TryParseValue(string? text, out uint value)
    {
        value = 0;
        if (string.IsNullOrWhiteSpace(text)) return false;
        var t = text.Trim();
        return t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
            ? uint.TryParse(t[2..], NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out value)
            : uint.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out value);
    }

    private static string StatusText(string status) => status switch
    {
        "noDdc" => "non pilotable (DDC/CI désactivé dans l'OSD ? adaptateur, dock ?)",
        "noResponse" => "sans réponse",
        "onOtherSource" => "sur une autre source",
        _ => "?",
    };

    private static void WriteTable(TextWriter output, string[] headers, List<string[]> rows)
    {
        var widths = headers.Select((h, i) => Math.Max(h.Length, rows.Max(r => r[i].Length))).ToArray();
        output.WriteLine(string.Join("  ", headers.Select((h, i) => h.PadRight(widths[i]))).TrimEnd());
        foreach (var row in rows)
            output.WriteLine(string.Join("  ", row.Select((c, i) => c.PadRight(widths[i]))).TrimEnd());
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

    private sealed class CliContext
    {
        public CliContext(bool json, ICliHost host, TextWriter output, TextWriter error)
        {
            Json = json;
            Host = host;
            Out = output;
            Err = error;
        }

        public bool Json { get; }
        public ICliHost Host { get; }
        public TextWriter Out { get; }
        public TextWriter Err { get; }
        public StateStore State => Host.State;
        public MonitorRegistry Registry => Host.Registry;
        public CommandService Commands => Host.Commands;

        /// <summary>Lue une fois : le CLI ne modifie jamais la config.</summary>
        public AppConfig Config => Host.Config;

        public string NameOf(MonitorEntry monitor) => DisplayNames.MonitorName(Config, monitor);

        public MonitorEntry? Resolve(string query)
        {
            var monitor = Registry.Resolve(query, m => Config.Find(m.Key.ToString())?.Name);
            if (monitor is not null) return monitor;

            Err.WriteLine($"Écran introuvable ou ambigu : « {query} ». Écrans disponibles :");
            foreach (var m in Registry.Monitors) Err.WriteLine($"  {m.Index}  {NameOf(m)}  ({m.Key})");
            return null;
        }

        public async Task<int?> RequireDdcAsync(MonitorEntry monitor, CancellationToken ct)
        {
            if (monitor.IsDetached) return null; // ramener un écran détaché passe par son handle conservé
            if (await Registry.EnsureDetectedAsync(monitor, ct).ConfigureAwait(false) != MonitorStatus.NoDdc) return null;
            Err.WriteLine($"{NameOf(monitor)} ne répond pas en DDC/CI (désactivé dans l'OSD ? adaptateur, dock ?).");
            return ExitNoDdcResponse;
        }

        public int DdcFailure(MonitorEntry monitor, DdcException ex)
        {
            Err.WriteLine(monitor.IsDetached
                ? $"{NameOf(monitor)} : retour impossible depuis ce PC, l'écran n'écoute plus sur l'entrée qu'il a quittée ({ex.Message})."
                : $"{NameOf(monitor)} : pas de réponse DDC ({ex.Message}).");
            return ExitNoDdcResponse;
        }

        public void WriteJson<T>(T value) => Out.WriteLine(JsonSerializer.Serialize(value, JsonOptions));
    }
}