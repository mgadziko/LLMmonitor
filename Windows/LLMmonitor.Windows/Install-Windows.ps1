param(
    [string]$SourceExe = (Join-Path $PSScriptRoot 'LLMmonitor.exe')
)

$ErrorActionPreference = 'Stop'
if (-not (Test-Path -LiteralPath $SourceExe)) { throw "LLMmonitor.exe not found: $SourceExe" }

$destination = Join-Path $env:LOCALAPPDATA 'Programs\LLMmonitor'
New-Item -ItemType Directory -Force -Path $destination | Out-Null
Copy-Item -LiteralPath $SourceExe -Destination (Join-Path $destination 'LLMmonitor.exe') -Force
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'Uninstall-LLMmonitor.ps1') -Destination (Join-Path $destination 'Uninstall-LLMmonitor.ps1') -Force

$shell = New-Object -ComObject WScript.Shell
$desktop = [Environment]::GetFolderPath('Desktop')
$programs = Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs'
foreach ($shortcutPath in @((Join-Path $desktop 'LLMmonitor.lnk'), (Join-Path $programs 'LLMmonitor.lnk'))) {
    $shortcut = $shell.CreateShortcut($shortcutPath)
    $shortcut.TargetPath = Join-Path $destination 'LLMmonitor.exe'
    $shortcut.WorkingDirectory = $destination
    $shortcut.Description = 'Monitor LLM services on the local network'
    $shortcut.Save()
}

$uninstallKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\LLMmonitor'
New-Item -Path $uninstallKey -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name DisplayName -Value 'LLMmonitor' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name DisplayVersion -Value '1.0.0' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name Publisher -Value 'LLMmonitor' -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name InstallLocation -Value $destination -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name DisplayIcon -Value (Join-Path $destination 'LLMmonitor.exe') -PropertyType String -Force | Out-Null
$uninstallCommand = 'powershell.exe -NoProfile -ExecutionPolicy Bypass -File "' + (Join-Path $destination 'Uninstall-LLMmonitor.ps1') + '"'
New-ItemProperty -Path $uninstallKey -Name UninstallString -Value $uninstallCommand -PropertyType String -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name NoModify -Value 1 -PropertyType DWord -Force | Out-Null
New-ItemProperty -Path $uninstallKey -Name NoRepair -Value 1 -PropertyType DWord -Force | Out-Null

Write-Output "Installed to $destination"
Write-Output 'Registered in Windows Installed apps and the Start menu.'
