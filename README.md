# Antigravity & Claude Code Quota Tracker

Ứng dụng khay hệ thống (System Tray) cho Windows 10/11 (WPF + WinForms, .NET 8) giúp theo dõi % quota còn/đã dùng và thời gian đếm ngược reset (cửa sổ **5 giờ** & **7 ngày**) cho cả **Claude Code** (`claude`) và **Gemini — Google Antigravity** (`agy`).

---

## Tính năng chính

- **Icon 2 vòng tròn đồng tâm trên khay hệ thống**:
  - Vòng ngoài: **Session (5h)** — Vòng trong: **Week (7d)**.
  - Màu tự đổi theo LLM đang chọn (**Claude**: cam đất `#D97757`, **Gemini**: xanh dương `#4E8FF7`), chuyển vàng khi `>= 70%`, đỏ khi `>= 90%`, và xám khi dữ liệu quá cũ hoặc chưa có.
- **Chuyển đổi nhanh Claude / Gemini**:
  - Chuyển tức thì ngay trên **Popup** (click trái icon khay) hoặc qua **Context Menu** (click phải icon khay).
  - Giao diện **Settings** tự động đổi màu nhấn theo LLM đang chọn (và cập nhật trực tiếp khi chuyển LLM).
- **Lấy quota không tốn token API**:
  - **Gemini (Antigravity)**: chạy ngầm định kỳ `agy usage --json` (theo chu kỳ refresh, tối thiểu 60 giây) và lưu cache vào `%AppData%\ClaudeQuotaTracker\snapshot-gemini.json`.
  - **Claude Code**: đọc tức thì qua `FileSystemWatcher` từ `%AppData%\ClaudeQuotaTracker\snapshot.json` do bridge `statusLine` ghi ra. Script bridge được nhúng sẵn trong `.exe` và tự giải nén ra `%AppData%\ClaudeQuotaTracker\statusline-bridge.ps1` khi khởi động.
- **Xử lý linh hoạt khi thiếu CLI hoặc lỗi mạng**:
  - Hỗ trợ cả `claude.exe`, `claude.cmd` (npm) và `agy.exe`.
  - Lần chạy đầu tiên (chưa có `config.json`), nếu máy chỉ cài `agy`, app tự chọn mặc định **Gemini**.
  - Hiển thị rõ từng trạng thái (*CLI not found*, *Not signed in — run 'agy login'*, *Timed out*, *No 5h/weekly quota for this plan*), vô hiệu hóa nút mở CLI khi chưa cài, và luôn giữ lại dữ liệu cache gần nhất nếu lần refresh mới thất bại.
  - Bấm **Refresh** để kiểm tra lại CLI mới cài mà không cần khởi động lại app.
- **Lên lịch Pre-trigger theo ca làm việc**:
  - Tự tính giờ pre-trigger tối ưu trước ca làm để kích hoạt sớm cửa sổ 5 giờ, đăng ký vào **Windows Task Scheduler** (`ClaudeQuotaTracker_<Shift>` cho `claude -p "."` và `ClaudeQuotaTracker_Gemini_<Shift>` cho `agy -p "."`).
  - Hỗ trợ bật/tắt **Auto-trigger Claude** và **Auto-trigger Gemini** độc lập cho từng ca, tự bỏ qua CLI chưa cài.
- **Start with Windows**: bật/tắt nhanh ngay từ context menu trên khay hệ thống hoặc trong **Settings → General**.

---

## Yêu cầu

- **Hệ điều hành**: Windows 10 / 11 (x64).
- **CLI cần theo dõi** (có thể cài 1 hoặc cả 2):
  - **Antigravity (`agy`)**: đã đăng nhập qua `agy login`.
  - **Claude Code (`claude`)**: tài khoản **Pro / Max** (cần thiết để `statusLine` có trường `rate_limits`).
