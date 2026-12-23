using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace FrameGlass.Models;

public static class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static string DefaultPath =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FrameGlass", "settings.json");

    public static OverlaySettings Load(string? path = null)
    {
        var target = path ?? DefaultPath;
        try
        {
            if (File.Exists(target))
            {
                var json = File.ReadAllText(target);
                var parsed = JsonSerializer.Deserialize<OverlaySettings>(json, JsonOptions);
                if (parsed is not null)
                {
                    parsed.Clamp();
                    return parsed;
                }
            }
        }
        catch
        {
            // Fall back to safe defaults on corrupt or unreadable config.
        }

        return new OverlaySettings();
    }

    public static void Save(OverlaySettings settings, string? path = null)
    {
        settings.Clamp();
        var target = path ?? DefaultPath;
        var dir = Path.GetDirectoryName(target);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        var temp = target + ".tmp";
        var json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(temp, json);
        File.Move(temp, target, overwrite: true);
    }
}
