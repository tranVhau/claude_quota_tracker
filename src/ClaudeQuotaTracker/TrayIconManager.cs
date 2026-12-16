using System.Windows.Forms;

namespace ClaudeQuotaTracker;

/// <summary>
/// Owns the single NotifyIcon for the app's lifetime. WPF has no native
/// tray-icon class, so this deliberately uses System.Windows.Forms.NotifyIcon
/// (enabled via UseWindowsForms in the csproj) alongside the WPF popup/settings
/// windows — a common, supported hybrid pattern for WPF tray apps.
/// </summary>
public sealed class TrayIconManager : IDisposable
{
    private readonly NotifyIcon _notifyIcon;
    private readonly QuotaHub _hub;
    private readonly AppSettings _settings;
    private readonly ToolStripMenuItem _intervalMenu;
    private readonly ToolStripMenuItem _lastUpdatedItem;
    private readonly ToolStripMenuItem _claudeMenuItem;
    private readonly ToolStripMenuItem _geminiMenuItem;
    private readonly ToolStripMenuItem _autoStartMenuItem;
    private PopupWindow? _popup;
    private SettingsWindow? _settingsWindow;

    public TrayIconManager(QuotaHub hub, AppSettings settings)
    {
        _hub = hub;
        _settings = settings;

        _intervalMenu = new ToolStripMenuItem("Refresh interval");
        _lastUpdatedItem = new ToolStripMenuItem("Last updated: \u2014") { Enabled = false };
        _claudeMenuItem = new ToolStripMenuItem(LlmProviderInfo.MenuLabel(LlmProvider.Claude));
        _geminiMenuItem = new ToolStripMenuItem(LlmProviderInfo.MenuLabel(LlmProvider.Gemini));
        _autoStartMenuItem = new ToolStripMenuItem("Start with Windows");

        _notifyIcon = new NotifyIcon
        {
            Visible = true,
            Text = "Claude quota",
            ContextMenuStrip = BuildContextMenu()
        };
        _notifyIcon.MouseUp += OnTrayMouseUp;

        _hub.StateChanged += OnHubStateChanged;

        UpdateView();
    }

    private void OnHubStateChanged(object? sender, EventArgs e)
    {
        var app = System.Windows.Application.Current;
        if (app is null || app.Dispatcher.HasShutdownStarted || app.Dispatcher.HasShutdownFinished) return;
        app.Dispatcher.BeginInvoke(UpdateView);
    }

    private void OnTrayMouseUp(object? sender, MouseEventArgs e)
    {
        // Right-click is handled natively by ContextMenuStrip; only left-click needs manual wiring.
        if (e.Button == MouseButtons.Left) TogglePopup();
    }

    private void TogglePopup()
    {
        if (_popup is { IsVisible: true })
        {
            _popup.Hide();
            return;
        }

        _popup ??= new PopupWindow(_hub);
        _popup.ShowNearTray();
    }

    private void OpenSettings()
    {
        if (_settingsWindow is { IsVisible: true })
        {
            _settingsWindow.Activate();
            return;
        }

        _settingsWindow = new SettingsWindow(_settings, OnSettingsSaved);
        _settingsWindow.Closed += (_, _) => _settingsWindow = null;
        _settingsWindow.Show();
    }

    private void OnSettingsSaved()
    {
        _hub.UpdateRefreshInterval(_settings.RefreshIntervalSeconds);
        UpdateView();
    }

    private void UpdateView()
    {
        LlmProvider provider = _hub.ActiveProvider;
        QuotaPalette.ApplyAppTheme(provider);
        SnapshotData? data = _hub.CurrentSnapshot;

        TimeSpan staleThreshold = TimeSpan.FromSeconds(Math.Max(7200, _settings.RefreshIntervalSeconds + 300));
        bool stale = data is null || DateTimeOffset.UtcNow - data.UpdatedAt > staleThreshold;
        double session = data?.FiveHour?.UsedPercentage ?? 0;
        double week = data?.SevenDay?.UsedPercentage ?? 0;

        var oldIcon = _notifyIcon.Icon;
        _notifyIcon.Icon = IconRenderer.RenderDualRing(session, week, stale, provider);
        oldIcon?.Dispose();

        _notifyIcon.Text = FormatTooltip(provider, data, stale, _hub.IsInstalled(provider));

        _lastUpdatedItem.Text = data is null
            ? "Last updated: \u2014"
            : $"Last updated: {data.UpdatedAt.LocalDateTime:t}";

        _claudeMenuItem.Checked = provider == LlmProvider.Claude;
        _geminiMenuItem.Checked = provider == LlmProvider.Gemini;
        _autoStartMenuItem.Checked = _settings.AutoStartEnabled;

        foreach (ToolStripMenuItem item in _intervalMenu.DropDownItems)
            item.Checked = item.Tag is int seconds && seconds == _settings.RefreshIntervalSeconds;
    }

