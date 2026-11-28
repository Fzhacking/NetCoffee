<#
  Install-Startup.ps1
  Copies NetWidget to %LOCALAPPDATA%\NetWidget, adds a Startup-folder shortcut so it launches
  at every sign-in (hidden console), and starts it right away.
  Safe to re-run: it stops a running instance, refreshes the files and keeps config.json / the log.

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File Install-Startup.ps1
#>
$ErrorActionPreference = 'Stop'
$Src  = Split-Path -Parent $MyInvocation.MyCommand.Path
$Dest = Join-Path $env:LOCALAPPDATA 'NetWidget'
$files = 'NetWidget.ps1', 'NetWidget.Core.ps1', 'Start-NetWidget.vbs', 'Install-Startup.ps1', 'Uninstall-Startup.ps1', 'README.md'

foreach ($f in $files) { if (-not (Test-Path (Join-Path $Src $f))) { throw "Missing $f next to this script." } }

# stop a running instance (so the files can be refreshed)
$running = Get-CimInstance Win32_Process -Filter "Name = 'powershell.exe' OR Name = 'pwsh.exe'" |
           Where-Object { $_.CommandLine -like '*NetWidget.ps1*' }
foreach ($p in $running) { Write-Host "Stopping running NetWidget (pid $($p.ProcessId))"; Stop-Process -Id $p.ProcessId -Force -ErrorAction SilentlyContinue }
if ($running) { Start-Sleep -Seconds 1 }

New-Item -ItemType Directory -Force -Path $Dest | Out-Null
foreach ($f in $files) { Copy-Item -Path (Join-Path $Src $f) -Destination (Join-Path $Dest $f) -Force }
if ((Test-Path (Join-Path $Src 'config.json')) -and -not (Test-Path (Join-Path $Dest 'config.json'))) {
    Copy-Item (Join-Path $Src 'config.json') (Join-Path $Dest 'config.json')
}

# Startup shortcut -> wscript Start-NetWidget.vbs (no console flash)
$startup = [Environment]::GetFolderPath('Startup')
$lnkPath = Join-Path $startup 'NetWidget.lnk'
$vbs     = Join-Path $Dest 'Start-NetWidget.vbs'
$ws = New-Object -ComObject WScript.Shell
$lnk = $ws.CreateShortcut($lnkPath)
$lnk.TargetPath       = 'wscript.exe'
$lnk.Arguments        = '"' + $vbs + '"'
$lnk.WorkingDirectory = $Dest
$lnk.Description      = 'NetWidget - internet connection and speed monitor'
$lnk.IconLocation     = '%SystemRoot%\System32\netcenter.dll,0'
$lnk.Save()

Start-Process -FilePath 'wscript.exe' -ArgumentList ('"' + $vbs + '"')

Write-Host ''
Write-Host "Installed to : $Dest"
Write-Host "Autostart    : $lnkPath"
Write-Host "Config       : $Dest\config.json  (created on first position change / menu toggle)"
Write-Host "Log          : $Dest\netwidget-log.csv"
Write-Host 'NetWidget is now running and will start at every sign-in.'
