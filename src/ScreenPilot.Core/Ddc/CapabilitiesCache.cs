using ScreenPilot.Core.Monitors;

namespace ScreenPilot.Core.Ddc;

/// <summary>
/// Cache disque des chaînes capabilities, une par <see cref="MonitorKey"/>, dans
/// <c>%LOCALAPPDATA%\ScreenPilot\cache\</c>. Un répertoire null désactive le cache (tests, écrans simulés).
/// </summary>
public sealed class CapabilitiesCache
{
    private readonly string? _directory;

    public CapabilitiesCache(string? directory)
    {
        _directory = directory;
    }

    public static string DefaultDirectory => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ScreenPilot", "cache");

    public static CapabilitiesCache Disabled { get; } = new(null);

    public MonitorCapabilities? TryLoad(MonitorKey key)
    {
        if (_directory is null) return null;
        var path = PathFor(key);
        if (!File.Exists(path)) return null;
        try
        {
            var raw = File.ReadAllText(path);
            return string.IsNullOrWhiteSpace(raw) ? null : CapabilitiesParser.Parse(raw);
        }
        catch (IOException)
        {
            return null;
        }
    }

    public void Save(MonitorKey key, string raw)
    {
        if (_directory is null) return;
        Directory.CreateDirectory(_directory);
        var path = PathFor(key);
        var temp = path + ".tmp";
        File.WriteAllText(temp, raw);
        File.Move(temp, path, overwrite: true);
    }

    public void Invalidate(MonitorKey key)
    {
        if (_directory is null) return;
        var path = PathFor(key);
        if (File.Exists(path)) File.Delete(path);
    }

    private string PathFor(MonitorKey key)
    {
        var name = string.Concat(key.ToString().Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        return Path.Combine(_directory!, $"caps-{name}.txt");
    }
}
