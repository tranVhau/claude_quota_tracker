using System.IO;
using System.Text.Json;

namespace ClaudeQuotaTracker;

public enum IconMetric { HigherOfTwo, Session, Week }

public sealed class ShiftConfig
{
    public string Name { get; set; } = "Shift";
    public TimeSpan Start { get; set; }
    public TimeSpan End { get; set; }
    public bool AutoTriggerEnabled { get; set; } = true;
    public bool AutoTriggerGeminiEnabled { get; set; } = true;
}

public sealed class AppSettings
{
    private string? _configPathOverride;

    public LlmProvider ActiveProvider { get; set; } = LlmProvider.Claude;
    public int RefreshIntervalSeconds { get; set; } = 300;
    public IconMetric Metric { get; set; } = IconMetric.HigherOfTwo;
    public bool AutoStartEnabled { get; set; } = true;

    public List<ShiftConfig> Shifts { get; set; } = new()
    {
        new ShiftConfig { Name = "Morning", Start = new TimeSpan(9, 0, 0), End = new TimeSpan(17, 30, 0) },
        new ShiftConfig { Name = "Night", Start = new TimeSpan(22, 0, 0), End = new TimeSpan(2, 0, 0) }
    };

    private static string DefaultConfigPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ClaudeQuotaTracker", "config.json");

    public static AppSettings Load() => Load(configPath: null);

    internal static AppSettings Load(
        string? configPath,
        bool? claudeInstalled = null,
        bool? geminiInstalled = null)
    {
        string targetPath = configPath ?? DefaultConfigPath;

        if (!File.Exists(targetPath))
        {
            var fresh = new AppSettings { _configPathOverride = configPath };
            bool hasClaude = claudeInstalled ?? LlmProviderInfo.IsInstalled(LlmProvider.Claude);
            bool hasGemini = geminiInstalled ?? LlmProviderInfo.IsInstalled(LlmProvider.Gemini);
            if (!hasClaude && hasGemini)
                fresh.ActiveProvider = LlmProvider.Gemini;
            return fresh;
        }

        try
        {
            var json = File.ReadAllText(targetPath);
            var settings = JsonSerializer.Deserialize<AppSettings>(json) ?? new AppSettings();
            settings._configPathOverride = configPath;
            Sanitize(settings);
            return settings;
        }
        catch (Exception)
        {
            // Corrupt or unreadable config — fall back to defaults rather
            // than crashing on startup. The user can re-save from Settings.
            return new AppSettings { _configPathOverride = configPath };
        }
    }

    private static void Sanitize(AppSettings settings)
    {
        if (!Enum.IsDefined(typeof(LlmProvider), settings.ActiveProvider))
            settings.ActiveProvider = LlmProvider.Claude;

        if (!Enum.IsDefined(typeof(IconMetric), settings.Metric))
            settings.Metric = IconMetric.HigherOfTwo;

        if (settings.RefreshIntervalSeconds < 60)
            settings.RefreshIntervalSeconds = 300;

        settings.Shifts ??= new();
    }

    public void Save()
    {
        string targetPath = _configPathOverride ?? DefaultConfigPath;
        Directory.CreateDirectory(Path.GetDirectoryName(targetPath)!);
        var json = JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true });
        File.WriteAllText(targetPath, json);
    }
}
