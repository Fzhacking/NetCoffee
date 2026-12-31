<#
  installer\build.ps1 - builds app\dist\NetCoffee-Setup.exe, the installer you hand to other people.

  It rebuilds app\dist\NetCoffee.exe first (app\build.ps1), then compiles Installer.cs with that exe
  and the icon embedded inside it. Uses the C# compiler that ships inside Windows: no Visual Studio,
  .NET SDK or installer toolkit needed.

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File .\installer\build.ps1
#>
$ErrorActionPreference = 'Stop'
$Here = Split-Path -Parent $MyInvocation.MyCommand.Path
$App  = Join-Path (Split-Path -Parent $Here) 'app'

& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $App 'build.ps1')
if ($LASTEXITCODE -ne 0) { throw "app\build.ps1 failed" }

$fw  = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fw 'csc.exe'))) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found under $env:WINDIR\Microsoft.NET - .NET Framework 4.x is required." }

$exe = Join-Path $App 'dist\NetCoffee.exe'
$ico = Join-Path $App 'app.ico'
$out = Join-Path $App 'dist\NetCoffee-Setup.exe'

$refs = 'System.dll', 'System.Core.dll', 'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Web.Extensions.dll', 'Microsoft.CSharp.dll' |
        ForEach-Object { '/r:' + (Join-Path $fw $_) }

$cscArgs = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warn:3', "/out:$out", "/win32icon:$ico",
             "/resource:$exe,NetCoffeeSetup.NetCoffee.exe", "/resource:$ico,NetCoffeeSetup.app.ico") + $refs + (Join-Path $Here 'Installer.cs')
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

$size = [Math]::Round((Get-Item $out).Length / 1KB)
Write-Host "Built $out ($size KB)"
