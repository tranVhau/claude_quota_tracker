using Xunit;

namespace ClaudeQuotaTracker.Tests;

public sealed class TriggerSchedulerAndUiFormatTests
{
    [Fact]
    public void TriggerScheduler_Calculate_HandlesDayOvernightAndExactMultiples()
    {
        var day = TriggerScheduler.Calculate(new TimeSpan(9, 0, 0), new TimeSpan(17, 30, 0));
        Assert.Equal(new TimeSpan(7, 20, 0), day.triggerTime);
        Assert.Equal(3, day.sessions);

        var overnight = TriggerScheduler.Calculate(new TimeSpan(22, 0, 0), new TimeSpan(2, 0, 0));
        Assert.Equal(new TimeSpan(20, 50, 0), overnight.triggerTime);
        Assert.Equal(2, overnight.sessions);

        var exact = TriggerScheduler.Calculate(new TimeSpan(9, 0, 0), new TimeSpan(14, 0, 0));
        Assert.Null(exact.triggerTime);
        Assert.Equal(2, exact.sessions);
    }

    [Fact]
    public void TriggerScheduler_ShouldRegisterAndBuildCreateArguments_CoversMissingAndCmdClis()
    {
        var shift = new ShiftConfig
        {
            Name = "Morning",
            Start = new TimeSpan(9, 0, 0),
            End = new TimeSpan(17, 30, 0),
            AutoTriggerEnabled = true,
            AutoTriggerGeminiEnabled = true
        };

        Assert.False(TriggerScheduler.ShouldRegister(shift, LlmProvider.Claude, null));
        Assert.False(TriggerScheduler.ShouldRegister(shift, LlmProvider.Gemini, ""));
        Assert.True(TriggerScheduler.ShouldRegister(shift, LlmProvider.Gemini, @"C:\Program Files\agy\agy.exe"));

        Assert.Equal("ClaudeQuotaTracker_Morning", TriggerScheduler.TaskNameFor("Morning", LlmProvider.Claude));
        Assert.Equal("ClaudeQuotaTracker_Gemini_Morning", TriggerScheduler.TaskNameFor("Morning", LlmProvider.Gemini));

        string geminiArgs = TriggerScheduler.BuildCreateArguments(
            "ClaudeQuotaTracker_Gemini_Morning",
            @"C:\Program Files\ClaudeQuotaTracker\ClaudeQuotaTracker.exe",
            LlmProvider.Gemini,
            new TimeSpan(7, 20, 0));
        Assert.Contains("/TN \"ClaudeQuotaTracker_Gemini_Morning\"", geminiArgs);
        Assert.Contains("/ST 07:20", geminiArgs);
        Assert.Contains("\"\\\"C:\\Program Files\\ClaudeQuotaTracker\\ClaudeQuotaTracker.exe\\\" --trigger gemini\"", geminiArgs);

        string claudeArgs = TriggerScheduler.BuildCreateArguments(
            "ClaudeQuotaTracker_Morning",
            @"C:\Tools\ClaudeQuotaTracker.exe",
            LlmProvider.Claude,
            new TimeSpan(7, 20, 0));
        Assert.Contains("\"\\\"C:\\Tools\\ClaudeQuotaTracker.exe\\\" --trigger claude\"", claudeArgs);
    }

    [Theory]
    [InlineData(new[] { "--trigger", "claude" }, true, LlmProvider.Claude)]
    [InlineData(new[] { "--TRIGGER", "GEMINI" }, true, LlmProvider.Gemini)]
    [InlineData(new[] { "--trigger", "agy" }, true, LlmProvider.Gemini)]
    [InlineData(new[] { "--trigger" }, false, LlmProvider.Claude)]
    [InlineData(new[] { "--trigger", "unknown" }, false, LlmProvider.Claude)]
    [InlineData(new[] { "claude" }, false, LlmProvider.Claude)]
    public void TriggerScheduler_TryParseTriggerArgs_HandlesValidAndInvalidArgs(
        string[] args,
        bool expectedParsed,
        LlmProvider expectedProvider)
    {
        bool parsed = TriggerScheduler.TryParseTriggerArgs(args, out LlmProvider provider);
        Assert.Equal(expectedParsed, parsed);
        if (expectedParsed)
            Assert.Equal(expectedProvider, provider);
    }

