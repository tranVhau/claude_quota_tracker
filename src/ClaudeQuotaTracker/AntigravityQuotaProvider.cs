using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace ClaudeQuotaTracker;

public enum ProviderErrorKind
{
    None,
    CliNotInstalled,
    NotLoggedIn,
    Timeout,
    UnsupportedPlan,
    CommandFailed,
    ParseError
}

internal readonly record struct CliCommandResult(
    int ExitCode,
    string Stdout,
    string Stderr,
    bool TimedOut,
    bool NotFound);

internal readonly record struct UsageParseResult(
    SnapshotData? Snapshot,
    ProviderErrorKind ErrorKind,
    string? ErrorMessage);

/// <summary>
/// Polls `agy usage --json` periodically and caches the latest Gemini quota
/// snapshot to %AppData%\ClaudeQuotaTracker\snapshot-gemini.json.
/// </summary>
public sealed class AntigravityQuotaProvider : IDisposable
{
    private const int MinIntervalSeconds = 60;
    private static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(20);

    private readonly string _cachePath;
    private readonly Func<string?> _resolveCliPath;
    private readonly Func<string, CancellationToken, Task<CliCommandResult>> _runCommandAsync;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly CancellationTokenSource _disposeCts = new();
    private readonly System.Threading.Timer? _timer;
    private volatile bool _disposed;

    public SnapshotData? Current { get; private set; }
    public bool IsRefreshing { get; private set; }
    public ProviderErrorKind ErrorKind { get; private set; }
    public string? LastError { get; private set; }

    public event EventHandler<SnapshotData?>? SnapshotChanged;
    public event EventHandler? RefreshStateChanged;

