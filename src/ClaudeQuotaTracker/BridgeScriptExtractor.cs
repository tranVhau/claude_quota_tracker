using System.IO;

namespace ClaudeQuotaTracker;

/// <summary>
/// Extracts the embedded statusline-bridge.ps1 script into
/// %AppData%\ClaudeQuotaTracker\statusline-bridge.ps1 on startup so the
/// published application remains a single standalone executable.
/// </summary>
internal static class BridgeScriptExtractor
{
    private const string ResourceName = "ClaudeQuotaTracker.bridge.statusline-bridge.ps1";

    public static string DefaultScriptPath => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
        "ClaudeQuotaTracker",
        "statusline-bridge.ps1");

    public static string? EnsureExtracted(string? targetPath = null)
    {
        string path = targetPath ?? DefaultScriptPath;

        using Stream? stream = typeof(BridgeScriptExtractor).Assembly.GetManifestResourceStream(ResourceName);
        if (stream is null) return null;

        using var ms = new MemoryStream();
        stream.CopyTo(ms);
        byte[] embedded = ms.ToArray();

        try
        {
            if (File.Exists(path) && File.ReadAllBytes(path).AsSpan().SequenceEqual(embedded))
                return path;

            string? dir = Path.GetDirectoryName(path);
            if (!string.IsNullOrEmpty(dir))
                Directory.CreateDirectory(dir);

            string tempPath = path + ".tmp";
            File.WriteAllBytes(tempPath, embedded);
            File.Move(tempPath, path, overwrite: true);
            return path;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