    [Fact]
    public void TriggerScheduler_BuildCliTriggerStartInfo_ConfiguresHiddenNoWindowForExeAndCmd()
    {
        var exePsi = TriggerScheduler.BuildCliTriggerStartInfo(@"C:\Users\u\AppData\Local\agy\bin\agy.exe");
        Assert.False(exePsi.UseShellExecute);
        Assert.True(exePsi.CreateNoWindow);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Hidden, exePsi.WindowStyle);
        Assert.True(exePsi.RedirectStandardInput);
        Assert.Equal(@"C:\Users\u\AppData\Local\agy\bin\agy.exe", exePsi.FileName);
        Assert.Equal("-p \".\"", exePsi.Arguments);
        Assert.Equal("true", exePsi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]);
        Assert.Equal("1", exePsi.Environment["DISABLE_AUTOUPDATER"]);

        var cmdPsi = TriggerScheduler.BuildCliTriggerStartInfo(@"C:\Users\u\AppData\Roaming\npm\claude.cmd");
        Assert.False(cmdPsi.UseShellExecute);
        Assert.True(cmdPsi.CreateNoWindow);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Hidden, cmdPsi.WindowStyle);
        Assert.Equal("cmd.exe", cmdPsi.FileName);
        Assert.Contains("claude.cmd", cmdPsi.Arguments);
        Assert.Equal("true", cmdPsi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]);
        Assert.Equal("1", cmdPsi.Environment["DISABLE_AUTOUPDATER"]);
    }

    [Theory]
    [InlineData(LlmProvider.Claude, false, ProviderErrorKind.CliNotInstalled, "Claude Code CLI not found")]
    [InlineData(LlmProvider.Gemini, false, ProviderErrorKind.CliNotInstalled, "Antigravity CLI (agy) not found")]
    [InlineData(LlmProvider.Gemini, true, ProviderErrorKind.None, "Fetching Antigravity usage\u2026")]
    [InlineData(LlmProvider.Gemini, false, ProviderErrorKind.NotLoggedIn, "Not signed in \u2014 run 'agy login'")]
    [InlineData(LlmProvider.Gemini, false, ProviderErrorKind.Timeout, "Timed out \u2014 check connection")]
    [InlineData(LlmProvider.Gemini, false, ProviderErrorKind.UnsupportedPlan, "No 5h/weekly quota for this plan")]
    [InlineData(LlmProvider.Gemini, false, ProviderErrorKind.CommandFailed, "Unable to fetch \u2014 retry later")]
    [InlineData(LlmProvider.Gemini, false, ProviderErrorKind.None, "No data yet")]
    public void PopupFormatStatusText_WithoutSnapshot_MatchesExpectedMessage(
        LlmProvider provider,
        bool isRefreshing,
        ProviderErrorKind errorKind,
        string expected)
    {
        string text = PopupWindow.FormatStatusText(provider, null, isRefreshing, errorKind, DateTimeOffset.UtcNow);
        Assert.Equal(expected, text);
    }

    [Fact]
    public void PopupFormatStatusText_WithCachedSnapshot_PreservesAgeAndAddsSuffix()
    {
        var now = DateTimeOffset.Parse("2026-12-16T10:00:00Z");
        var snap = new SnapshotData { UpdatedAt = now.AddMinutes(-12) };

        Assert.Equal(
            "Updated 12 min ago",
            PopupWindow.FormatStatusText(LlmProvider.Gemini, snap, false, ProviderErrorKind.None, now));
        Assert.Equal(
            "Updated 12 min ago \u00b7 timed out",
            PopupWindow.FormatStatusText(LlmProvider.Gemini, snap, false, ProviderErrorKind.Timeout, now));
        Assert.Equal(
            "Updated 12 min ago \u00b7 refreshing\u2026",
            PopupWindow.FormatStatusText(LlmProvider.Gemini, snap, true, ProviderErrorKind.None, now));
    }

    [Fact]
    public void PopupFormatAgoAndCountdown_FormatAllRangesCorrectly()
    {
        var now = DateTimeOffset.Parse("2026-12-16T10:00:00Z");

        Assert.Equal("just now", PopupWindow.FormatAgo(now.AddSeconds(5), now));
        Assert.Equal("just now", PopupWindow.FormatAgo(now.AddSeconds(-30), now));
        Assert.Equal("15 min ago", PopupWindow.FormatAgo(now.AddMinutes(-15), now));
        Assert.Equal("3h ago", PopupWindow.FormatAgo(now.AddHours(-3), now));
        Assert.Equal("2d ago", PopupWindow.FormatAgo(now.AddDays(-2), now));

        Assert.Equal("\u2014", PopupWindow.FormatCountdown(null, LlmProvider.Gemini, now));
        Assert.Equal("Reset pending \u2014 refresh to update", PopupWindow.FormatCountdown(now.AddMinutes(-1), LlmProvider.Gemini, now));
        Assert.Equal("Reset pending \u2014 open Claude Code to refresh", PopupWindow.FormatCountdown(now.AddMinutes(-1), LlmProvider.Claude, now));
        Assert.Equal("Resets in 2h 30m", PopupWindow.FormatCountdown(now.AddHours(2).AddMinutes(30), LlmProvider.Gemini, now));
        Assert.Equal("Resets in 3d 4h", PopupWindow.FormatCountdown(now.AddDays(3).AddHours(4), LlmProvider.Gemini, now));
    }

    [Fact]
    public void TrayIconManager_FormatTooltip_HandlesAllStatesAndNeverExceeds63Chars()
    {
        var snap = new SnapshotData
        {
            UpdatedAt = DateTimeOffset.UtcNow,
            FiveHour = new RateWindow { UsedPercentage = 100 },
            SevenDay = new RateWindow { UsedPercentage = 100 }
        };

        string[] samples =
        [
            TrayIconManager.FormatTooltip(LlmProvider.Claude, null, stale: true, installed: false),
            TrayIconManager.FormatTooltip(LlmProvider.Gemini, null, stale: true, installed: false),
            TrayIconManager.FormatTooltip(LlmProvider.Claude, null, stale: true, installed: true),
            TrayIconManager.FormatTooltip(LlmProvider.Gemini, null, stale: true, installed: true),
            TrayIconManager.FormatTooltip(LlmProvider.Claude, snap, stale: false, installed: true),
            TrayIconManager.FormatTooltip(LlmProvider.Gemini, snap, stale: false, installed: true)
        ];

        Assert.Equal("Claude \u2014 CLI not installed", samples[0]);
        Assert.Equal("Gemini (AGY) \u2014 CLI not installed", samples[1]);
        Assert.Equal("Claude quota \u2014 no recent data", samples[2]);
        Assert.Equal("Gemini (AGY) \u2014 no recent data", samples[3]);
        Assert.All(samples, s => Assert.True(s.Length <= 63, $"Tooltip too long ({s.Length}): {s}"));
    }

    [Fact]
    public void QuotaPalette_ThemeBrushes_ReturnsDistinctClaudeAndGeminiPalettes()
    {
        var claude = QuotaPalette.ThemeBrushes(LlmProvider.Claude);
        var gemini = QuotaPalette.ThemeBrushes(LlmProvider.Gemini);

        static System.Windows.Media.Color ColorOf(System.Windows.Media.Brush brush) =>
            ((System.Windows.Media.SolidColorBrush)brush).Color;

        Assert.Equal(System.Windows.Media.Color.FromRgb(0xD9, 0x77, 0x57), ColorOf(claude.Accent));
        Assert.Equal(System.Windows.Media.Color.FromRgb(0xE2, 0x8A, 0x6C), ColorOf(claude.Hover));
        Assert.Equal(System.Windows.Media.Color.FromRgb(0xC2, 0x64, 0x3F), ColorOf(claude.Pressed));

        Assert.Equal(System.Windows.Media.Color.FromRgb(0x4E, 0x8F, 0xF7), ColorOf(gemini.Accent));
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x6A, 0xA2, 0xFA), ColorOf(gemini.Hover));
        Assert.Equal(System.Windows.Media.Color.FromRgb(0x38, 0x75, 0xDB), ColorOf(gemini.Pressed));

        // Safe no-op when Application.Current is null in headless unit tests.
        QuotaPalette.ApplyAppTheme(LlmProvider.Gemini);
        QuotaPalette.ApplyAppTheme(LlmProvider.Claude);
    }
}
