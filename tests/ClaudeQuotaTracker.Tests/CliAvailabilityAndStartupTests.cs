using System.IO;
using Xunit;

namespace ClaudeQuotaTracker.Tests;

public sealed class CliAvailabilityAndStartupTests : IDisposable
{
    private readonly string _tempDir;

    public CliAvailabilityAndStartupTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "cqt-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void TryResolveCliPath_NeitherInstalled_ReturnsNullForBoth()
    {
        bool NeverExists(string _) => false;

        string? claude = LlmProviderInfo.TryResolveCliPath(
            LlmProvider.Claude,
            @"C:\Windows\System32;C:\Tools",
            NeverExists,
            @"C:\Users\u\AppData\Local",
            @"C:\Users\u",
            @"C:\Users\u\AppData\Roaming");

        string? gemini = LlmProviderInfo.TryResolveCliPath(
            LlmProvider.Gemini,
            @"C:\Windows\System32;C:\Tools",
            NeverExists,
            @"C:\Users\u\AppData\Local",
            @"C:\Users\u",
            @"C:\Users\u\AppData\Roaming");

        Assert.Null(claude);
        Assert.Null(gemini);
    }

    [Fact]
    public void TryResolveCliPath_ClaudeNpmCmdAndQuotedPath_ResolvesCorrectly()
    {
        string npmCmd = Path.Combine(@"C:\Users\u\AppData\Roaming\npm", "claude.cmd");
        string? claude = LlmProviderInfo.TryResolveCliPath(
            LlmProvider.Claude,
            "\"C:\\Tools\\Custom\";C:\\Windows\\System32",
            path => string.Equals(path, npmCmd, StringComparison.OrdinalIgnoreCase),
            @"C:\Users\u\AppData\Local",
            @"C:\Users\u",
            @"C:\Users\u\AppData\Roaming");

        string quotedAgyDir = @"C:\Program Files\Antigravity";
        string quotedAgyExe = Path.Combine(quotedAgyDir, "agy.exe");
        string? gemini = LlmProviderInfo.TryResolveCliPath(
            LlmProvider.Gemini,
            $"\"{quotedAgyDir}\";C:\\Windows\\System32",
            path => string.Equals(path, quotedAgyExe, StringComparison.OrdinalIgnoreCase));

        Assert.Equal(npmCmd, claude);
        Assert.Equal(quotedAgyExe, gemini);
    }

    [Fact]
    public void TryResolveCliPath_OnlyGeminiFallbackInstalled_ResolvesOnlyGemini()
    {
        string agyFallback = Path.Combine(@"C:\Users\u\AppData\Local", "agy", "bin", "agy.exe");
        bool OnlyAgy(string p) => string.Equals(p, agyFallback, StringComparison.OrdinalIgnoreCase);

        Assert.Null(LlmProviderInfo.TryResolveCliPath(
            LlmProvider.Claude, string.Empty, OnlyAgy,
            @"C:\Users\u\AppData\Local", @"C:\Users\u", @"C:\Users\u\AppData\Roaming"));

        Assert.Equal(agyFallback, LlmProviderInfo.TryResolveCliPath(
            LlmProvider.Gemini, string.Empty, OnlyAgy,
            @"C:\Users\u\AppData\Local", @"C:\Users\u", @"C:\Users\u\AppData\Roaming"));
    }

    [Theory]
    [InlineData(false, false, LlmProvider.Claude)]
    [InlineData(true, false, LlmProvider.Claude)]
    [InlineData(false, true, LlmProvider.Gemini)]
    [InlineData(true, true, LlmProvider.Claude)]
    public void AppSettingsLoad_FreshInstall_DefaultsProviderBasedOnInstalledClis(
        bool claudeInstalled,
        bool geminiInstalled,
        LlmProvider expectedProvider)
    {
        string configPath = Path.Combine(_tempDir, "config.json");
        var settings = AppSettings.Load(configPath, claudeInstalled, geminiInstalled);

        Assert.Equal(expectedProvider, settings.ActiveProvider);
    }

    [Fact]
    public void QuotaHub_MissingClaudeAndLateInstall_UpdatesAfterRefreshAll()
    {
        string configPath = Path.Combine(_tempDir, "config.json");
        string snapshotPath = Path.Combine(_tempDir, "snapshot.json");
        string cachePath = Path.Combine(_tempDir, "snapshot-gemini.json");

        bool claudeInstalled = false;
        bool geminiInstalled = false;

        var settings = AppSettings.Load(configPath, claudeInstalled, geminiInstalled);
        using var store = new SnapshotStore(snapshotPath);
        using var gemini = new AntigravityQuotaProvider(
            300,
            cachePath,
            () => null,
            (_, _) => Task.FromResult(new CliCommandResult(0, string.Empty, string.Empty, false, false)),
            startTimer: false);

        using var hub = new QuotaHub(
            store,
            gemini,
            settings,
            p => p == LlmProvider.Claude ? claudeInstalled : geminiInstalled);

        Assert.False(hub.IsInstalled(LlmProvider.Claude));
        Assert.False(hub.IsInstalled(LlmProvider.Gemini));
        Assert.Equal(ProviderErrorKind.CliNotInstalled, hub.ActiveErrorKind);

        hub.SetActiveProvider(LlmProvider.Gemini);
        Assert.Equal(LlmProvider.Gemini, hub.ActiveProvider);
        Assert.Equal(ProviderErrorKind.CliNotInstalled, hub.ActiveErrorKind);

        // Simulate user installing Claude Code while the tray app is running.
        claudeInstalled = true;
        int stateEvents = 0;
        hub.StateChanged += (_, _) => stateEvents++;

        hub.SetActiveProvider(LlmProvider.Claude);
        hub.RefreshAll();

        Assert.True(hub.IsInstalled(LlmProvider.Claude));
        Assert.Equal(ProviderErrorKind.None, hub.ActiveErrorKind);
        Assert.True(stateEvents >= 1);
    }
}