    internal static string FormatTooltip(LlmProvider provider, SnapshotData? data, bool stale, bool installed)
    {
        string text;
        if (!installed && data is null)
        {
            text = provider == LlmProvider.Claude
                ? "Claude \u2014 CLI not installed"
                : "Gemini (AGY) \u2014 CLI not installed";
        }
        else if (stale)
        {
            text = provider == LlmProvider.Claude
                ? "Claude quota \u2014 no recent data"
                : "Gemini (AGY) \u2014 no recent data";
        }
        else
        {
            double session = data?.FiveHour?.UsedPercentage ?? 0;
            double week = data?.SevenDay?.UsedPercentage ?? 0;
            text = $"{LlmProviderInfo.ShortName(provider)} \u00b7 Session {session:0}%  \u00b7  Week {week:0}%";
        }

        return text.Length <= 63 ? text : text[..63];
    }

    private ContextMenuStrip BuildContextMenu()
    {
        var menu = new ContextMenuStrip();

        menu.Items.Add(_lastUpdatedItem);

        var refresh = new ToolStripMenuItem("Refresh");
        refresh.Click += (_, _) => _hub.RefreshAll();
        menu.Items.Add(refresh);

        menu.Items.Add(new ToolStripSeparator());

        _claudeMenuItem.Click += (_, _) => _hub.SetActiveProvider(LlmProvider.Claude);
        _geminiMenuItem.Click += (_, _) => _hub.SetActiveProvider(LlmProvider.Gemini);
        menu.Items.Add(_claudeMenuItem);
        menu.Items.Add(_geminiMenuItem);

        menu.Items.Add(new ToolStripSeparator());

        foreach (var (label, seconds) in new (string Label, int Seconds)[]
                 { ("1 min", 60), ("5 min", 300), ("30 min", 1800), ("2 hr", 7200) })
        {
            var item = new ToolStripMenuItem(label)
            {
                Tag = seconds,
                Checked = _settings.RefreshIntervalSeconds == seconds
            };
            item.Click += (_, _) =>
            {
                _settings.RefreshIntervalSeconds = seconds;
                _settings.Save();
                _hub.UpdateRefreshInterval(seconds);
                UpdateView();
            };
            _intervalMenu.DropDownItems.Add(item);
        }
        menu.Items.Add(_intervalMenu);

        menu.Items.Add(new ToolStripSeparator());

        _autoStartMenuItem.Click += (_, _) =>
        {
            _settings.AutoStartEnabled = !_settings.AutoStartEnabled;
            _settings.Save();
            AutoStartManager.SetEnabled(_settings.AutoStartEnabled);
            UpdateView();
        };
        menu.Items.Add(_autoStartMenuItem);

        var settingsItem = new ToolStripMenuItem("Settings\u2026");
        settingsItem.Click += (_, _) => OpenSettings();
        menu.Items.Add(settingsItem);

        menu.Items.Add(new ToolStripSeparator());

        var quit = new ToolStripMenuItem("Quit");
        quit.Click += (_, _) => System.Windows.Application.Current.Shutdown();
        menu.Items.Add(quit);

        return menu;
    }

    public void Dispose()
    {
        _hub.StateChanged -= OnHubStateChanged;
        _notifyIcon.Visible = false;
        _notifyIcon.Icon?.Dispose();
        _notifyIcon.Dispose();
        _popup?.Close();
        _settingsWindow?.Close();
    }
}
