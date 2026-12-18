using System.Diagnostics;
using System.IO;

namespace ClaudeQuotaTracker;

/// <summary>
/// Computes the optimal pre-trigger time for a work shift and registers it
/// as a daily Windows Task Scheduler entry — deliberately NOT an in-process
/// timer, since the tray app may not be running yet (fresh boot, before
/// login, or after a crash) when the trigger time arrives. schtasks.exe
/// fires independently of this process.
/// </summary>
public static class TriggerScheduler
{
    private const double WindowHours = 5.0;
    private const double SafetyBufferHours = 10.0 / 60.0; // 10 minutes
    private static readonly TimeSpan DefaultTriggerTimeout = TimeSpan.FromSeconds(90);

    /// <summary>
    /// Returns the recommended trigger time (local clock time) and the
    /// number of rolling 5-hour sessions that will touch the shift if
    /// triggered at that time. Returns a null trigger time when the shift
    /// length is an exact multiple of 5 hours, since no pre-trigger helps
    /// in that case (see the plan doc, section 2.1 / 3.1).
    /// </summary>
    public static (TimeSpan? triggerTime, int sessions) Calculate(TimeSpan shiftStart, TimeSpan shiftEnd)
    {
        double start = shiftStart.TotalHours;
        double end = shiftEnd.TotalHours;
        double duration = end - start;
        if (duration <= 0) duration += 24; // overnight shift (e.g. 22:00-02:00)

        double remainder = duration % WindowHours;
        double delta = remainder == 0 ? 0 : WindowHours - remainder;
        int sessions = (int)Math.Floor((duration + delta) / WindowHours) + 1;

        if (delta == 0) return (null, sessions);

        double triggerHours = start - delta - SafetyBufferHours;
        while (triggerHours < 0) triggerHours += 24;

        return (TimeSpan.FromHours(triggerHours), sessions);
    }

    public static void RegisterTasks(ShiftConfig shift)
    {
        RegisterTask(shift, LlmProvider.Claude);
        RegisterTask(shift, LlmProvider.Gemini);
    }

    internal static bool ShouldRegister(ShiftConfig shift, LlmProvider provider, string? resolvedExePath)
    {
        if (string.IsNullOrWhiteSpace(resolvedExePath)) return false;

        var (triggerTime, _) = Calculate(shift.Start, shift.End);
        bool enabled = provider == LlmProvider.Claude
            ? shift.AutoTriggerEnabled
            : shift.AutoTriggerGeminiEnabled;

        return triggerTime is not null && enabled;
    }

    internal static string TriggerArgFor(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => "gemini",
        _ => "claude"
    };

