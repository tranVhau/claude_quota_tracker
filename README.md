<p align="center">
  <img src="src/ClaudeQuotaTracker/Assets/logo.png" width="96" alt="Antigravity & Claude Code Quota Tracker" />
</p>

<h1 align="center">Antigravity &amp; Claude Code Quota Tracker</h1>

<p align="center">
  Lightweight Windows 10/11 system tray app to monitor 5-hour session and 7-day weekly quotas for <strong>Claude Code</strong> and <strong>Gemini (Google Antigravity)</strong>.
</p>

---

## Features

- **Dual-Ring Tray Icon** — Outer ring tracks the **5h session**, inner ring tracks the **7d week**; adapts to the active provider (**Claude** terracotta `#D97757`, **Gemini** blue `#4E8FF7`) with amber (`>= 70%`), red (`>= 90%`), and muted grey when stale.
- **Instant LLM Switcher** — Toggle between **Claude** and **Gemini (Antigravity)** from the popup or tray context menu; the Settings window dynamically matches the active LLM's accent color.
- **Zero-Token Usage Tracking** — Polls `agy usage --json` periodically (cached to `%AppData%\ClaudeQuotaTracker\snapshot-gemini.json`) and watches `%AppData%\ClaudeQuotaTracker\snapshot.json` via the embedded `statusline-bridge.ps1` script (auto-extracted to `%AppData%\ClaudeQuotaTracker\`).
- **Missing-CLI & Offline Resilience** — Detects `claude.exe`, npm `claude.cmd`, and `agy.exe`, auto-defaults to Gemini on fresh installs when only `agy` is present, surfaces clear status messages (not installed, login required, timeout, unsupported plan), and keeps the latest cached snapshot on failure.
- **Silent Shift Pre-Triggers** — Calculates optimal pre-trigger times per work shift and schedules them in Windows Task Scheduler via a hidden `WinExe` runner (`--trigger claude` / `--trigger gemini`) with zero terminal flash.
- **Start with Windows** — Quick toggle directly from the tray menu or **Settings → General**.

---

## Quick Start

**Prerequisites:** Windows 10/11 (x64), [.NET 8 SDK](https://dotnet.microsoft.com/download) (to build from source), and `agy` (`agy login`) and/or `claude` (Pro/Max for `rate_limits`).

```powershell
# Run from source
dotnet run --project src\ClaudeQuotaTracker

# Run automated tests
dotnet test ClaudeQuotaTracker.sln
```

**Claude Code `statusLine` setup** (`~/.claude/settings.json`):

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell -NoProfile -ExecutionPolicy Bypass -File \"C:/Users/<User>/AppData/Roaming/ClaudeQuotaTracker/statusline-bridge.ps1\"",
    "refreshInterval": 300
  }
}
```

*(Antigravity works out of the box once signed in with `agy login`.)*

---

## Build & Package

```powershell
# Single-file executable (FolderProfile / FrameworkDependent)
dotnet publish src\ClaudeQuotaTracker\ClaudeQuotaTracker.csproj -p:PublishProfile=FolderProfile

# Windows installer with automatic .NET 8 Desktop Runtime setup (requires Inno Setup 6)
.\installer\build-installer.ps1 -InstallInnoSetup -Version 1.0.0
```
