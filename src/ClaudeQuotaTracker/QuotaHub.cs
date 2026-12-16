namespace ClaudeQuotaTracker;

/// <summary>
/// Coordinates the active LLM provider selection and surfaces unified state
/// updates from both the Claude file-watched snapshot and the Antigravity
/// CLI poller.
/// </summary>
public sealed class QuotaHub : IDisposable
{
    private readonly SnapshotStore _claude;
    private readonly AntigravityQuotaProvider _gemini;
    private readonly AppSettings _settings;
    private readonly Func<LlmProvider, bool> _isInstalledCheck;

    private bool _claudeInstalled;
    private bool _geminiInstalled;

    public LlmProvider ActiveProvider => _settings.ActiveProvider;
    public SnapshotData? CurrentSnapshot => GetSnapshot(ActiveProvider);
    public bool IsActiveRefreshing => ActiveProvider == LlmProvider.Gemini && _gemini.IsRefreshing;

    public ProviderErrorKind ActiveErrorKind => ActiveProvider switch
    {
        LlmProvider.Claude => IsInstalled(LlmProvider.Claude)
            ? ProviderErrorKind.None
            : ProviderErrorKind.CliNotInstalled,
        LlmProvider.Gemini => !IsInstalled(LlmProvider.Gemini)
            ? ProviderErrorKind.CliNotInstalled
            : _gemini.ErrorKind,
        _ => ProviderErrorKind.None
    };

    public string? ActiveError => ActiveProvider switch
    {
        LlmProvider.Claude => IsInstalled(LlmProvider.Claude)
            ? null
            : "Claude Code CLI (claude) not found",
        LlmProvider.Gemini => _gemini.LastError
            ?? (!IsInstalled(LlmProvider.Gemini) ? "Antigravity CLI (agy) not installed" : null),
        _ => null
    };

    public event EventHandler? StateChanged;

    public QuotaHub(
        SnapshotStore claude,
        AntigravityQuotaProvider gemini,
        AppSettings settings,
        Func<LlmProvider, bool>? isInstalledCheck = null)
    {
        _claude = claude;
        _gemini = gemini;
        _settings = settings;
        _isInstalledCheck = isInstalledCheck ?? LlmProviderInfo.IsInstalled;

        RefreshInstallationStatus();

        _claude.SnapshotChanged += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        _gemini.SnapshotChanged += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
        _gemini.RefreshStateChanged += (_, _) => StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public bool IsInstalled(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => _geminiInstalled,
        _ => _claudeInstalled
    };

    private bool RefreshInstallationStatus()
    {
        bool claude = _isInstalledCheck(LlmProvider.Claude);
        bool gemini = _isInstalledCheck(LlmProvider.Gemini);
        bool changed = claude != _claudeInstalled || gemini != _geminiInstalled;
        _claudeInstalled = claude;
        _geminiInstalled = gemini;
        return changed;
    }

    public SnapshotData? GetSnapshot(LlmProvider provider) => provider switch
    {
        LlmProvider.Gemini => _gemini.Current,
        _ => _claude.Current
    };

    public void SetActiveProvider(LlmProvider provider)
    {
        bool installChanged = RefreshInstallationStatus();
        if (_settings.ActiveProvider == provider)
        {
            if (installChanged) StateChanged?.Invoke(this, EventArgs.Empty);
            return;
        }

        _settings.ActiveProvider = provider;
        _settings.Save();
        StateChanged?.Invoke(this, EventArgs.Empty);

        if (provider == LlmProvider.Gemini && _gemini.Current is null && !_gemini.IsRefreshing)
            _ = _gemini.RefreshNowAsync();
    }

    public void RefreshAll()
    {
        bool installChanged = RefreshInstallationStatus();
        _claude.ReloadNow();
        _ = _gemini.RefreshNowAsync();

        if (installChanged)
            StateChanged?.Invoke(this, EventArgs.Empty);
    }

    public void UpdateRefreshInterval(int seconds) => _gemini.UpdateInterval(seconds);

    public void Dispose()
    {
        _claude.Dispose();
        _gemini.Dispose();
    }
}
