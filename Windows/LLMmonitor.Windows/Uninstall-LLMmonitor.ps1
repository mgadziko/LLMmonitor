$ErrorActionPreference = 'Stop'
$destination = Join-Path $env:LOCALAPPDATA 'Programs\LLMmonitor'
$desktopShortcut = Join-Path ([Environment]::GetFolderPath('Desktop')) 'LLMmonitor.lnk'
$startShortcut = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\LLMmonitor.lnk'
$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LLMmonitor'

Get-Process -Name LLMmonitor -ErrorAction SilentlyContinue | Stop-Process -Force
foreach ($shortcut in @($desktopShortcut, $startShortcut)) {
    if (Test-Path -LiteralPath $shortcut) { Remove-Item -LiteralPath $shortcut -Force }
}
if (Test-Path $uninstallKey) { Remove-Item -Path $uninstallKey -Recurse -Force }
if (Test-Path -LiteralPath $destination) { Remove-Item -LiteralPath $destination -Recurse -Force }
Write-Output 'LLMmonitor was removed.'
