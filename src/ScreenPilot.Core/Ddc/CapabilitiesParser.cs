using System.Globalization;

namespace ScreenPilot.Core.Ddc;

/// <param name="Raw">Chaîne brute telle que renvoyée par l'écran.</param>
/// <param name="Vcp">Codes VCP annoncés ; la liste contient les valeurs autorisées (vide si non précisé).</param>
public sealed record MonitorCapabilities(
    string Raw,
    string? Model,
    string? Type,
    string? MccsVersion,
    IReadOnlyDictionary<byte, IReadOnlyList<byte>> Vcp)
{
    public bool Supports(byte code) => Vcp.ContainsKey(code);

    /// <summary>Sources annoncées dans <c>60(...)</c>, vide si l'écran ne les liste pas.</summary>
    public IReadOnlyList<byte> InputSources =>
        Vcp.TryGetValue(VcpCodes.InputSource, out var values) ? values : Array.Empty<byte>();
}

/// <summary>
/// Parseur tolérant de la chaîne capabilities MCCS :
/// <c>(prot(monitor)type(lcd)model(PA27A)vcp(02 10 12 60(0F 10 11) ...)mccs_ver(2.2))</c>.
/// Accepte les codes collés (<c>60(0F1011)</c>), les chaînes tronquées et les parenthèses imbriquées.
/// </summary>
public static class CapabilitiesParser
{
    public static MonitorCapabilities Parse(string raw)
    {
        var text = (raw ?? "").Trim('\0', ' ', '\t', '\r', '\n');
        var top = ParseTopLevel(text);

        top.TryGetValue("model", out var model);
        top.TryGetValue("type", out var type);
        top.TryGetValue("mccs_ver", out var mccs);
        var vcp = top.TryGetValue("vcp", out var vcpBody)
            ? ParseVcp(vcpBody)
            : new Dictionary<byte, IReadOnlyList<byte>>();

        return new MonitorCapabilities(text, model?.Trim(), type?.Trim(), mccs?.Trim(), vcp);
    }

    private static Dictionary<string, string> ParseTopLevel(string text)
    {
        var body = text;
        if (body.StartsWith('('))
        {
            var end = FindMatching(body, 0);
            body = end > 0 ? body[1..end] : body[1..];
        }

        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var i = 0;
        while (i < body.Length)
        {
            var nameStart = i;
            while (i < body.Length && body[i] != '(') i++;
            if (i >= body.Length) break;

            var name = body[nameStart..i].Trim();
            var close = FindMatching(body, i);
            var value = close < 0 ? body[(i + 1)..] : body[(i + 1)..close];

            // Certains écrans répètent une clé (vcp en deux morceaux) : on concatène.
            result[name] = result.TryGetValue(name, out var previous) ? previous + " " + value : value;

            if (close < 0) break;
            i = close + 1;
        }
        return result;
    }

    private static Dictionary<byte, IReadOnlyList<byte>> ParseVcp(string body)
    {
        var result = new Dictionary<byte, IReadOnlyList<byte>>();
        var i = 0;
        while (i < body.Length)
        {
            if (i + 1 < body.Length && IsHex(body[i]) && IsHex(body[i + 1]))
            {
                var code = ParseHexByte(body, i);
                i += 2;

                var j = i;
                while (j < body.Length && char.IsWhiteSpace(body[j])) j++;

                var values = new List<byte>();
                if (j < body.Length && body[j] == '(')
                {
                    var close = FindMatching(body, j);
                    var inner = close < 0 ? body[(j + 1)..] : body[(j + 1)..close];
                    values.AddRange(ParseHexList(inner));
                    i = close < 0 ? body.Length : close + 1;
                }

                if (result.TryGetValue(code, out var existing) && existing.Count > 0 && values.Count == 0)
                    continue;
                result[code] = values;
            }
            else if (body[i] == '(')
            {
                // Groupe orphelin : on le saute en entier.
                var close = FindMatching(body, i);
                i = close < 0 ? body.Length : close + 1;
            }
            else
            {
                i++;
            }
        }
        return result;
    }

    /// <summary>Paires hexa au premier niveau ; les groupes imbriqués sont ignorés.</summary>
    private static IEnumerable<byte> ParseHexList(string inner)
    {
        var depth = 0;
        var i = 0;
        while (i < inner.Length)
        {
            var c = inner[i];
            if (c == '(') { depth++; i++; continue; }
            if (c == ')') { depth = Math.Max(0, depth - 1); i++; continue; }
            if (depth == 0 && i + 1 < inner.Length && IsHex(c) && IsHex(inner[i + 1]))
            {
                yield return ParseHexByte(inner, i);
                i += 2;
                continue;
            }
            i++;
        }
    }

    private static int FindMatching(string s, int openIndex)
    {
        var depth = 0;
        for (var i = openIndex; i < s.Length; i++)
        {
            if (s[i] == '(') depth++;
            else if (s[i] == ')' && --depth == 0) return i;
        }
        return -1;
    }

    private static bool IsHex(char c) => char.IsAsciiHexDigit(c);

    private static byte ParseHexByte(string s, int index) =>
        byte.Parse(s.AsSpan(index, 2), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture);
}
