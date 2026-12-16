using System.Diagnostics;
using System.Windows;
using System.Windows.Threading;

namespace ClaudeQuotaTracker;

public partial class PopupWindow : Window
{
    private const double TrackWidth = 228;

    private readonly QuotaHub _hub;
    private readonly DispatcherTimer _countdownTimer;
    private bool _syncingSwitch;

    public PopupWindow(QuotaHub hub)
    {
        InitializeComponent();
        _hub = hub;

        _hub.StateChanged += OnHubStateChanged;

        // The countdown text needs to tick while the popup is visible even when
        // the underlying snapshot hasn't changed; keep the timer stopped while hidden.
        _countdownTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _countdownTimer.Tick += (_, _) => Render();

        Render();
    }

    private void OnHubStateChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.HasShutdownStarted || Dispatcher.HasShutdownFinished) return;
        Dispatcher.BeginInvoke(Render);
    }

    public void ShowNearTray()
    {
        Render();
        Show();
        UpdateLayout();

        var workArea = SystemParameters.WorkArea;
        Left = workArea.Right - Width - 12;
        Top = workArea.Bottom - ActualHeight - 12;
        Activate();
        _countdownTimer.Start();
    }

    private void Window_Deactivated(object sender, EventArgs e)
    {
        _countdownTimer.Stop();
        Hide();
    }

    protected override void OnClosed(EventArgs e)
    {
        _hub.StateChanged -= OnHubStateChanged;
        _countdownTimer.Stop();
        base.OnClosed(e);
    }

    private void ProviderSwitch_Checked(object sender, RoutedEventArgs e)
    {
        if (_syncingSwitch) return;

        LlmProvider selected = ReferenceEquals(sender, GeminiSwitch)
            ? LlmProvider.Gemini
            : LlmProvider.Claude;
        _hub.SetActiveProvider(selected);
    }

    private void Refresh_Click(object sender, RoutedEventArgs e) => _hub.RefreshAll();

    private void Render()
    {
        LlmProvider provider = _hub.ActiveProvider;
        SnapshotData? data = _hub.CurrentSnapshot;
        bool installed = _hub.IsInstalled(provider);

        _syncingSwitch = true;
        try
        {
            ClaudeSwitch.IsChecked = provider == LlmProvider.Claude;
            GeminiSwitch.IsChecked = provider == LlmProvider.Gemini;
        }
        finally
        {
            _syncingSwitch = false;
        }

        ProviderTitle.Text = LlmProviderInfo.PopupTitle(provider);
        OpenCliButton.IsEnabled = installed;
        OpenCliButton.Content = installed
            ? LlmProviderInfo.OpenButtonLabel(provider)
            : LlmProviderInfo.NotInstalledButtonLabel(provider);
        RefreshButton.IsEnabled = !_hub.IsActiveRefreshing;

        double session = data?.FiveHour?.UsedPercentage ?? 0;
        double week = data?.SevenDay?.UsedPercentage ?? 0;

        SessionLabel.Text = data?.FiveHour is null
            ? "Session (5h) \u00b7 \u2014"
            : $"Session (5h) \u00b7 {session:0}%";
        WeekLabel.Text = data?.SevenDay is null
            ? "Week (7d) \u00b7 \u2014"
            : $"Week (7d) \u00b7 {week:0}%";

        SessionBar.Width = Math.Clamp(session, 0, 100) / 100.0 * TrackWidth;
        WeekBar.Width = Math.Clamp(week, 0, 100) / 100.0 * TrackWidth;
        SessionBar.Background = QuotaPalette.BrushFor(session, provider);
        WeekBar.Background = QuotaPalette.BrushFor(week, provider);

        SessionReset.Text = FormatCountdown(data?.FiveHour?.ResetsAt, provider);
        WeekReset.Text = FormatCountdown(data?.SevenDay?.ResetsAt, provider);

        UpdatedLabel.Text = FormatStatusText(
            provider,
            data,
            _hub.IsActiveRefreshing,
            _hub.ActiveErrorKind,
            DateTimeOffset.UtcNow);
        UpdatedLabel.ToolTip = _hub.ActiveError;
    }

    internal static string FormatStatusText(
        LlmProvider provider,
        SnapshotData? data,
        bool isRefreshing,
        ProviderErrorKind errorKind,
        DateTimeOffset now)
    {
        if (data is null)
        {
            if (isRefreshing) return "Fetching Antigravity usage\u2026";

            return errorKind switch
            {
                ProviderErrorKind.CliNotInstalled => provider == LlmProvider.Gemini
                    ? "Antigravity CLI (agy) not found"
                    : "Claude Code CLI not found",
                ProviderErrorKind.NotLoggedIn => "Not signed in \u2014 run 'agy login'",
                ProviderErrorKind.Timeout => "Timed out \u2014 check connection",
                ProviderErrorKind.UnsupportedPlan => "No 5h/weekly quota for this plan",
                ProviderErrorKind.CommandFailed or ProviderErrorKind.ParseError => "Unable to fetch \u2014 retry later",
                _ => "No data yet"
            };
        }

        string baseText = $"Updated {FormatAgo(data.UpdatedAt, now)}";
        if (isRefreshing) return $"{baseText} \u00b7 refreshing\u2026";

        return errorKind switch
        {
            ProviderErrorKind.CliNotInstalled => $"{baseText} \u00b7 CLI not found",
            ProviderErrorKind.NotLoggedIn => $"{baseText} \u00b7 sign in required",
            ProviderErrorKind.Timeout => $"{baseText} \u00b7 timed out",
            ProviderErrorKind.UnsupportedPlan => $"{baseText} \u00b7 unsupported plan",
            ProviderErrorKind.CommandFailed or ProviderErrorKind.ParseError => $"{baseText} \u00b7 refresh failed",
            _ => baseText
        };
    }

    internal static string FormatCountdown(DateTimeOffset? resetsAt, LlmProvider provider, DateTimeOffset? now = null)
    {
        if (resetsAt is null) return "\u2014";

        var remaining = resetsAt.Value - (now ?? DateTimeOffset.UtcNow);
        if (remaining <= TimeSpan.Zero)
        {
            return provider == LlmProvider.Gemini
                ? "Reset pending \u2014 refresh to update"
                : "Reset pending \u2014 open Claude Code to refresh";
        }

        return remaining.TotalDays >= 1
            ? $"Resets in {(int)remaining.TotalDays}d {remaining.Hours}h"
            : $"Resets in {(int)remaining.TotalHours}h {remaining.Minutes}m";
    }

    internal static string FormatAgo(DateTimeOffset updatedAt, DateTimeOffset? now = null)
    {
        var span = (now ?? DateTimeOffset.UtcNow) - updatedAt;
        if (span.TotalMinutes < 1) return "just now";
        if (span.TotalHours < 1) return $"{(int)span.TotalMinutes} min ago";
        if (span.TotalDays < 1) return $"{(int)span.TotalHours}h ago";
        return $"{(int)span.TotalDays}d ago";
    }

    private void OpenCli_Click(object sender, RoutedEventArgs e)
    {
        string? resolvedPath = LlmProviderInfo.TryResolveCliPath(_hub.ActiveProvider);
        if (string.IsNullOrWhiteSpace(resolvedPath)) return;

        try
        {
            // Opens a normal interactive session in the default terminal;
            // deliberately does NOT pass a prompt — see the plan doc for why
            // this button must not silently spend an API call on its own.
            Process.Start(new ProcessStartInfo("wt.exe", $"-p \"Windows PowerShell\" \"{resolvedPath}\"")
            {
                UseShellExecute = true
            });
        }
        catch (Exception)
        {
            try
            {
                string escaped = resolvedPath.Replace("'", "''");
                // Windows Terminal not installed — fall back to plain PowerShell.
                Process.Start(new ProcessStartInfo("powershell.exe", $"-NoExit -Command \"& '{escaped}'\"")
                {
                    UseShellExecute = true
                });
            }
            catch (Exception)
            {
            }
        }
    }
}
