namespace ClaudeQuotaTracker;

/// <summary>
/// Single source of truth for the usage-severity colors and their thresholds.
///
/// Two renderers need the same scale in incompatible types — the tray icon
/// draws with System.Drawing and the popup bars with WPF brushes — so the
/// values live here once and each side gets a converted accessor, rather than
/// the scale being duplicated (and drifting) in both.
/// </summary>
internal static class QuotaPalette
{
    public const double DangerThreshold = 90;
    public const double WarningThreshold = 70;

    // Warm ramp anchored on Claude's terracotta (and Gemini blue for Antigravity):
    //   normal  - provider accent, reads as "resting"
    //   warning - amber, a clear jump in brightness toward yellow
    //   danger  - deep red, the most saturated and darkest step
    // Terracotta and red are hue neighbours, so the separation between normal
    // and danger is carried by saturation and lightness rather than hue.
    private const int ClaudeNormalRgb = 0xD97757;
    private const int ClaudeHoverRgb = 0xE28A6C;
    private const int ClaudePressedRgb = 0xC2643F;
    private const int GeminiNormalRgb = 0x4E8FF7;
    private const int GeminiHoverRgb = 0x6AA2FA;
    private const int GeminiPressedRgb = 0x3875DB;
    private const int WarningRgb = 0xF0AD2E;
    private const int DangerRgb = 0xD93025;

    // Shown when the snapshot is missing or over two hours old. Light enough
    // to stay legible against a dark taskbar.
    private const int StaleRgb = 0xC8C8C8;

    private static int NormalRgbFor(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => GeminiNormalRgb,
        _ => ClaudeNormalRgb
    };

    private static int RgbFor(double percentage, LlmProvider provider) => percentage switch
    {
        >= DangerThreshold => DangerRgb,
        >= WarningThreshold => WarningRgb,
        _ => NormalRgbFor(provider)
    };

    /// <summary>Severity color for the tray icon rings.</summary>
    public static System.Drawing.Color GdiFor(double percentage, LlmProvider provider = LlmProvider.Claude) =>
        Gdi(RgbFor(percentage, provider));

    /// <summary>Muted color for the tray icon when there is no recent data.</summary>
    public static System.Drawing.Color GdiStale => Gdi(StaleRgb);

    private static System.Drawing.Color Gdi(int rgb) =>
        System.Drawing.Color.FromArgb(rgb >> 16 & 0xFF, rgb >> 8 & 0xFF, rgb & 0xFF);

    // Frozen and cached: the popup re-renders every second off the countdown
    // timer, so it must not allocate a fresh brush per tick.
    private static readonly System.Windows.Media.Brush ClaudeNormalBrush = Frozen(ClaudeNormalRgb);
    private static readonly System.Windows.Media.Brush ClaudeHoverBrush = Frozen(ClaudeHoverRgb);
    private static readonly System.Windows.Media.Brush ClaudePressedBrush = Frozen(ClaudePressedRgb);
    private static readonly System.Windows.Media.Brush GeminiNormalBrush = Frozen(GeminiNormalRgb);
    private static readonly System.Windows.Media.Brush GeminiHoverBrush = Frozen(GeminiHoverRgb);
    private static readonly System.Windows.Media.Brush GeminiPressedBrush = Frozen(GeminiPressedRgb);
    private static readonly System.Windows.Media.Brush WarningBrush = Frozen(WarningRgb);
    private static readonly System.Windows.Media.Brush DangerBrush = Frozen(DangerRgb);

    public static System.Windows.Media.Brush AccentBrush(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => GeminiNormalBrush,
        _ => ClaudeNormalBrush
    };

    public static (System.Windows.Media.Brush Accent, System.Windows.Media.Brush Hover, System.Windows.Media.Brush Pressed) ThemeBrushes(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => (GeminiNormalBrush, GeminiHoverBrush, GeminiPressedBrush),
        _ => (ClaudeNormalBrush, ClaudeHoverBrush, ClaudePressedBrush)
    };

    public static void ApplyAppTheme(LlmProvider provider)
    {
        var resources = System.Windows.Application.Current?.Resources;
        if (resources is null) return;

        var (accent, hover, pressed) = ThemeBrushes(provider);
        resources["ThemeAccent"] = accent;
        resources["ThemeAccentHover"] = hover;
        resources["ThemeAccentPressed"] = pressed;
    }

    /// <summary>Severity brush for the popup progress bars.</summary>
    public static System.Windows.Media.Brush BrushFor(double percentage, LlmProvider provider = LlmProvider.Claude) => percentage switch
    {
        >= DangerThreshold => DangerBrush,
        >= WarningThreshold => WarningBrush,
        _ => AccentBrush(provider)
    };

    private static System.Windows.Media.Brush Frozen(int rgb)
    {
        var brush = new System.Windows.Media.SolidColorBrush(
            System.Windows.Media.Color.FromRgb(
                (byte)(rgb >> 16 & 0xFF), (byte)(rgb >> 8 & 0xFF), (byte)(rgb & 0xFF)));
        brush.Freeze();
        return brush;
    }
}
