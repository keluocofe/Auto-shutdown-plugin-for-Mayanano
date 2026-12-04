using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace BlackoutTimer;

public sealed class SharedConfig
{
    [JsonPropertyName("schema")]
    public int Schema { get; set; } = 2;

    [JsonPropertyName("pluginVersion")]
    public string PluginVersion { get; set; } = "1.0.0.1";

    [JsonPropertyName("payloadVersion")]
    public string PayloadVersion { get; set; } = "1.0.0.1";

    [JsonPropertyName("enabled")]
    public bool Enabled { get; set; }

    [JsonPropertyName("scheduleEnabled")]
    public bool ScheduleEnabled { get; set; }

    [JsonPropertyName("hideCursor")]
    public bool HideCursor { get; set; } = true;

    [JsonPropertyName("action")]
    public string Action { get; set; } = "sleep";

    [JsonPropertyName("time")]
    public string Time { get; set; } = "22:30";

    [JsonPropertyName("repeatDaily")]
    public bool RepeatDaily { get; set; } = true;

    [JsonPropertyName("lastFiredDate")]
    public string LastFiredDate { get; set; } = "";

    [JsonPropertyName("updatedAt")]
    public string UpdatedAt { get; set; } = "";

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extra { get; set; }

    public static string DefaultPath()
    {
        var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return Path.Combine(local, "MayeNano", "Plugins", "mn.cc.arae.BlackoutTimer", "settings.v2.json");
    }

    public static SharedConfig Load(string? path)
    {
        var fullPath = string.IsNullOrWhiteSpace(path) ? DefaultPath() : path;
        try
        {
            if (!File.Exists(fullPath)) return new SharedConfig();
            var json = File.ReadAllText(fullPath);
            var cfg = JsonSerializer.Deserialize<SharedConfig>(json) ?? new SharedConfig();
            if (cfg.Schema > 2)
            {
                var fallback = new SharedConfig { UpdatedAt = cfg.UpdatedAt };
                return fallback;
            }
            Normalize(cfg);
            return cfg;
        }
        catch
        {
            return new SharedConfig();
        }
    }

    public void Save(string? path)
    {
        var fullPath = string.IsNullOrWhiteSpace(path) ? DefaultPath() : path;
        Normalize(this);
        UpdatedAt = DateTime.Now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);

        var dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        var tmp = fullPath + ".tmp";
        File.WriteAllText(tmp, json);

        if (File.Exists(fullPath))
        {
            try { File.Copy(fullPath, fullPath + ".bak", true); } catch { }
        }
        File.Move(tmp, fullPath, true);
    }

    private static void Normalize(SharedConfig cfg)
    {
        if (cfg.Schema < 1 || cfg.Schema > 2) cfg.Schema = 2;
        if (cfg.Action is not ("sleep" or "hibernate" or "shutdown" or "notify")) cfg.Action = "sleep";
        if (!TimeSpan.TryParse(cfg.Time, out var time)) cfg.Time = "22:30";
        else cfg.Time = time.ToString(@"hh\:mm");
        if (string.IsNullOrWhiteSpace(cfg.PluginVersion)) cfg.PluginVersion = "1.0.0.1";
        if (string.IsNullOrWhiteSpace(cfg.PayloadVersion)) cfg.PayloadVersion = "1.0.0.1";
    }
}
