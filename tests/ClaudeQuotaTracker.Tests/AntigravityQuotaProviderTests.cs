using System.IO;
using Xunit;

namespace ClaudeQuotaTracker.Tests;

public sealed class AntigravityQuotaProviderTests : IDisposable
{
    private readonly string _tempDir;

    public AntigravityQuotaProviderTests()
    {
        _tempDir = Path.Combine(Path.GetTempPath(), "cqt-agy-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(_tempDir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_tempDir, recursive: true); } catch { }
    }

    [Fact]
    public void ParseUsageResult_ValidDualBucket_ComputesUsedPercentageAndResetsAt()
    {
        const string json = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    {
                      "id": "gemini-weekly",
                      "window": "weekly",
                      "remaining_fraction": 0.7528,
                      "reset_time": "2026-12-21T08:22:38Z"
                    },
                    {
                      "id": "gemini-5h",
                      "window": "5h",
                      "remaining_fraction": 0.9552,
                      "reset_time": "2026-12-16T12:11:45Z"
                    }
                  ]
                },
                {
                  "name": "Claude and GPT models",
                  "buckets": [
                    { "id": "3p-weekly", "window": "weekly", "remaining_fraction": 1 }
                  ]
                }
              ]
            }
          }
        }
        """;

        var now = DateTimeOffset.Parse("2026-12-16T09:00:00Z");
        var result = AntigravityQuotaProvider.ParseUsageResult(json, now);

        Assert.Equal(ProviderErrorKind.None, result.ErrorKind);
        Assert.NotNull(result.Snapshot);
        Assert.Equal(4.48, result.Snapshot!.FiveHour!.UsedPercentage, 2);
        Assert.Equal(DateTimeOffset.Parse("2026-12-16T12:11:45Z"), result.Snapshot.FiveHour.ResetsAt);
        Assert.Equal(24.72, result.Snapshot.SevenDay!.UsedPercentage, 2);
        Assert.Equal(DateTimeOffset.Parse("2026-12-21T08:22:38Z"), result.Snapshot.SevenDay.ResetsAt);
    }

    [Fact]
    public void ParseUsageResult_FullRemainingAndClamping_HandlesNullResetTime()
    {
        const string json = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    { "id": "gemini-5h", "window": "5h", "remaining_fraction": 1.2 },
                    { "id": "gemini-weekly", "window": "weekly", "remaining_fraction": -0.1, "reset_time": "2026-12-21T08:22:38Z" }
                  ]
                }
              ]
            }
          }
        }
        """;

        var result = AntigravityQuotaProvider.ParseUsageResult(json, DateTimeOffset.UtcNow);

        Assert.Equal(ProviderErrorKind.None, result.ErrorKind);
        Assert.Equal(0, result.Snapshot!.FiveHour!.UsedPercentage);
        Assert.Null(result.Snapshot.FiveHour.ResetsAt);
        Assert.Equal(100, result.Snapshot.SevenDay!.UsedPercentage);
    }

    [Fact]
    public void ParseUsageResult_WeeklyOnlyPlan_ReturnsWeeklyWithNullFiveHour()
    {
        const string json = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    { "id": "gemini-weekly", "window": "weekly", "remaining_fraction": 0.4, "reset_time": "2026-12-21T08:22:38Z" }
                  ]
                }
              ]
            }
          }
        }
        """;

        var result = AntigravityQuotaProvider.ParseUsageResult(json, DateTimeOffset.UtcNow);

        Assert.Equal(ProviderErrorKind.None, result.ErrorKind);
        Assert.Null(result.Snapshot!.FiveHour);
        Assert.Equal(60, result.Snapshot.SevenDay!.UsedPercentage, 2);
    }

    [Fact]
    public void ParseUsageResult_WorkspaceEmptyGroups_ReturnsUnsupportedPlan()
    {
        const string json = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": []
            }
          }
        }
        """;

        var result = AntigravityQuotaProvider.ParseUsageResult(json, DateTimeOffset.UtcNow);

        Assert.Null(result.Snapshot);
        Assert.Equal(ProviderErrorKind.UnsupportedPlan, result.ErrorKind);
    }

    [Theory]
    [InlineData("", ProviderErrorKind.ParseError)]
    [InlineData("{not-json", ProviderErrorKind.ParseError)]
    [InlineData("{\"status\":\"ERROR\",\"response\":\"Please run agy login\"}", ProviderErrorKind.NotLoggedIn)]
    [InlineData("{\"status\":\"ERROR\",\"response\":\"unknown failure\"}", ProviderErrorKind.ParseError)]
    public void ParseUsageResult_ErrorAndMalformedPayloads_ClassifyCorrectly(string json, ProviderErrorKind expected)
    {
        var result = AntigravityQuotaProvider.ParseUsageResult(json, DateTimeOffset.UtcNow);
        Assert.Null(result.Snapshot);
        Assert.Equal(expected, result.ErrorKind);
    }

    [Fact]
    public async Task RefreshNowAsync_MissingCli_SetsCliNotInstalledWithoutRunningCommand()
    {
        int invocations = 0;
        string cachePath = Path.Combine(_tempDir, "snapshot-gemini.json");

        using var provider = new AntigravityQuotaProvider(
            300,
            cachePath,
            () => null,
            (_, _) =>
            {
                invocations++;
                return Task.FromResult(new CliCommandResult(0, string.Empty, string.Empty, false, false));
            },
            startTimer: false);

        await provider.RefreshNowAsync();

        Assert.Equal(0, invocations);
        Assert.Equal(ProviderErrorKind.CliNotInstalled, provider.ErrorKind);
        Assert.Null(provider.Current);
    }

    [Fact]
    public async Task RefreshNowAsync_NotLoggedInAndTimeoutAndFailure_PreservesCachedSnapshot()
    {
        string cachePath = Path.Combine(_tempDir, "snapshot-gemini.json");
        const string validJson = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini Models",
                  "buckets": [
                    { "id": "gemini-5h", "window": "5h", "remaining_fraction": 0.8, "reset_time": "2026-12-16T12:11:45Z" }
                  ]
                }
              ]
            }
          }
        }
        """;

        int mode = 0;
        using var provider = new AntigravityQuotaProvider(
            300,
            cachePath,
            () => @"C:\fake\agy.exe",
            (_, _) => Task.FromResult(mode switch
            {
                0 => new CliCommandResult(0, validJson, string.Empty, false, false),
                1 => new CliCommandResult(1, string.Empty, "Error: not logged in. Run agy login.", false, false),
                2 => new CliCommandResult(-1, string.Empty, string.Empty, true, false),
                _ => new CliCommandResult(1, string.Empty, "network error", false, false)
            }),
            startTimer: false);

        await provider.RefreshNowAsync();
        Assert.Equal(ProviderErrorKind.None, provider.ErrorKind);
        Assert.Equal(20, provider.Current!.FiveHour!.UsedPercentage, 2);

        // Cache persistence check
        Assert.True(File.Exists(cachePath));

        mode = 1;
        await provider.RefreshNowAsync();
        Assert.Equal(ProviderErrorKind.NotLoggedIn, provider.ErrorKind);
        Assert.Equal(20, provider.Current!.FiveHour!.UsedPercentage, 2);

        mode = 2;
        await provider.RefreshNowAsync();
        Assert.Equal(ProviderErrorKind.Timeout, provider.ErrorKind);
        Assert.Equal(20, provider.Current!.FiveHour!.UsedPercentage, 2);

        mode = 3;
        await provider.RefreshNowAsync();
        Assert.Equal(ProviderErrorKind.CommandFailed, provider.ErrorKind);
        Assert.Equal(20, provider.Current!.FiveHour!.UsedPercentage, 2);

        // Reload cache in a new instance
        using var reloaded = new AntigravityQuotaProvider(
            300,
            cachePath,
            () => @"C:\fake\agy.exe",
            (_, _) => Task.FromResult(new CliCommandResult(0, string.Empty, string.Empty, false, false)),
            startTimer: false);
        Assert.NotNull(reloaded.Current);
        Assert.Equal(20, reloaded.Current!.FiveHour!.UsedPercentage, 2);
    }

    [Fact]
    public async Task RefreshNowAsync_SingleFlightAndDisposeWhileInFlight_AreSafe()
    {
        string cachePath = Path.Combine(_tempDir, "snapshot-gemini.json");
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource<CliCommandResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        int invocations = 0;

        var provider = new AntigravityQuotaProvider(
            300,
            cachePath,
            () => @"C:\fake\agy.exe",
            async (_, _) =>
            {
                Interlocked.Increment(ref invocations);
                started.TrySetResult();
                return await release.Task.ConfigureAwait(false);
            },
            startTimer: false);

        Task first = provider.RefreshNowAsync();
        await started.Task;
        Task second = provider.RefreshNowAsync();

        await second;
        Assert.Equal(1, invocations);

        // Dispose while the first call is still running, then unblock the command.
        provider.Dispose();
        release.SetResult(new CliCommandResult(1, string.Empty, "aborted", false, false));

        await first;
    }

    [Fact]
    public void BuildUsageStartInfo_DisablesAutoUpdaterAndHidesWindow()
    {
        var exePsi = AntigravityQuotaProvider.BuildUsageStartInfo(@"C:\Users\u\AppData\Local\agy\bin\agy.exe");
        Assert.False(exePsi.UseShellExecute);
        Assert.True(exePsi.CreateNoWindow);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Hidden, exePsi.WindowStyle);
        Assert.Equal(@"C:\Users\u\AppData\Local\agy\bin\agy.exe", exePsi.FileName);
        Assert.Equal("usage --json", exePsi.Arguments);
        Assert.Equal("true", exePsi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]);

        var cmdPsi = AntigravityQuotaProvider.BuildUsageStartInfo(@"C:\Tools\agy.cmd");
        Assert.False(cmdPsi.UseShellExecute);
        Assert.True(cmdPsi.CreateNoWindow);
        Assert.Equal(System.Diagnostics.ProcessWindowStyle.Hidden, cmdPsi.WindowStyle);
        Assert.Equal("cmd.exe", cmdPsi.FileName);
        Assert.Contains("agy.cmd", cmdPsi.Arguments);
        Assert.Equal("true", cmdPsi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"]);
    }
}
