using System.Windows;

namespace ClaudeQuotaTracker;

public partial class App : System.Windows.Application
{
    private QuotaHub? _quotaHub;
    private TrayIconManager? _trayIconManager;

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (TriggerScheduler.TryParseTriggerArgs(e.Args, out LlmProvider triggerProvider))
        {
            int exitCode = TriggerScheduler.RunHiddenTrigger(triggerProvider);
            Shutdown(exitCode);
            return;
        }

        var settings = AppSettings.Load();
        QuotaPalette.ApplyAppTheme(settings.ActiveProvider);

        // Keep the "start with Windows" registry entry in sync with the saved
        // setting every launch, in case the user edited it outside the app.
        AutoStartManager.SetEnabled(settings.AutoStartEnabled);
        BridgeScriptExtractor.EnsureExtracted();

        // Re-register (or clean up) the scheduled tasks on every launch so a
        // manual edit to config.json, or a shift added on another machine via
        // synced config, still takes effect without opening Settings.
        foreach (var shift in settings.Shifts)
            TriggerScheduler.RegisterTasks(shift);

        var claudeStore = new SnapshotStore();
        var geminiProvider = new AntigravityQuotaProvider(settings.RefreshIntervalSeconds);
        _quotaHub = new QuotaHub(claudeStore, geminiProvider, settings);
        _trayIconManager = new TrayIconManager(_quotaHub, settings);
    }

    protected override void OnExit(ExitEventArgs e)
    {
        _trayIconManager?.Dispose();
        _quotaHub?.Dispose();
        base.OnExit(e);
    }
}
