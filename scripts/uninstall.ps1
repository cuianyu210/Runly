$ErrorActionPreference = "Stop"

# Keep this script ASCII for Windows PowerShell and irm | iex. Decode display text only.
$T = if ((Get-UICulture).TwoLetterISOLanguageName -eq "zh") {
    @{
        title = "=== Runly \u5378\u8f7d\u7a0b\u5e8f ==="
        notInstalled = "\u672a\u5b89\u88c5 Runly\u3002"
        associations = "\u6b63\u5728\u79fb\u9664 Runly \u7684\u6587\u4ef6\u5173\u8054\u2026"
        settingsFailed = "Runly \u8bbe\u7f6e\u672a\u80fd\u5b8c\u6210\u5378\u8f7d\u6b65\u9aa4\uff1a{0}"
        removing = "\u6b63\u5728\u5220\u9664 {0}\u2026"
        removeData = "\u662f\u5426\u540c\u65f6\u5220\u9664 Runly \u7684\u8bbe\u7f6e\u3001\u65e5\u5fd7\u3001\u4fe1\u4efb\u8bb0\u5f55\u548c\u5907\u4efd\uff1f\uff08y/N\uff09"
        dataRemoved = "\u5df2\u5220\u9664 Runly \u7528\u6237\u6570\u636e\u3002"
        dataKept = "Runly \u7528\u6237\u6570\u636e\u5df2\u4fdd\u7559\u5728 {0}\u3002"
        done = "Runly \u5df2\u5378\u8f7d\u3002"
    }
} else {
    @{
        title = "=== Runly Uninstaller ==="
        notInstalled = "Runly is not installed."
        associations = "Removing Runly file associations..."
        settingsFailed = "Runly Settings could not complete its uninstall step: {0}"
        removing = "Removing {0}..."
        removeData = "Remove Runly settings, logs, trust data, and backups too? (y/N)"
        dataRemoved = "Runly user data removed."
        dataKept = "Runly user data was kept at {0}."
        done = "Runly was uninstalled."
    }
}
foreach ($key in @($T.Keys)) { $T[$key] = [regex]::Unescape($T[$key]) }

$programPath = if ($PSScriptRoot -and (Test-Path -LiteralPath (Join-Path $PSScriptRoot "RunlySettings.exe"))) {
    $PSScriptRoot
} else {
    Join-Path $env:LOCALAPPDATA "Programs\Runly"
}
$dataPath = Join-Path $env:APPDATA "Runly"
$desktopShortcut = Join-Path ([Environment]::GetFolderPath([Environment+SpecialFolder]::DesktopDirectory)) "Runly.lnk"

Write-Host $T.title -ForegroundColor Yellow

if (-not (Test-Path -LiteralPath $programPath)) {
    if (Test-Path -LiteralPath $desktopShortcut) {
        Remove-Item -LiteralPath $desktopShortcut -Force -ErrorAction SilentlyContinue
    }
    Write-Host $T.notInstalled -ForegroundColor DarkGray
    exit 0
}

$settingsExe = Join-Path $programPath "RunlySettings.exe"
if (Test-Path -LiteralPath $settingsExe) {
    Write-Host $T.associations -ForegroundColor Cyan
    try {
        & $settingsExe --uninstall 2>&1
    } catch {
        Write-Warning ($T.settingsFailed -f $_)
    }
}

if (Test-Path -LiteralPath $desktopShortcut) {
    Remove-Item -LiteralPath $desktopShortcut -Force -ErrorAction SilentlyContinue
}

Write-Host ($T.removing -f $programPath) -ForegroundColor Cyan
Remove-Item -LiteralPath $programPath -Recurse -Force

if (Test-Path -LiteralPath $dataPath) {
    $response = Read-Host $T.removeData
    if ($response -match '^(y|yes)$') {
        Remove-Item -LiteralPath $dataPath -Recurse -Force
        Write-Host $T.dataRemoved -ForegroundColor Green
    } else {
        Write-Host ($T.dataKept -f $dataPath) -ForegroundColor DarkGray
    }
}

Write-Host $T.done -ForegroundColor Green