    internal static bool TryParseTriggerArgs(string[] args, out LlmProvider provider)
    {
        provider = LlmProvider.Claude;
        if (args is null || args.Length < 2) return false;
        if (!string.Equals(args[0], "--trigger", StringComparison.OrdinalIgnoreCase)) return false;

        if (string.Equals(args[1], "claude", StringComparison.OrdinalIgnoreCase))
        {
            provider = LlmProvider.Claude;
            return true;
        }

        if (string.Equals(args[1], "gemini", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(args[1], "agy", StringComparison.OrdinalIgnoreCase))
        {
            provider = LlmProvider.Gemini;
            return true;
        }

        return false;
    }

    internal static ProcessStartInfo BuildCliTriggerStartInfo(string cliExePath)
    {
        bool isBatch = cliExePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                       cliExePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        var psi = isBatch
            ? new ProcessStartInfo("cmd.exe", $"/c \"\"{cliExePath}\" -p \".\"\"")
            : new ProcessStartInfo(cliExePath, "-p \".\"");

        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.WindowStyle = ProcessWindowStyle.Hidden;
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.Environment["AGY_CLI_DISABLE_AUTO_UPDATE"] = "true";
        psi.Environment["DISABLE_AUTOUPDATER"] = "1";
        return psi;
    }

    public static int RunHiddenTrigger(LlmProvider provider, TimeSpan? timeout = null) =>
        Task.Run(() => RunHiddenTriggerAsync(provider, timeout ?? DefaultTriggerTimeout))
            .GetAwaiter()
            .GetResult();

    private static async Task<int> RunHiddenTriggerAsync(LlmProvider provider, TimeSpan timeout)
    {
        string? cliPath = LlmProviderInfo.TryResolveCliPath(provider);
        if (string.IsNullOrWhiteSpace(cliPath)) return 0;

        try
        {
            var psi = BuildCliTriggerStartInfo(cliPath);
            using var process = Process.Start(psi);
            if (process is null) return 1;

            // Close stdin immediately so non-interactive CLI invocations cannot wait on input.
            try { process.StandardInput.Close(); } catch { }

            Task<string> stdoutTask = process.StandardOutput.ReadToEndAsync();
            Task<string> stderrTask = process.StandardError.ReadToEndAsync();

            using var cts = new CancellationTokenSource(timeout);
            try
            {
                await process.WaitForExitAsync(cts.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                try
                {
                    if (!process.HasExited)
                        process.Kill(entireProcessTree: true);
                }
                catch { }
                return 1;
            }

            await Task.WhenAll(stdoutTask, stderrTask).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Exception)
        {
            return 1;
        }
    }

    internal static string BuildCreateArguments(
        string taskName,
        string runnerExePath,
        LlmProvider provider,
        TimeSpan triggerTime)
    {
        string time = triggerTime.ToString(@"hh\:mm");
        // Route scheduled tasks through this GUI WinExe so Windows never
        // flashes a console window when firing the underlying CLI.
        string action = $"\"\\\"{runnerExePath}\\\" --trigger {TriggerArgFor(provider)}\"";
        return $"/Create /F /SC DAILY /TN \"{taskName}\" /TR {action} /ST {time}";
    }

    private static string? ResolveRunnerExePath()
    {
        string? selfExe = Environment.ProcessPath;
        if (!string.IsNullOrWhiteSpace(selfExe) &&
            !string.Equals(Path.GetFileName(selfExe), "dotnet.exe", StringComparison.OrdinalIgnoreCase))
        {
            return selfExe;
        }

        string appHost = Path.Combine(AppContext.BaseDirectory, "ClaudeQuotaTracker.exe");
        return File.Exists(appHost) ? appHost : null;
    }

    public static void RegisterTask(ShiftConfig shift, LlmProvider provider)
    {
        string? cliPath = LlmProviderInfo.TryResolveCliPath(provider);
        if (!ShouldRegister(shift, provider, cliPath))
        {
            RemoveTask(shift.Name, provider);
            return;
        }

        string? runnerExePath = ResolveRunnerExePath();
        if (string.IsNullOrWhiteSpace(runnerExePath)) return;

        var (triggerTime, _) = Calculate(shift.Start, shift.End);
        string taskName = TaskNameFor(shift.Name, provider);

        // /F overwrites an existing task with the same name, so calling this
        // again after the user edits a shift's time just updates it in place.
        RunSchtasks(BuildCreateArguments(taskName, runnerExePath, provider, triggerTime!.Value));
    }

    public static void RemoveTasks(string shiftName)
    {
        RemoveTask(shiftName, LlmProvider.Claude);
        RemoveTask(shiftName, LlmProvider.Gemini);
    }

    public static void RemoveTask(string shiftName, LlmProvider provider = LlmProvider.Claude) =>
        RunSchtasks($"/Delete /F /TN \"{TaskNameFor(shiftName, provider)}\"");

    internal static string TaskNameFor(string shiftName, LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => $"ClaudeQuotaTracker_Gemini_{shiftName}",
        _ => $"ClaudeQuotaTracker_{shiftName}"
    };

    private static void RunSchtasks(string arguments)
    {
        try
        {
            var psi = new ProcessStartInfo("schtasks.exe", arguments)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WindowStyle = ProcessWindowStyle.Hidden,
                RedirectStandardOutput = false,
                RedirectStandardError = false
            };
            using var proc = Process.Start(psi);
            proc?.WaitForExit();
        }
        catch (Exception)
        {
            // schtasks.exe missing or blocked by policy — leave the task
            // unregistered rather than crashing the tray app on startup.
        }
    }
}
