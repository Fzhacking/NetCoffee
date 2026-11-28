<#
  Uninstall-Startup.ps1
  Stops NetCoffee (either edition), removes the Startup and Desktop shortcuts and the autostart
  registry entry. Add -RemoveData to also delete %LOCALAPPDATA%\NetCoffee (program files,
  config.json and the CSV log). Also cleans up leftovers from the app's earlier name, NetWidget.

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File Uninstall-Startup.ps1 [-RemoveData]
#>
param([switch]$RemoveData)
$ErrorActionPreference = 'Stop'

$running = Get-CimInstance Win32_Process | Where-Object {
    ($_.Name -in 'powershell.exe', 'pwsh.exe' -and $_.CommandLine -match '\\Net(Coffee|Widget)\.ps1') -or $_.Name -in 'NetCoffee.exe', 'NetWidget.exe' }
foreach ($p in $running) { Write-Host "Stopping $($p.Name) (pid $($p.ProcessId))"; Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }

foreach ($name in 'NetCoffee', 'NetWidget') {
    foreach ($folder in ([Environment]::GetFolderPath('Startup')), ([Environment]::GetFolderPath('DesktopDirectory'))) {
        $lnk = Join-Path $folder "$name.lnk"
        if (Test-Path $lnk) { Remove-Item $lnk -Force; Write-Host "Removed $lnk" }
    }
    Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name $name -ErrorAction SilentlyContinue
}

if ($RemoveData) {
    foreach ($name in 'NetCoffee', 'NetWidget') {
        $d = Join-Path $env:LOCALAPPDATA $name
        if (Test-Path $d) { Start-Sleep -Seconds 1; Remove-Item $d -Recurse -Force; Write-Host "Removed $d" }
    }
} else {
    Write-Host "Kept $env:LOCALAPPDATA\NetCoffee (config and log). Re-run with -RemoveData to delete it."
}
