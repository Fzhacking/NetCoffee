<#
  build.ps1 - builds dist\NetCoffee.exe with the C# compiler that ships inside Windows
  (.NET Framework 4.x, present on every Windows 10/11 PC). No Visual Studio or .NET SDK needed.

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
  The exe is portable: run it from anywhere. On first run it offers to copy itself to
  %LOCALAPPDATA%\NetCoffee, start with Windows and add a Desktop shortcut.
#>
$ErrorActionPreference = 'Stop'
$App  = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fw 'csc.exe'))) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc  = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found under $env:WINDIR\Microsoft.NET - .NET Framework 4.x is required." }

$dist = Join-Path $App 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$out  = Join-Path $dist 'NetCoffee.exe'
$ico  = Join-Path $App 'app.ico'

# icon: coffee cup with wifi "steam" (multi-size, drawn by make-icon.ps1; committed so other build tools can use it too)
if (-not (Test-Path $ico)) { & powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $App "make-icon.ps1") }

# reference assemblies: root framework dir first, then its WPF subfolder
function Resolve-Ref([string]$name) {
    foreach ($d in @($fw, (Join-Path $fw 'WPF'))) { $p = Join-Path $d $name; if (Test-Path $p) { return $p } }
    throw "Reference assembly not found: $name"
}
$refs = 'System.dll', 'System.Core.dll', 'System.Xaml.dll', 'WindowsBase.dll', 'PresentationCore.dll', 'PresentationFramework.dll',
        'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll', 'System.Web.Extensions.dll', 'Microsoft.CSharp.dll' |
        ForEach-Object { '/r:' + (Resolve-Ref $_) }

$sources   = Get-ChildItem (Join-Path $App 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$resources = Get-ChildItem (Join-Path $App 'xaml') -Filter *.xaml | ForEach-Object { ('/resource:' + $_.FullName + ',NetCoffee.' + $_.Name) }
$resources += ('/resource:' + $ico + ',NetCoffee.app.ico')   # same icon, reachable at runtime for the shortcut, title bar and tray

$cscArgs = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warn:3', "/out:$out", "/win32icon:$ico") + $refs + $resources + $sources
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

$size = [Math]::Round((Get-Item $out).Length / 1KB)
Write-Host "Built $out ($size KB)"
