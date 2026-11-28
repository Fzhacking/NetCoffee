<#
  Uninstall-Startup.ps1
  Stops NetWidget and removes the Startup shortcut. Add -RemoveData to also delete
  %LOCALAPPDATA%\NetWidget (program files, config.json and the CSV log).

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File Uninstall-Startup.ps1 [-RemoveData]
#>
param([switch]$RemoveData)
$ErrorActionPreference = 'Stop'
$Dest = Join-Path $env:LOCALAPPDATA 'NetWidget'

$running = Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe' OR Name = 'pwsh.exe'" |
           Where-Object { $_.CommandLine -like '*NetWidget.ps1*' }
foreach ($p in $running) { Write-Host "Stopping NetWidget (pid $($p.ProcessId))"; Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }

$lnkPath = Join-Path ([Environment]::GetFolderPath('Startup')) 'NetWidget.lnk'
if (Test-Path $lnkPath) { Remove-Item $lnkPath -Force; Write-Host "Removed autostart shortcut: $lnkPath" } else { Write-Host 'No autostart shortcut found.' }

if ($RemoveData) {
    if (Test-Path $Dest) { Start-Sleep -Seconds 1; Remove-Item $Dest -Recurse -Force; Write-Host "Removed $Dest" }
} else {
    Write-Host "Kept $Dest (config and log). Re-run with -RemoveData to delete it."
}
