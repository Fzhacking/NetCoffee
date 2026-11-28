<#
  build.ps1 - builds dist\NetWidget.exe with the C# compiler that ships inside Windows
  (.NET Framework 4.x, present on every Windows 10/11 PC). No Visual Studio or .NET SDK needed.

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
  The exe is portable: copy it anywhere and run it. Settings/log live in %LOCALAPPDATA%\NetWidget.
#>
$ErrorActionPreference = 'Stop'
$App  = Split-Path -Parent $MyInvocation.MyCommand.Path
$fw   = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319'
if (-not (Test-Path (Join-Path $fw 'csc.exe'))) { $fw = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319' }
$csc  = Join-Path $fw 'csc.exe'
if (-not (Test-Path $csc)) { throw "csc.exe not found under $env:WINDIR\Microsoft.NET - .NET Framework 4.x is required." }

$dist = Join-Path $App 'dist'
New-Item -ItemType Directory -Force $dist | Out-Null
$out  = Join-Path $dist 'NetWidget.exe'
$ico  = Join-Path $App 'app.ico'

# icon (generated once; commit it so other build tools can use it too)
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap 48, 48
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(18, 22, 25))), 1, 1, 46, 46)
    $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(79, 163, 255)), 4
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'
    $g.DrawArc($pen, 8, 10, 32, 32, 215, 110)     # outer wifi arc
    $g.DrawArc($pen, 15, 17, 18, 18, 215, 110)    # inner arc
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(61, 220, 132))), 20, 28, 8, 8)
    $g.Dispose()
    $icon = [System.Drawing.Icon]::FromHandle($bmp.GetHicon())
    $fs = [System.IO.File]::Create($ico); $icon.Save($fs); $fs.Close()
}

# reference assemblies: root framework dir first, then its WPF subfolder
function Resolve-Ref([string]$name) {
    foreach ($d in @($fw, (Join-Path $fw 'WPF'))) { $p = Join-Path $d $name; if (Test-Path $p) { return $p } }
    throw "Reference assembly not found: $name"
}
$refs = 'System.dll', 'System.Core.dll', 'System.Xaml.dll', 'WindowsBase.dll', 'PresentationCore.dll', 'PresentationFramework.dll',
        'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll', 'System.Web.Extensions.dll' |
        ForEach-Object { '/r:' + (Resolve-Ref $_) }

$sources   = Get-ChildItem (Join-Path $App 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$resources = @(
    ('/resource:' + (Join-Path $App 'xaml\MainCard.xaml') + ',NetWidget.MainCard.xaml'),
    ('/resource:' + (Join-Path $App 'xaml\SettingsWindow.xaml') + ',NetWidget.SettingsWindow.xaml')
)

$cscArgs = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warn:3', "/out:$out", "/win32icon:$ico") + $refs + $resources + $sources
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

$size = [Math]::Round((Get-Item $out).Length / 1KB)
Write-Host "Built $out ($size KB)"