- **Build từ mã nguồn**: [.NET 8 SDK](https://dotnet.microsoft.com/download) (hoặc Visual Studio 2022 với workload *.NET desktop development*).
- **Đóng gói bộ cài đặt (tùy chọn)**: [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`ISCC.exe`).

---

## Chạy từ mã nguồn & kết nối CLI

### 1. Build và chạy

```powershell
dotnet build ClaudeQuotaTracker.sln
dotnet run --project src\ClaudeQuotaTracker
```

Hoặc mở `ClaudeQuotaTracker.sln` bằng Visual Studio và nhấn **F5**.

### 2. Kết nối với Antigravity (`agy`)

Không cần cấu hình thêm. Chỉ cần đảm bảo đã đăng nhập:

```powershell
agy login
agy usage --json
```

### 3. Kết nối với Claude Code (`statusLine`)

Khi chạy app lần đầu, script bridge sẽ tự động được trích xuất ra:

```text
%AppData%\ClaudeQuotaTracker\statusline-bridge.ps1
```

Thêm mục `statusLine` vào `~/.claude/settings.json` (thay `<User>` bằng tên user Windows của bạn, hoặc dùng đường dẫn tuyệt đối tương ứng):

```json
{
  "statusLine": {
    "type": "command",
    "command": "powershell -NoProfile -ExecutionPolicy Bypass -File \"C:/Users/<User>/AppData/Roaming/ClaudeQuotaTracker/statusline-bridge.ps1\"",
    "refreshInterval": 300
  }
}
```

Mở một phiên `claude` bất kỳ và gửi một prompt — file `%AppData%\ClaudeQuotaTracker\snapshot.json` sẽ được cập nhật và tray icon tự đồng bộ.

### 4. Test nhanh UI Claude bằng dữ liệu giả lập

```powershell
$dir = "$env:APPDATA\ClaudeQuotaTracker"
New-Item -ItemType Directory -Force -Path $dir | Out-Null
@{
    updatedAt = (Get-Date).ToUniversalTime().ToString('o')
    fiveHour  = @{ usedPercentage = 72; resetsAt = (Get-Date).AddHours(2).ToUniversalTime().ToString('o') }
    sevenDay  = @{ usedPercentage = 41; resetsAt = (Get-Date).AddDays(3).ToUniversalTime().ToString('o') }
} | ConvertTo-Json | Set-Content "$dir\snapshot.json"
```

---

## Xuất bản `.exe` & Bộ cài đặt

### Cách 1: Bộ cài đặt Inno Setup (`ClaudeQuotaTracker-Setup.exe`, khuyên dùng để chia sẻ)

Tạo file cài đặt gọn nhẹ (~1–2 MB). Khi người dùng cài đặt, nếu máy chưa có **.NET 8 Desktop Runtime**, trình cài đặt sẽ tự tải từ Microsoft (`aka.ms/dotnet/8.0/windowsdesktop-runtime-win-x64.exe`) và cài ngầm trước khi cài app:

```powershell
# Tự cài Inno Setup 6 qua winget nếu chưa có, rồi build ra out\installer\ClaudeQuotaTracker-Setup.exe
.\installer\build-installer.ps1 -InstallInnoSetup -Version 1.0.0
```

### Cách 2: 1 file `.exe` chạy thẳng (Self-contained, không cần .NET 8)

Đóng gói toàn bộ .NET 8 Windows Desktop Runtime + WPF native DLL + `statusline-bridge.ps1` vào **duy nhất 1 file `ClaudeQuotaTracker.exe`** (~154 MB):

```powershell
dotnet publish src\ClaudeQuotaTracker\ClaudeQuotaTracker.csproj -p:PublishProfile=FolderProfile
```

Hoặc trong Visual Studio: chuột phải project **`ClaudeQuotaTracker`** → **Publish…** → chọn profile **`FolderProfile`** → bấm **Publish**.

### Cách 3: 1 file `.exe` siêu nhẹ (Framework-dependent, ~300 KB)

Yêu cầu máy đích đã cài sẵn **.NET 8 Desktop Runtime**:

```powershell
dotnet publish src\ClaudeQuotaTracker\ClaudeQuotaTracker.csproj -p:PublishProfile=FrameworkDependent
```

File xuất ra nằm tại `out\publish-fd\ClaudeQuotaTracker.exe`.

---

## Kiểm thử tự động

Chạy toàn bộ unit test (xUnit):

```powershell
dotnet test ClaudeQuotaTracker.sln --verbosity normal
```

Bộ test trong `tests/ClaudeQuotaTracker.Tests/` kiểm tra đầy đủ:
- Phát hiện CLI (`claude.exe`, `claude.cmd`, `agy.exe`, thiếu 1 hoặc cả 2 CLI, tự chọn Gemini lần đầu, cài CLI muộn khi app đang chạy).
- Parse JSON `agy usage --json` (5h/weekly, thiếu `reset_time`, clamp 0–100%, gói không có 5h/weekly, chưa đăng nhập, timeout, lỗi mạng giữ cache, single-flight, an toàn khi `Dispose`).
- Đọc/ghi `SnapshotStore`, tương thích ngược `config.json`, sanitize cấu hình lỗi, trích xuất `statusline-bridge.ps1`, `AutoStartManager`, icon `.ico`.
- Công thức tính giờ pre-trigger, tạo lệnh `schtasks.exe`, format trạng thái popup, tooltip giới hạn `<= 63` ký tự, và bảng màu động Claude/Gemini.

---

## Cấu trúc project & Dữ liệu cục bộ

```text
claude_quota_tracker/
├─ ClaudeQuotaTracker.sln
├─ bridge/
│  └─ statusline-bridge.ps1               # Nguồn script bridge (được nhúng vào .exe)
├─ installer/
│  ├─ ClaudeQuotaTracker.iss              # Script Inno Setup 6 (tự tải .NET 8 nếu thiếu)
│  └─ build-installer.ps1                 # Script publish + đóng gói Setup.exe
├─ src/ClaudeQuotaTracker/
│  ├─ Assets/app.ico                      # Icon đa độ phân giải (16..256px)
│  ├─ Properties/PublishProfiles/
│  │  ├─ FolderProfile.pubxml             # Self-contained single-file .exe
│  │  └─ FrameworkDependent.pubxml        # Framework-dependent single-file .exe
│  ├─ App.xaml(.cs)                       # Khởi động, đồng bộ autostart/bridge/triggers
│  ├─ AppSettings.cs                      # Đọc/ghi & sanitize config.json
│  ├─ LlmProvider.cs                      # Định nghĩa Claude/Gemini & tìm CLI trên máy
│  ├─ QuotaHub.cs                         # Điều phối provider đang chọn & trạng thái cài đặt
│  ├─ AntigravityQuotaProvider.cs         # Poller `agy usage --json` + phân loại lỗi + cache
│  ├─ SnapshotModel.cs                    # Model dữ liệu quota 5h / 7d
│  ├─ SnapshotStore.cs                    # Đọc + FileSystemWatcher cho snapshot.json
│  ├─ BridgeScriptExtractor.cs            # Giải nén statusline-bridge.ps1 vào %AppData%
│  ├─ QuotaPalette.cs                     # Màu mức dùng, màu tray & đổi theme động
│  ├─ IconRenderer.cs                     # Vẽ icon dual-ring trên khay hệ thống
│  ├─ TrayIconManager.cs                  # NotifyIcon, context menu, toggle autostart/LLM
│  ├─ PopupWindow.xaml(.cs)               # Popup chuyển LLM, thanh tiến độ, mở CLI
│  ├─ SettingsWindow.xaml(.cs)            # Cửa sổ Settings (General / Triggers)
│  ├─ Theme.xaml                          # Dark theme dùng DynamicResource theo LLM
│  ├─ DarkTitleBar.cs                     # DWM dark title bar cho Windows 10/11
│  ├─ TriggerScheduler.cs                 # Tính giờ ca làm & đăng ký Windows Task Scheduler
│  └─ AutoStartManager.cs                 # Registry HKCU\...\Run
└─ tests/ClaudeQuotaTracker.Tests/        # Bộ unit test xUnit
```

**Dữ liệu runtime tại `%AppData%\ClaudeQuotaTracker\`**:
- `config.json`: LLM đang chọn, chu kỳ refresh, tuỳ chọn autostart và danh sách ca làm việc.
- `snapshot.json`: dữ liệu quota mới nhất của Claude Code.
- `snapshot-gemini.json`: cache quota mới nhất của Antigravity (Gemini).
- `statusline-bridge.ps1`: script cầu nối tự trích xuất để Claude Code gọi.
