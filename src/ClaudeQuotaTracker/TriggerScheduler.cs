using System.Diagnostics;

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

    internal static string BuildCreateArguments(string taskName, string exePath, TimeSpan triggerTime)
    {
        string time = triggerTime.ToString(@"hh\:mm");
        bool isBatch = exePath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                       exePath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);

        // Outer quotes wrap the entire /TR value for schtasks.exe so inner
        // escaped quotes around exePath and "." are preserved cleanly.
        string action = isBatch
            ? $"\"cmd.exe /c \\\"\\\"{exePath}\\\" -p \\\".\\\"\\\"\""
            : $"\"\\\"{exePath}\\\" -p \\\".\\\"\"";

        return $"/Create /F /SC DAILY /TN \"{taskName}\" /TR {action} /ST {time}";
    }

    public static void RegisterTask(ShiftConfig shift, LlmProvider provider)
    {
        string? exePath = LlmProviderInfo.TryResolveCliPath(provider);
        if (!ShouldRegister(shift, provider, exePath))
        {
            RemoveTask(shift.Name, provider);
            return;
        }

        var (triggerTime, _) = Calculate(shift.Start, shift.End);
        string taskName = TaskNameFor(shift.Name, provider);

        // /F overwrites an existing task with the same name, so calling this
        // again after the user edits a shift's time just updates it in place.
        RunSchtasks(BuildCreateArguments(taskName, exePath!, triggerTime!.Value));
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