    public AntigravityQuotaProvider(int refreshIntervalSeconds)
        : this(
            refreshIntervalSeconds,
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "ClaudeQuotaTracker",
                "snapshot-gemini.json"),
            () => LlmProviderInfo.TryResolveCliPath(LlmProvider.Gemini),
            RunProcessAsync,
            startTimer: true)
    {
    }

    internal AntigravityQuotaProvider(
        int refreshIntervalSeconds,
        string cachePath,
        Func<string?> resolveCliPath,
        Func<string, CancellationToken, Task<CliCommandResult>> runCommandAsync,
        bool startTimer = true)
    {
        _cachePath = cachePath;
        _resolveCliPath = resolveCliPath;
        _runCommandAsync = runCommandAsync;

        string? dir = Path.GetDirectoryName(_cachePath);
        if (!string.IsNullOrEmpty(dir))
            Directory.CreateDirectory(dir);

        LoadCache();

        if (startTimer)
        {
            int intervalSeconds = Math.Max(MinIntervalSeconds, refreshIntervalSeconds);
            _timer = new System.Threading.Timer(
                _ => _ = RefreshNowAsync(),
                null,
                TimeSpan.Zero,
                TimeSpan.FromSeconds(intervalSeconds));
        }
    }

    public void UpdateInterval(int refreshIntervalSeconds)
    {
        if (_disposed || _timer is null) return;

        int intervalSeconds = Math.Max(MinIntervalSeconds, refreshIntervalSeconds);
        try
        {
            _timer.Change(TimeSpan.FromSeconds(intervalSeconds), TimeSpan.FromSeconds(intervalSeconds));
        }
        catch (ObjectDisposedException)
        {
        }
    }

    public async Task RefreshNowAsync()
    {
        if (_disposed) return;

        bool acquired;
        try
        {
            acquired = await _gate.WaitAsync(0).ConfigureAwait(false);
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        if (!acquired) return;

        try
        {
            if (_disposed) return;

            string? exePath = _resolveCliPath();
            if (string.IsNullOrWhiteSpace(exePath))
            {
                ErrorKind = ProviderErrorKind.CliNotInstalled;
                LastError = "Antigravity CLI (agy) not installed";
                RefreshStateChanged?.Invoke(this, EventArgs.Empty);
                return;
            }

            IsRefreshing = true;
            RefreshStateChanged?.Invoke(this, EventArgs.Empty);

            CancellationTokenSource? timeoutCts = null;
            try
            {
                timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(_disposeCts.Token);
                timeoutCts.CancelAfter(CommandTimeout);
            }
            catch (ObjectDisposedException)
            {
                return;
            }

            CliCommandResult result;
            using (timeoutCts)
            {
                result = await _runCommandAsync(exePath, timeoutCts.Token).ConfigureAwait(false);
            }

            if (_disposed) return;

            if (result.NotFound)
            {
                ErrorKind = ProviderErrorKind.CliNotInstalled;
                LastError = "Antigravity CLI (agy) not installed";
                return;
            }

            if (result.TimedOut)
            {
                ErrorKind = ProviderErrorKind.Timeout;
                LastError = "agy usage timed out";
                return;
            }

            if (result.ExitCode != 0)
            {
                ErrorKind = ClassifyFailure(result.Stderr, result.Stdout);
                LastError = !string.IsNullOrWhiteSpace(result.Stderr)
                    ? result.Stderr.Trim()
                    : !string.IsNullOrWhiteSpace(result.Stdout)
                        ? result.Stdout.Trim()
                        : $"agy usage exited with code {result.ExitCode}";
                return;
            }

            UsageParseResult parsed = ParseUsageResult(result.Stdout, DateTimeOffset.UtcNow);
            if (parsed.Snapshot is null)
            {
                ErrorKind = parsed.ErrorKind;
                LastError = parsed.ErrorMessage ?? "Unexpected agy usage response";
                return;
            }

            Current = parsed.Snapshot;
            ErrorKind = ProviderErrorKind.None;
            LastError = null;
            SaveCache(parsed.Snapshot);
            SnapshotChanged?.Invoke(this, parsed.Snapshot);
        }
        catch (OperationCanceledException) when (_disposed)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            if (!_disposed)
            {
                ErrorKind = ProviderErrorKind.CommandFailed;
                LastError = ex.Message;
            }
        }
        finally
        {
            IsRefreshing = false;
            if (!_disposed)
                RefreshStateChanged?.Invoke(this, EventArgs.Empty);

            try
            {
                _gate.Release();
            }
            catch (ObjectDisposedException)
            {
            }
        }
    }

    internal static ProcessStartInfo BuildUsageStartInfo(string exePath)
    {
        bool isBatch = exePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                       exePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var psi = isBatch
            ? new ProcessStartInfo("cmd.exe", $"/c \"\"{exePath}\" usage --json\"")
            : new ProcessStartInfo(exePath, "usage --json");

        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WindowStyle = ProcessWindowStyle.Hidden;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.StandardOutputEncoding = Encoding.UTF8;
        psi.StandardErrorEncoding = Encoding.UTF8;
        psi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        return psi;
    }

    private static async Task<CliCommandResult> RunProcessAsync(string exePath, CancellationToken ct)
    {
        var psi = BuildUsageStartInfo(exePath);

        Process? process;
        try
        {
            process = Process.Start(psi);
        }
        catch (Win32Exception ex)
        {
            return new CliCommandResult(-1, string.Empty, ex.Message, TimedOut: false, NotFound: true);
        }

        if (process is null)
            return new CliCommandResult(-1, string.Empty, "Unable to start agy CLI", TimedOut: false, NotFound: false);

        using (process)
        {
            // Drain stdout and stderr before WaitForExitAsync to avoid pipe buffer deadlocks.
            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();

            try
            {
                await process.WaitForExitAsync(ct).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                TryKillProcessTree(process);
                return new CliCommandResult(-1, string.Empty, string.Empty, TimedOut: true, NotFound: false);
            }

            string stdout = await stdoutTask.ConfigureAwait(false);
            string stderr = await stderrTask.ConfigureAwait(false);
            return new CliCommandResult(process.ExitCode, stdout, stderr, TimedOut: false, NotFound: false);
        }
    }

    internal static ProviderErrorKind ClassifyFailure(string? stderr, string? stdout)
    {
        string combined = $"{stderr}\n{stdout}";
        return IsAuthErrorText(combined)
            ? ProviderErrorKind.NotLoggedIn
            : ProviderErrorKind.CommandFailed;
    }

    private static bool IsAuthErrorText(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return false;

        return text.Contains("login", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("sign in", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("not logged in", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("unauthorized", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("unauthenticated", StringComparison.OrdinalIgnoreCase) ||
               text.Contains("authenticate", StringComparison.OrdinalIgnoreCase);
    }

    internal static SnapshotData? ParseUsageJson(string json, DateTimeOffset now) =>
        ParseUsageResult(json, now).Snapshot;

    internal static UsageParseResult ParseUsageResult(string json, DateTimeOffset now)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new UsageParseResult(null, ProviderErrorKind.ParseError, "Empty agy usage response");

        try
        {
            using var doc = JsonDocument.Parse(json.Trim());
            JsonElement root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
                return new UsageParseResult(null, ProviderErrorKind.ParseError, "Unexpected agy usage response");

            if (!root.TryGetProperty("status", out var statusEl) ||
                statusEl.ValueKind != JsonValueKind.String ||
                !string.Equals(statusEl.GetString(), "SUCCESS", StringComparison.OrdinalIgnoreCase))
            {
                string? status = statusEl.ValueKind == JsonValueKind.String ? statusEl.GetString() : null;
                string? detail = root.TryGetProperty("response", out var respEl) && respEl.ValueKind == JsonValueKind.String
                    ? respEl.GetString()
                    : null;

                if (IsAuthErrorText(detail) || IsAuthErrorText(status))
                    return new UsageParseResult(null, ProviderErrorKind.NotLoggedIn, detail ?? "Not signed in to Antigravity");

                return new UsageParseResult(null, ProviderErrorKind.ParseError, detail ?? $"agy usage status: {status ?? "unknown"}");
            }

            if (!root.TryGetProperty("command", out var commandEl) ||
                !commandEl.TryGetProperty("data", out var dataEl) ||
                !dataEl.TryGetProperty("groups", out var groupsEl) ||
                groupsEl.ValueKind != JsonValueKind.Array ||
                groupsEl.GetArrayLength() == 0)
            {
                return new UsageParseResult(null, ProviderErrorKind.UnsupportedPlan, "No 5h/weekly quota for this plan");
            }

            JsonElement? targetGroup = null;
            JsonElement? firstGroup = null;

            foreach (JsonElement group in groupsEl.EnumerateArray())
            {
                if (group.ValueKind != JsonValueKind.Object) continue;
                firstGroup ??= group;

                bool nameMatches = group.TryGetProperty("name", out var nameEl) &&
                    nameEl.ValueKind == JsonValueKind.String &&
                    (nameEl.GetString()?.Contains("gemini", StringComparison.OrdinalIgnoreCase) ?? false);

                bool bucketIdMatches = false;
                if (group.TryGetProperty("buckets", out var groupBuckets) &&
                    groupBuckets.ValueKind == JsonValueKind.Array)
                {
                    foreach (JsonElement bucket in groupBuckets.EnumerateArray())
                    {
                        if (bucket.TryGetProperty("id", out var idEl) &&
                            idEl.ValueKind == JsonValueKind.String &&
                            (idEl.GetString()?.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase) ?? false))
                        {
                            bucketIdMatches = true;
                            break;
                        }
                    }
                }

                if (nameMatches || bucketIdMatches)
                {
                    targetGroup = group;
                    break;
                }
            }

            JsonElement? selectedGroup = targetGroup ?? firstGroup;
            if (selectedGroup is null ||
                !selectedGroup.Value.TryGetProperty("buckets", out var bucketsEl) ||
                bucketsEl.ValueKind != JsonValueKind.Array)
            {
                return new UsageParseResult(null, ProviderErrorKind.UnsupportedPlan, "No 5h/weekly quota for this plan");
            }

            RateWindow? fiveHour = null;
            RateWindow? sevenDay = null;

            foreach (JsonElement bucket in bucketsEl.EnumerateArray())
            {
                if (bucket.ValueKind != JsonValueKind.Object) continue;

                string? window = bucket.TryGetProperty("window", out var windowEl) && windowEl.ValueKind == JsonValueKind.String
                    ? windowEl.GetString()
                    : null;
                string? id = bucket.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
                    ? idEl.GetString()
                    : null;

                bool isFiveHour = string.Equals(window, "5h", StringComparison.OrdinalIgnoreCase) ||
                                  (id?.EndsWith("-5h", StringComparison.OrdinalIgnoreCase) ?? false);
                bool isWeekly = string.Equals(window, "weekly", StringComparison.OrdinalIgnoreCase) ||
                                (id?.EndsWith("-weekly", StringComparison.OrdinalIgnoreCase) ?? false);

                if (!isFiveHour && !isWeekly) continue;

                if (!bucket.TryGetProperty("remaining_fraction", out var fracEl) ||
                    fracEl.ValueKind != JsonValueKind.Number ||
                    !fracEl.TryGetDouble(out double remainingFraction))
                {
                    continue;
                }

                double usedPercentage = Math.Clamp((1.0 - remainingFraction) * 100.0, 0.0, 100.0);

                DateTimeOffset? resetsAt = null;
                if (bucket.TryGetProperty("reset_time", out var resetEl) &&
                    resetEl.ValueKind == JsonValueKind.String &&
                    DateTimeOffset.TryParse(
                        resetEl.GetString(),
                        CultureInfo.InvariantCulture,
                        DateTimeStyles.RoundtripKind,
                        out DateTimeOffset parsedReset))
                {
                    resetsAt = parsedReset;
                }

                var rateWindow = new RateWindow
                {
                    UsedPercentage = usedPercentage,
                    ResetsAt = resetsAt
                };

                if (isFiveHour) fiveHour = rateWindow;
                else if (isWeekly) sevenDay = rateWindow;
            }

            if (fiveHour is null && sevenDay is null)
                return new UsageParseResult(null, ProviderErrorKind.UnsupportedPlan, "No 5h/weekly quota for this plan");

            var snapshot = new SnapshotData
            {
                UpdatedAt = now,
                FiveHour = fiveHour,
                SevenDay = sevenDay
            };
            return new UsageParseResult(snapshot, ProviderErrorKind.None, null);
        }
        catch (JsonException)
        {
            return new UsageParseResult(null, ProviderErrorKind.ParseError, "Invalid JSON from agy usage");
        }
    }

    private void LoadCache()
    {
        try
        {
            if (!File.Exists(_cachePath)) return;
            using var stream = new FileStream(_cachePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            Current = JsonSerializer.Deserialize<SnapshotData>(stream);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
        }
    }

    private void SaveCache(SnapshotData data)
    {
        try
        {
            string tempPath = _cachePath + ".tmp";
            string json = JsonSerializer.Serialize(data, new JsonSerializerOptions { WriteIndented = true });
            File.WriteAllText(tempPath, json, Encoding.UTF8);
            File.Move(tempPath, _cachePath, overwrite: true);
        }
        catch (IOException)
        {
        }
    }

    private static void TryKillProcessTree(Process process)
    {
        try
        {
            if (!process.HasExited)
                process.Kill(entireProcessTree: true);
        }
        catch (Exception)
        {
        }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        try { _disposeCts.Cancel(); } catch (ObjectDisposedException) { }
        _timer?.Dispose();
        _disposeCts.Dispose();
        _gate.Dispose();
    }
}
