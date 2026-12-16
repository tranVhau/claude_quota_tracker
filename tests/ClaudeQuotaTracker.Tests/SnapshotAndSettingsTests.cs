using System.IO;
using Xunit;

namespace ClaudeQuotaTracker.Tests;

public sealed class SnapshotAndSettingsTests : IDisposable
{
    private readonly string _tempDir;

    public SnapshotAndSettingsTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "cqt-store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void SnapshotStore_MissingAndCorruptJson_PreservesLastKnownGood()
    {
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        using var store = new SnapshotStore(snapshotPath);

        Assert.Null(store.Current);

        const string validSnapshot = """
        {
          "updatedAt": "2026-12-16T09:00:00Z",
          "sourceSessionId": "abc",
          "fiveHour": { "usedPercentage": 35.5, "resetsAt": "2026-12-16T13:00:00Z" },
          "sevenDay": { "usedPercentage": 12.0, "resetsAt": "2026-12-20T00:00:00Z" }
        }
        """;
        File.WriteAllText(snapshotPath, validSnapshot);
        store.ReloadNow();

        Assert.NotNull(store.Current);
        Assert.Equal(35.5, store.Current!.FiveHour!.UsedPercentage, 2);

        File.WriteAllText(snapshotPath, "{corrupt json");
        store.ReloadNow();

        Assert.NotNull(store.Current);
        Assert.Equal(35.5, store.Current!.FiveHour!.UsedPercentage, 2);
    }

    [Fact]
    public void AppSettings_LegacyConfigAndOutOfRangeValues_LoadsAndSanitizesSafely()
    {
        string configPath = Path.Combine(_tempDir, "config.json");

        // Legacy config before Gemini support was added.
        File.WriteAllText(configPath, """
        {
          "RefreshIntervalSeconds": 1800,
          "Metric": 1,
          "AutoStartEnabled": false,
          "Shifts": [
            { "Name": "Day", "Start": "08:30:00", "End": "17:00:00", "AutoTriggerEnabled": true }
          ]
        }
        """);

        var legacy = AppSettings.Load(configPath, claudeInstalled: true, geminiInstalled: false);
        Assert.Equal(LlmProvider.Claude, legacy.ActiveProvider);
        Assert.Equal(1800, legacy.RefreshIntervalSeconds);
        Assert.Equal(IconMetric.Session, legacy.Metric);
        Assert.Single(legacy.Shifts);
        Assert.True(legacy.Shifts[0].AutoTriggerGeminiEnabled);

        // Invalid enum / too-low interval / null shifts.
        File.WriteAllText(configPath, """
        {
          "ActiveProvider": 99,
          "RefreshIntervalSeconds": 5,
          "Metric": 42,
          "Shifts": null
        }
        """);

        var sanitized = AppSettings.Load(configPath);
        Assert.Equal(LlmProvider.Claude, sanitized.ActiveProvider);
        Assert.Equal(300, sanitized.RefreshIntervalSeconds);
        Assert.Equal(IconMetric.HigherOfTwo, sanitized.Metric);
        Assert.NotNull(sanitized.Shifts);

        // Corrupt JSON fallback.
        File.WriteAllText(configPath, "{broken");
        var fallback = AppSettings.Load(configPath);
        Assert.Equal(300, fallback.RefreshIntervalSeconds);
        Assert.Equal(2, fallback.Shifts.Count);
    }

    [Fact]
    public void BridgeScriptExtractor_EnsureExtracted_WritesValidScriptAndIsIdempotent()
    {
        string scriptPath = Path.Combine(_tempDir, "statusline-bridge.ps1");

        string? first = BridgeScriptExtractor.EnsureExtracted(scriptPath);
        Assert.Equal(scriptPath, first);
        Assert.True(File.Exists(scriptPath));

        string content = File.ReadAllText(scriptPath);
        Assert.Contains("snapshot.json", content);
        Assert.Contains("rate_limits", content);

        string? second = BridgeScriptExtractor.EnsureExtracted(scriptPath);
        Assert.Equal(scriptPath, second);
        Assert.Equal(content, File.ReadAllText(scriptPath));
    }

    [Theory]
    [InlineData(@"C:\Tools\ClaudeQuotaTracker.exe", "\"C:\\Tools\\ClaudeQuotaTracker.exe\"")]
    [InlineData(@"D:\My Tools\Claude Quota\ClaudeQuotaTracker.exe", "\"D:\\My Tools\\Claude Quota\\ClaudeQuotaTracker.exe\"")]
    public void AutoStartManager_BuildStartupCommand_QuotesExePath(string exePath, string expected)
    {
        Assert.Equal(expected, AutoStartManager.BuildStartupCommand(exePath));
    }

    [Fact]
    public void AppIconResource_ExistsAndHasValidMultiResolutionIcoHeader()
    {
        var asm = typeof(AutoStartManager).Assembly;
        var rm = new System.Resources.ResourceManager(asm.GetName().Name + ".g", asm);
        using Stream? stream = rm.GetStream("assets/app.ico");

        Assert.NotNull(stream);

        using var ms = new MemoryStream();
        stream!.CopyTo(ms);
        byte[] bytes = ms.ToArray();

        // ICO header: reserved=0, type=1, count>=6
        Assert.True(bytes.Length > 100);
        Assert.Equal(0, bytes[0]);
        Assert.Equal(0, bytes[1]);
        Assert.Equal(1, bytes[2]);
        Assert.Equal(0, bytes[3]);
        int frameCount = BitConverter.ToUInt16(bytes, 4);
        Assert.True(frameCount >= 6, $"Expected at least 6 icon frames, found {frameCount}");

        ms.Position = 0;
        using var icon = new System.Drawing.Icon(ms);
        Assert.True(icon.Width > 0 && icon.Height > 0);
    }
}
