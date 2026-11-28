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

# icon: a coffee cup with wifi "steam" (generated once; committed so other build tools can use it too)
if (-not (Test-Path $ico)) {
    Add-Type -AssemblyName System.Drawing
    $bmp = New-Object System.Drawing.Bitmap 48, 48
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(18, 22, 25))), 0, 0, 48, 48)
    $cream = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(242, 232, 213))
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $path.AddArc(11, 22, 8, 8, 180, 90); $path.AddArc(25, 22, 8, 8, 270, 90)      # cup top corners
    $path.AddArc(25, 30, 8, 8, 0, 90);  $path.AddArc(11, 30, 8, 8, 90, 90)        # cup bottom corners
    $path.CloseFigure()
    $g.FillPath($cream, $path)
    $handle = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(242, 232, 213)), 3
    $g.DrawArc($handle, 31, 25, 7, 9, 270, 180)                                    # handle
    $g.FillRectangle($cream, 9, 40, 26, 2)                                          # saucer
    $steam = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(79, 163, 255)), 3
    $steam.StartCap = 'Round'; $steam.EndCap = 'Round'
    $g.DrawArc($steam, 12, 5, 20, 20, 215, 110)                                     # wifi arcs as steam
    $g.DrawArc($steam, 17, 10, 10, 10, 215, 110)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(61, 220, 132))), 20, 16, 4, 4)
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
        'System.Windows.Forms.dll', 'System.Drawing.dll', 'System.Net.Http.dll', 'System.Web.Extensions.dll', 'Microsoft.CSharp.dll' |
        ForEach-Object { '/r:' + (Resolve-Ref $_) }

$sources   = Get-ChildItem (Join-Path $App 'src') -Filter *.cs | ForEach-Object { $_.FullName }
$resources = Get-ChildItem (Join-Path $App 'xaml') -Filter *.xaml | ForEach-Object { ('/resource:' + $_.FullName + ',NetCoffee.' + $_.Name) }

$cscArgs = @('/nologo', '/target:winexe', '/platform:anycpu', '/optimize+', '/warn:3', "/out:$out", "/win32icon:$ico") + $refs + $resources + $sources
& $csc @cscArgs
if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }

$size = [Math]::Round((Get-Item $out).Length / 1KB)
Write-Host "Built $out ($size KB)"
