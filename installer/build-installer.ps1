param(
    [string]$Version = "1.0.0",
    [switch]$InstallInnoSetup
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$csprojPath = Join-Path $repoRoot "src\ClaudeQuotaTracker\ClaudeQuotaTracker.csproj"
$issPath = Join-Path $PSScriptRoot "ClaudeQuotaTracker.iss"
$publishDir = Join-Path $repoRoot "out\publish-fd"
$installerOut = Join-Path $repoRoot "out\installer\ClaudeQuotaTracker-Setup.exe"

function Find-Iscc {
    $cmd = Get-Command ISCC.exe -ErrorAction SilentlyContinue
    if ($cmd) { return $cmd.Source }

    $candidates = @(
        "${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe",
        "$env:ProgramFiles\Inno Setup 6\ISCC.exe",
        "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe"
    )
    foreach ($candidate in $candidates) {
        if (Test-Path $candidate) { return $candidate }
    }
    return $null
}

Write-Host "Publishing framework-dependent single-file executable..."
& dotnet publish $csprojPath -p:PublishProfile=FrameworkDependent
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

$publishedExe = Join-Path $publishDir "ClaudeQuotaTracker.exe"
if (-not (Test-Path $publishedExe)) {
    Write-Error "Expected published executable not found at $publishedExe"
    exit 1
}

$iscc = Find-Iscc
if (-not $iscc -and $InstallInnoSetup) {
    Write-Host "Inno Setup 6 not found. Installing via winget..."
    & winget install --id JRSoftware.InnoSetup -e --accept-package-agreements --accept-source-agreements
    $iscc = Find-Iscc
}

if (-not $iscc) {
    Write-Warning "Inno Setup 6 (ISCC.exe) is not installed."
    Write-Host "Framework-dependent executable is ready at: $publishedExe"
    Write-Host "To build the setup installer, install Inno Setup 6 and re-run:"
    Write-Host "  winget install --id JRSoftware.InnoSetup -e"
    Write-Host "  .\installer\build-installer.ps1 -Version $Version"
    exit 1
}

Write-Host "Compiling installer with Inno Setup ($iscc)..."
& $iscc "/DMyAppVersion=$Version" $issPath
if ($LASTEXITCODE -ne 0) { exit $LASTEXITCODE }

if (Test-Path $installerOut) {
    $sizeKb = [Math]::Round((Get-Item $installerOut).Length / 1KB, 1)
    Write-Host "Installer created: $installerOut ($sizeKb KB)"
}
