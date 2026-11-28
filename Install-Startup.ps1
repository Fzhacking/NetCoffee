<#
  Install-Startup.ps1  (PowerShell edition)
  Copies the NetCoffee scripts to %LOCALAPPDATA%\NetCoffee, adds a Startup-folder shortcut so the
  widget launches at every sign-in (hidden console), adds a Desktop shortcut, and starts it right away.
  Imports settings and history from the app's earlier name (NetWidget) if found.
  Safe to re-run: stops a running instance, refreshes the files, keeps config.json and the log.

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File Install-Startup.ps1 [-NoDesktopShortcut]
#>
param([switch]$NoDesktopShortcut)
$ErrorActionPreference = 'Stop'
$Src  = Split-Path -Parent $MyInvocation.MyCommand.Path
$Dest = Join-Path $env:LOCALAPPDATA 'NetCoffee'
$files = 'NetCoffee.ps1', 'NetCoffee.Core.ps1', 'Start-NetCoffee.vbs', 'Install-Startup.ps1', 'Uninstall-Startup.ps1', 'README.md'

foreach ($f in $files) { if (-not (Test-Path (Join-Path $Src $f))) { throw "Missing $f next to this script." } }

# stop any running NetCoffee / NetWidget (so files can be refreshed; they share one instance lock)
$running = Get-CimInstance Win32_Process | Where-Object {
    ($_.Name -in 'powershell.exe', 'pwsh.exe' -and $_.CommandLine -match '\\Net(Coffee|Widget)\.ps1') -or $_.Name -eq 'NetCoffee.exe' }
foreach ($p in $running) { Write-Host "Stopping running instance (pid $($p.ProcessId))"; Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
if ($running) { Start-Sleep -Seconds 1 }

New-Item -ItemType Directory -Force -Path $Dest | Out-Null
foreach ($f in $files) { Copy-Item -Path (Join-Path $Src $f) -Destination (Join-Path $Dest $f) -Force }
if (Test-Path (Join-Path $Src 'NetCoffee.ico')) { Copy-Item (Join-Path $Src 'NetCoffee.ico') (Join-Path $Dest 'NetCoffee.ico') -Force }

# one-time import from the old NetWidget folder
$old = Join-Path $env:LOCALAPPDATA 'NetWidget'
if (Test-Path $old) {
    if ((Test-Path (Join-Path $old 'netwidget-log.csv')) -and -not (Test-Path (Join-Path $Dest 'netcoffee-log.csv'))) {
        Copy-Item (Join-Path $old 'netwidget-log.csv') (Join-Path $Dest 'netcoffee-log.csv'); Write-Host 'Imported history from NetWidget.'
    }
    if ((Test-Path (Join-Path $old 'config.json')) -and -not (Test-Path (Join-Path $Dest 'config.json'))) {
        Copy-Item (Join-Path $old 'config.json') (Join-Path $Dest 'config.json')
    }
    $oldLnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'NetWidget.lnk'
    if (Test-Path $oldLnk) { Remove-Item $oldLnk -Force; Write-Host 'Removed old NetWidget autostart shortcut.' }
}
if ((Test-Path (Join-Path $Src 'config.json')) -and -not (Test-Path (Join-Path $Dest 'config.json'))) {
    Copy-Item (Join-Path $Src 'config.json') (Join-Path $Dest 'config.json')
}

$vbs = Join-Path $Dest 'Start-NetCoffee.vbs'
$ico = Join-Path $Dest 'NetCoffee.ico'
$iconLoc = if (Test-Path $ico) { "$ico,0" } else { '%SystemRoot%\System32\netcenter.dll,0' }
$ws  = New-Object -ComObject WScript.Shell
function New-Lnk([string]$path, [string]$desc) {
    $lnk = $ws.CreateShortcut($path)
    $lnk.TargetPath       = 'wscript.exe'
    $lnk.Arguments        = '"' + $vbs + '"'
    $lnk.WorkingDirectory = $Dest
    $lnk.Description      = $desc
    $lnk.IconLocation     = $iconLoc
    $lnk.Save()
}
$startupLnk = Join-Path ([Environment]::GetFolderPath('Startup')) 'NetCoffee.lnk'
New-Lnk $startupLnk 'NetCoffee - internet connection and speed monitor'
$desktopLnk = Join-Path ([Environment]::GetFolderPath('DesktopDirectory')) 'NetCoffee.lnk'
if (-not $NoDesktopShortcut) { New-Lnk $desktopLnk 'NetCoffee - internet connection and speed monitor' }

Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + $vbs + '"')

Write-Host ''
Write-Host "Installed to : $Dest"
Write-Host "Autostart    : $startupLnk"
if (-not $NoDesktopShortcut) { Write-Host "Desktop      : $desktopLnk" }
Write-Host "Config       : $Dest\config.json"
Write-Host "Log          : $Dest\netcoffee-log.csv"
Write-Host 'NetCoffee is now running and will start at every sign-in.'
Write-Host 'Tip: the NetCoffee.exe edition adds a History window for all of this data.'
