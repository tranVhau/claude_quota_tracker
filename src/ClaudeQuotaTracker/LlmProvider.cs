using System.IO;

namespace ClaudeQuotaTracker;

public enum LlmProvider
{
    Claude,
    Gemini
}

internal static class LlmProviderInfo
{
    private static readonly string[] CliExtensions = [".exe", ".cmd", ".bat"];

    public static string ShortName(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => "Gemini",
        _ => "Claude"
    };

    public static string MenuLabel(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => "Gemini (Antigravity)",
        _ => "Claude"
    };

    public static string PopupTitle(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => "Gemini \u00b7 Antigravity",
        _ => "Claude quota"
    };

    public static string OpenButtonLabel(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => "Open Antigravity",
        _ => "Open Claude Code"
    };

    public static string NotInstalledButtonLabel(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => "Antigravity not installed",
        _ => "Claude Code not installed"
    };

    public static string CliCommand(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => "agy",
        _ => "claude"
    };

    public static bool IsInstalled(LlmProvider provider) => TryResolveCliPath(provider) is not null;

    /// <summary>
    /// Resolves the full executable path for the provider CLI when present on
    /// PATH or in its standard user-local install directory, returning null if
    /// no matching executable exists on disk.
    /// </summary>
    public static string? TryResolveCliPath(LlmProvider provider) =>
        TryResolveCliPath(
            provider,
            Environment.GetEnvironmentVariable("PATH"),
            File.Exists,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));

    internal static string? TryResolveCliPath(
        LlmProvider provider,
        string? pathEnv,
        Func<string, bool> fileExists,
        string? localAppData = null,
        string? userProfile = null,
        string? appData = null)
    {
        string command = CliCommand(provider);

        if (!string.IsNullOrEmpty(pathEnv))
        {
            foreach (string rawEntry in pathEnv.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
            {
                string dir = rawEntry.Trim().Trim('"');
                if (string.IsNullOrEmpty(dir)) continue;

                foreach (string ext in CliExtensions)
                {
                    try
                    {
                        string candidate = Path.Combine(dir, command + ext);
                        if (fileExists(candidate)) return candidate;
                    }
                    catch (ArgumentException)
                    {
                        // Ignore malformed PATH entries.
                    }
                }
            }
        }

        foreach (string candidate in GetFallbackCandidates(provider, localAppData, userProfile, appData))
        {
            if (!string.IsNullOrEmpty(candidate) && fileExists(candidate))
                return candidate;
        }

        return null;
    }

    private static IEnumerable<string> GetFallbackCandidates(
        LlmProvider provider,
        string? localAppData,
        string? userProfile,
        string? appData)
    {
        if (provider == LlmProvider.Gemini)
        {
            if (!string.IsNullOrEmpty(localAppData))
                yield return Path.Combine(localAppData, "agy", "bin", "agy.exe");
            yield break;
        }

        if (!string.IsNullOrEmpty(userProfile))
            yield return Path.Combine(userProfile, ".local", "bin", "claude.exe");
        if (!string.IsNullOrEmpty(appData))
            yield return Path.Combine(appData, "npm", "claude.cmd");
        if (!string.IsNullOrEmpty(localAppData))
            yield return Path.Combine(localAppData, "Programs", "claude", "claude.exe");
    }

    /// <summary>
    /// Resolves the full executable path when available, falling back to the
    /// bare command name.
    /// </summary>
    public static string ResolveCliPath(LlmProvider provider) =>
        TryResolveCliPath(provider) ?? CliCommand(provider);
}
