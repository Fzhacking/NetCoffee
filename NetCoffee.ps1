<#
  NetCoffee - always-on internet monitor for the Windows desktop.

  * Connectivity check every 30 s  (online / limited / offline, ping)
  * Speed test every 60 s          (download, upload, latency, jitter)
  * Uptime %, outage count, current/last outage duration, ISP and public IP
  * Translucent draggable card + tray icon; right-click either for the menu
  * Everything configurable in config.json next to this script

  Run:  powershell -NoProfile -ExecutionPolicy Bypass -STA -File NetCoffee.ps1
        or double-click Start-NetCoffee.vbs (no console window)
#>
#Requires -Version 5.1
$ErrorActionPreference = 'Stop'
$Root = Split-Path -Parent $MyInvocation.MyCommand.Path

# ---------------------------------------------------------------- single instance
$mutex = New-Object System.Threading.Mutex($false, 'Local\NetCoffee_SingleInstance')
if (-not $mutex.WaitOne(0, $false)) { exit 0 }

Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase, System.Windows.Forms, System.Drawing

# ---------------------------------------------------------------- config
$ConfigPath = Join-Path $Root 'config.json'
$cfg = [ordered]@{
    CheckIntervalSec = 30          # connectivity check cadence
    SpeedIntervalSec = 60          # speed test cadence (measured start-to-start)
    DownloadBytes    = 10000000    # 10 MB per download test
    UploadBytes      = 2000000     # 2 MB per upload test
    Topmost          = $true       # float above other windows
    Opacity          = 0.95
    Left             = $null       # remembered window position
    Top              = $null
    LogToCsv         = $true       # append every result to netcoffee-log.csv
}
if (Test-Path $ConfigPath) {
    try {
        $saved = Get-Content $ConfigPath -Raw | ConvertFrom-Json
        foreach ($p in $saved.PSObject.Properties) { if ($cfg.Contains($p.Name)) { $cfg[$p.Name] = $p.Value } }
    } catch { }
}
function Save-Config { try { $cfg | ConvertTo-Json | Set-Content -Path $ConfigPath -Encoding UTF8 } catch { } }

# ---------------------------------------------------------------- shared state (UI thread <-> workers)
$sync = [hashtable]::Synchronized(@{})
$sync.Stop           = $false
$sync.CorePath       = Join-Path $Root 'NetCoffee.Core.ps1'
$sync.LogPath        = Join-Path $Root 'netcoffee-log.csv'
$sync.Config         = @{}; foreach ($k in $cfg.Keys) { $sync.Config[$k] = $cfg[$k] }
$sync.Conn           = $null      # last connectivity result
$sync.Speed          = $null      # last speed test result
$sync.SpeedBusy      = $false
$sync.SpeedNote      = $null
$sync.RunSpeedNow    = $false
$sync.RunCheckNow    = $false
$sync.NextSpeedAt    = (Get-Date).AddSeconds(5)
$sync.Meta           = $null
$sync.MetaTime       = [datetime]::MinValue
$sync.History        = [System.Collections.ArrayList]::Synchronized([System.Collections.ArrayList]::new())
$sync.HistoryVersion = 0
$sync.WorkerError    = $null
$sync.Stats = [hashtable]::Synchronized(@{
    StartedAt = (Get-Date); Checks = 0; Online = 0; Outages = 0
    OutageStart = $null; LastOutageStart = $null; LastOutageEnd = $null; LastOutageSec = $null; DowntimeSec = 0.0
})

# ---------------------------------------------------------------- background workers
$ConnWorker = {
    $ErrorActionPreference = 'Stop'
    . $sync.CorePath
    while (-not $sync.Stop) {
        try {
            $r   = Test-Connectivity
            $st  = $sync.Stats
            $now = $r.Time
            $st.Checks++
            $wasDown = ($null -ne $st.OutageStart)
            if ($r.Status -eq 'Online') {
                $st.Online++
                if ($wasDown) {
                    $dur = ($now - $st.OutageStart).TotalSeconds
                    $st.LastOutageEnd = $now; $st.LastOutageSec = $dur; $st.DowntimeSec += $dur; $st.OutageStart = $null
                }
            } elseif (-not $wasDown) {
                $st.OutageStart = $now; $st.LastOutageStart = $now; $st.Outages++
            }
            $sync.Conn = $r
            $sync.WorkerError = $null
            if ($sync.Config.LogToCsv) { Write-NetLog $sync.LogPath 'check' $r.Status $r.PingMs '' '' '' '' }
        } catch { $sync.WorkerError = 'Check failed: ' + $_.Exception.Message }
        $deadline = (Get-Date).AddSeconds([int]$sync.Config.CheckIntervalSec)
        while (-not $sync.Stop -and -not $sync.RunCheckNow -and (Get-Date) -lt $deadline) { Start-Sleep -Milliseconds 250 }
        $sync.RunCheckNow = $false
    }
}

$SpeedWorker = {
    $ErrorActionPreference = 'Stop'
    . $sync.CorePath
    while (-not $sync.Stop) {
        while (-not $sync.Stop -and -not $sync.RunSpeedNow -and (Get-Date) -lt $sync.NextSpeedAt) { Start-Sleep -Milliseconds 250 }
        if ($sync.Stop) { break }
        $sync.RunSpeedNow = $false
        $startedAt = Get-Date
        $sync.SpeedBusy = $true
        try {
            $conn = $sync.Conn
            if ($conn -and $conn.Status -eq 'Offline') {
                $sync.SpeedNote = 'Speed test skipped - offline'
                if ($sync.Config.LogToCsv) { Write-NetLog $sync.LogPath 'speed' 'Offline' '' '' '' '' 'skipped' }
            } else {
                if (((Get-Date) - $sync.MetaTime).TotalMinutes -ge 10) {
                    $m = Get-NetMeta
                    if ($m) {
                        $sync.Meta = $m; $sync.MetaTime = Get-Date
                        $key = "$($m.Ip)|$($m.Isp)"
                        if ($sync.Config.LogToCsv -and $key -ne $sync.LastMetaKey) {
                            $sync.LastMetaKey = $key
                            $loc = (@($m.City, $m.Country) | Where-Object { $_ }) -join ', '
                            Write-NetLog $sync.LogPath 'meta' $(if ($conn) { $conn.Status } else { '' }) '' '' '' '' "ip=$($m.Ip);isp=$($m.Isp);loc=$loc"
                        }
                    }
                }
                $r = Invoke-SpeedTest ([long]$sync.Config.DownloadBytes) ([long]$sync.Config.UploadBytes)
                $sync.Speed = $r
                if ($null -ne $r.Down) {
                    [void]$sync.History.Add(@{ Time = $r.Time; Down = $r.Down; Up = $r.Up })
                    while ($sync.History.Count -gt 60) { $sync.History.RemoveAt(0) }
                    $sync.HistoryVersion++
                }
                $sync.SpeedNote = if ($r.Error) { 'Speed test error: ' + $r.Error } else { $null }
                if ($sync.Config.LogToCsv) {
                    $status = if ($conn) { $conn.Status } else { '' }
                    $note = if ($r.Error) { $r.Error } elseif ($r.Server -eq 'Backup') { 'backup server' } else { '' }
                    Write-NetLog $sync.LogPath 'speed' $status $r.Latency $r.Jitter $r.Down $r.Up $note
                }
            }
        } catch { $sync.SpeedNote = 'Speed test error: ' + $_.Exception.Message }
        $sync.SpeedBusy = $false
        $next = $startedAt.AddSeconds([int]$sync.Config.SpeedIntervalSec)
        if ($next -lt (Get-Date).AddSeconds(5)) { $next = (Get-Date).AddSeconds(5) }
        $sync.NextSpeedAt = $next
    }
}

function Start-Worker([scriptblock]$body) {
    $rs = [runspacefactory]::CreateRunspace()
    $rs.ApartmentState = 'MTA'
    $rs.ThreadOptions  = 'ReuseThread'
    $rs.Open()
    $rs.SessionStateProxy.SetVariable('sync', $sync)
    $ps = [powershell]::Create()
    $ps.Runspace = $rs
    [void]$ps.AddScript($body.ToString())
    $handle = $ps.BeginInvoke()
    return @{ PS = $ps; RS = $rs; Handle = $handle }
}

# ---------------------------------------------------------------- UI
[xml]$xaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="NetCoffee" Width="280" SizeToContent="Height"
        WindowStyle="None" AllowsTransparency="True" Background="Transparent"
        ResizeMode="NoResize" ShowInTaskbar="False" Topmost="True"
        FontFamily="Segoe UI" TextOptions.TextFormattingMode="Display" UseLayoutRounding="True">
  <Window.Resources>
    <Style x:Key="Lbl" TargetType="TextBlock">
      <Setter Property="Foreground" Value="#8899A6"/>
      <Setter Property="FontSize" Value="10"/>
      <Setter Property="FontWeight" Value="SemiBold"/>
    </Style>
    <Style x:Key="Val" TargetType="TextBlock">
      <Setter Property="Foreground" Value="#E8EEF2"/>
      <Setter Property="FontSize" Value="13"/>
      <Setter Property="TextTrimming" Value="CharacterEllipsis"/>
    </Style>
    <Style x:Key="Unit" TargetType="TextBlock">
      <Setter Property="Foreground" Value="#8899A6"/>
      <Setter Property="FontSize" Value="11"/>
      <Setter Property="VerticalAlignment" Value="Bottom"/>
      <Setter Property="Margin" Value="4,0,0,6"/>
    </Style>
  </Window.Resources>
  <Border x:Name="Card" Margin="12" CornerRadius="14" Background="#EE121619" BorderBrush="#33FFFFFF" BorderThickness="1" Padding="16">
    <Border.Effect><DropShadowEffect BlurRadius="16" ShadowDepth="0" Opacity="0.5"/></Border.Effect>
    <StackPanel>
      <Grid>
        <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="Auto"/></Grid.ColumnDefinitions>
        <StackPanel Orientation="Horizontal">
          <Ellipse x:Name="StatusDot" Width="10" Height="10" Fill="#8899A6" VerticalAlignment="Center" Margin="0,0,8,0"/>
          <TextBlock x:Name="StatusText" Text="CHECKING..." Foreground="#8899A6" FontSize="13" FontWeight="SemiBold" VerticalAlignment="Center"/>
        </StackPanel>
        <StackPanel Grid.Column="1" Orientation="Horizontal">
          <TextBlock x:Name="ClockText" Text="" Foreground="#8899A6" FontSize="11" VerticalAlignment="Center"/>
          <Button x:Name="SettingsBtn" Content="&#x2699;" ToolTip="Settings (intervals, test size, opacity)" Margin="8,0,0,0" Padding="0"
                  Width="22" Height="22" FontSize="15" Foreground="#8899A6" Background="Transparent" BorderThickness="0" Cursor="Hand">
            <Button.Template>
              <ControlTemplate TargetType="Button">
                <Border x:Name="bg" CornerRadius="6" Background="Transparent">
                  <ContentPresenter HorizontalAlignment="Center" VerticalAlignment="Center"/>
                </Border>
                <ControlTemplate.Triggers>
                  <Trigger Property="IsMouseOver" Value="True">
                    <Setter TargetName="bg" Property="Background" Value="#22FFFFFF"/>
                    <Setter Property="Foreground" Value="#FFFFFF"/>
                  </Trigger>
                </ControlTemplate.Triggers>
              </ControlTemplate>
            </Button.Template>
          </Button>
        </StackPanel>
      </Grid>

      <Grid Margin="0,14,0,0">
        <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
        <StackPanel Grid.Column="0">
          <TextBlock Text="&#x2193; DOWNLOAD" Style="{StaticResource Lbl}"/>
          <StackPanel Orientation="Horizontal">
            <TextBlock x:Name="DownText" Text="--" Foreground="#FFFFFF" FontSize="28" FontWeight="Light"/>
            <TextBlock Text="Mbps" Style="{StaticResource Unit}"/>
          </StackPanel>
        </StackPanel>
        <StackPanel Grid.Column="1">
          <TextBlock Text="&#x2191; UPLOAD" Style="{StaticResource Lbl}"/>
          <StackPanel Orientation="Horizontal">
            <TextBlock x:Name="UpText" Text="--" Foreground="#FFFFFF" FontSize="28" FontWeight="Light"/>
            <TextBlock Text="Mbps" Style="{StaticResource Unit}"/>
          </StackPanel>
        </StackPanel>
      </Grid>

      <Canvas x:Name="SparkCanvas" Height="34" Margin="0,6,0,0" Background="Transparent" ClipToBounds="True"
              ToolTip="Download speed, last 30 tests"/>
      <TextBlock x:Name="TestText" Text="First speed test starting..." Foreground="#8899A6" FontSize="10" Margin="0,4,0,0"/>

      <Grid Margin="0,12,0,0">
        <Grid.ColumnDefinitions><ColumnDefinition Width="*"/><ColumnDefinition Width="*"/></Grid.ColumnDefinitions>
        <Grid.RowDefinitions><RowDefinition/><RowDefinition/><RowDefinition/><RowDefinition/></Grid.RowDefinitions>
        <StackPanel Grid.Row="0" Grid.Column="0" Margin="0,0,8,8">
          <TextBlock Text="PING" Style="{StaticResource Lbl}"/>
          <TextBlock x:Name="PingText" Text="--" Style="{StaticResource Val}"/>
        </StackPanel>
        <StackPanel Grid.Row="0" Grid.Column="1" Margin="0,0,0,8">
          <TextBlock Text="JITTER" Style="{StaticResource Lbl}"/>
          <TextBlock x:Name="JitterText" Text="--" Style="{StaticResource Val}"/>
        </StackPanel>
        <StackPanel Grid.Row="1" Grid.Column="0" Margin="0,0,8,8">
          <TextBlock Text="UPTIME" Style="{StaticResource Lbl}"/>
          <TextBlock x:Name="UptimeText" Text="--" Style="{StaticResource Val}"/>
        </StackPanel>
        <StackPanel Grid.Row="1" Grid.Column="1" Margin="0,0,0,8">
          <TextBlock Text="OUTAGES" Style="{StaticResource Lbl}"/>
          <TextBlock x:Name="OutagesText" Text="--" Style="{StaticResource Val}"/>
        </StackPanel>
        <StackPanel Grid.Row="2" Grid.Column="0" Grid.ColumnSpan="2" Margin="0,0,0,8">
          <TextBlock Text="ISP" Style="{StaticResource Lbl}"/>
          <TextBlock x:Name="IspText" Text="--" Style="{StaticResource Val}"/>
        </StackPanel>
        <StackPanel Grid.Row="3" Grid.Column="0" Grid.ColumnSpan="2">
          <TextBlock Text="PUBLIC IP" Style="{StaticResource Lbl}"/>
          <TextBlock x:Name="IpText" Text="--" Style="{StaticResource Val}"/>
        </StackPanel>
      </Grid>

      <TextBlock x:Name="FooterText" Text="" Foreground="#5F6E7A" FontSize="9.5" Margin="0,12,0,0" TextWrapping="Wrap"/>
    </StackPanel>
  </Border>
</Window>
'@

$window = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader $xaml))
foreach ($name in 'Card','StatusDot','StatusText','ClockText','SettingsBtn','DownText','UpText','SparkCanvas','TestText',
                  'PingText','JitterText','UptimeText','OutagesText','IspText','IpText','FooterText') {
    Set-Variable -Name $name -Value $window.FindName($name) -Scope Script
}

$bc = New-Object System.Windows.Media.BrushConverter
function New-Brush([string]$hex) { $b = $bc.ConvertFromString($hex); $b.Freeze(); return $b }
$brush    = @{ Online = New-Brush '#3DDC84'; Limited = New-Brush '#FFB547'; Offline = New-Brush '#FF5C5C'; Unknown = New-Brush '#8899A6' }
$brushDim = @{ Online = New-Brush '#553DDC84'; Limited = New-Brush '#55FFB547'; Offline = New-Brush '#66FF5C5C'; Unknown = New-Brush '#33FFFFFF' }
$sparkBar = New-Brush '#4FA3FF'
$sparkDim = New-Brush '#664FA3FF'

$window.Opacity = [double]$cfg.Opacity
$window.Topmost = [bool]$cfg.Topmost

# position: remembered, else top-right of the primary work area
$vsL = [System.Windows.SystemParameters]::VirtualScreenLeft; $vsT = [System.Windows.SystemParameters]::VirtualScreenTop
$vsW = [System.Windows.SystemParameters]::VirtualScreenWidth; $vsH = [System.Windows.SystemParameters]::VirtualScreenHeight
if ($null -ne $cfg.Left -and $null -ne $cfg.Top -and
    [double]$cfg.Left -ge $vsL - 50 -and [double]$cfg.Left -lt $vsL + $vsW - 50 -and
    [double]$cfg.Top  -ge $vsT - 50 -and [double]$cfg.Top  -lt $vsT + $vsH - 50) {
    $window.Left = [double]$cfg.Left; $window.Top = [double]$cfg.Top
} else {
    $wa = [System.Windows.SystemParameters]::WorkArea
    $window.Left = $wa.Right - $window.Width - 8
    $window.Top  = $wa.Top + 8
}
function Save-Position { $cfg.Left = [Math]::Round($window.Left); $cfg.Top = [Math]::Round($window.Top); Save-Config }

# ---------------------------------------------------------------- helpers
function Format-Mbps($v) {
    if ($null -eq $v -or "$v" -eq '') { return '--' }
    $d = [double]$v
    if ($d -ge 100) { return ('{0:N0}' -f $d) } else { return ('{0:N1}' -f $d) }
}
function Format-Duration([double]$s) {
    if ($s -lt 60)   { return ('{0}s' -f [int]$s) }
    if ($s -lt 3600) { return ('{0}m {1:00}s' -f [int][Math]::Floor($s / 60), [int]($s % 60)) }
    return ('{0}h {1:00}m' -f [int][Math]::Floor($s / 3600), [int](($s % 3600) / 60))
}

function Draw-Spark {
    $SparkCanvas.Children.Clear()
    $items = @($sync.History.ToArray() | Select-Object -Last 30)
    if ($items.Count -eq 0) { return }
    $w = $SparkCanvas.ActualWidth; if ($w -le 0) { $w = 246 }
    $h = $SparkCanvas.Height
    $n = 30
    $max = ($items | ForEach-Object { [double]$_.Down } | Measure-Object -Maximum).Maximum
    if ($max -le 0) { $max = 1 }
    $slot = $w / $n
    $bw = [Math]::Max(2, $slot - 2)
    $offset = $n - $items.Count
    for ($i = 0; $i -lt $items.Count; $i++) {
        $v  = [double]$items[$i].Down
        $bh = [Math]::Max(2, ($v / $max) * ($h - 2))
        $rect = New-Object System.Windows.Shapes.Rectangle
        $rect.Width = $bw; $rect.Height = $bh; $rect.RadiusX = 1; $rect.RadiusY = 1
        $rect.Fill = if ($i -eq $items.Count - 1) { $sparkBar } else { $sparkDim }
        $rect.ToolTip = '{0}  down {1} / up {2} Mbps' -f $items[$i].Time.ToString('HH:mm:ss'), (Format-Mbps $items[$i].Down), (Format-Mbps $items[$i].Up)
        [System.Windows.Controls.Canvas]::SetLeft($rect, ($offset + $i) * $slot)
        [System.Windows.Controls.Canvas]::SetTop($rect, $h - $bh)
        [void]$SparkCanvas.Children.Add($rect)
    }
}

$script:drawnVersion = -1
$script:trayStatus   = ''
function Update-Ui {
    $now  = Get-Date
    $conn = $sync.Conn
    $sp   = $sync.Speed
    $st   = $sync.Stats
    $status = if ($conn) { $conn.Status } else { 'Unknown' }

    $ClockText.Text = $now.ToString('HH:mm:ss')
    $StatusDot.Fill = $brush[$status]
    $StatusText.Foreground = $brush[$status]
    $Card.BorderBrush = $brushDim[$status]
    switch ($status) {
        'Online'  { $StatusText.Text = 'ONLINE' }
        'Limited' { $StatusText.Text = 'LIMITED - NO WEB ACCESS' }
        'Offline' {
            $StatusText.Text = 'OFFLINE'
            if ($st.OutageStart) { $StatusText.Text += '  ' + (Format-Duration ($now - $st.OutageStart).TotalSeconds) }
        }
        default   { $StatusText.Text = 'CHECKING...' }
    }

    $PingText.Text   = if ($conn -and $null -ne $conn.PingMs) { "$($conn.PingMs) ms" } else { '--' }
    $JitterText.Text = if ($sp -and $null -ne $sp.Jitter)    { "$($sp.Jitter) ms" }   else { '--' }
    $DownText.Text   = Format-Mbps $(if ($sp) { $sp.Down })
    $UpText.Text     = Format-Mbps $(if ($sp) { $sp.Up })

    if ($st.Checks -gt 0) { $UptimeText.Text = '{0:N1}%  ({1} checks)' -f (100.0 * $st.Online / $st.Checks), $st.Checks } else { $UptimeText.Text = '--' }
    if ($st.Outages -eq 0) { $OutagesText.Text = 'none' }
    elseif ($st.OutageStart) { $OutagesText.Text = "$($st.Outages)  (ongoing)" }
    elseif ($null -ne $st.LastOutageSec) { $OutagesText.Text = '{0}  (last {1}, {2})' -f $st.Outages, $st.LastOutageStart.ToString('HH:mm'), (Format-Duration $st.LastOutageSec) }
    else { $OutagesText.Text = "$($st.Outages)" }

    $meta = $sync.Meta
    $IspText.Text = if ($meta -and $meta.Isp) { "$($meta.Isp)" } else { '--' }
    if ($meta -and $meta.Ip) {
        $loc = @(@($meta.City, $meta.Country) | Where-Object { $_ })
        $IpText.Text = "$($meta.Ip)" + $(if ($loc.Count) { '   ' + ($loc -join ', ') })
    } else { $IpText.Text = '--' }

    if ($sync.SpeedBusy) { $TestText.Text = 'Running speed test...' }
    else {
        $secs = [int][Math]::Max(0, ($sync.NextSpeedAt - $now).TotalSeconds)
        $parts = @()
        if ($sync.SpeedNote) { $parts += $sync.SpeedNote }
        elseif ($sp) { $parts += 'Last test ' + $sp.Time.ToString('HH:mm:ss') + $(if ($sp.Server -eq 'Backup') { ' (backup server)' }) }
        $parts += "next in ${secs}s"
        $TestText.Text = $parts -join '   -   '
    }

    $FooterText.Text = if ($sync.WorkerError) { $sync.WorkerError } else {
        'Since {0}  -  check every {1}s, speed test every {2}s' -f $st.StartedAt.ToString('HH:mm'), $cfg.CheckIntervalSec, $cfg.SpeedIntervalSec
    }

    if ($sync.HistoryVersion -ne $script:drawnVersion) { Draw-Spark; $script:drawnVersion = $sync.HistoryVersion }

    if ($status -ne $script:trayStatus) { $tray.Icon = $icons[$status]; $script:trayStatus = $status }
    $tip = "NetCoffee - $status"
    if ($conn -and $null -ne $conn.PingMs) { $tip += " - $($conn.PingMs) ms" }
    if ($sp -and $null -ne $sp.Down) { $tip += " - $(Format-Mbps $sp.Down)/$(Format-Mbps $sp.Up) Mbps" }
    if ($tip.Length -gt 63) { $tip = $tip.Substring(0, 63) }
    if ($tray.Text -ne $tip) { $tray.Text = $tip }
}

# ---------------------------------------------------------------- tray icon
function New-DotIcon([System.Drawing.Color]$color) {
    $bmp = New-Object System.Drawing.Bitmap 16, 16
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.FillEllipse((New-Object System.Drawing.SolidBrush $color), 2, 2, 12, 12)
    $g.Dispose()
    return [System.Drawing.Icon]::FromHandle($bmp.GetHicon())
}
$icons = @{
    Online  = New-DotIcon ([System.Drawing.Color]::FromArgb(61, 220, 132))
    Limited = New-DotIcon ([System.Drawing.Color]::FromArgb(255, 181, 71))
    Offline = New-DotIcon ([System.Drawing.Color]::FromArgb(255, 92, 92))
    Unknown = New-DotIcon ([System.Drawing.Color]::FromArgb(136, 153, 166))
}
$tray = New-Object System.Windows.Forms.NotifyIcon
$tray.Icon = $icons.Unknown
$tray.Text = 'NetCoffee'
$tray.Visible = $true

# ---------------------------------------------------------------- actions
$script:exiting = $false
function Invoke-Cleanup {
    if ($script:exiting) { return }
    $script:exiting = $true
    $sync.Stop = $true
    try { $timer.Stop() } catch { }
    Save-Position
    try { $tray.Visible = $false; $tray.Dispose() } catch { }
    foreach ($w in $script:workers) { try { $w.PS.Stop() } catch { }; try { $w.RS.Dispose() } catch { } }
}
function Exit-Widget { Invoke-Cleanup; try { $window.Close() } catch { } }
function Toggle-Visible {
    if ($window.IsVisible) { $window.Hide() } else { $window.Show(); $window.Activate() }
}
function Set-Topmost([bool]$on) {
    $cfg.Topmost = $on; $window.Topmost = $on
    $script:trayPin.Checked = $on
    $script:wpfPin.IsChecked = $on
    Save-Config
}
function Reset-Stats {
    $st = $sync.Stats
    $st.StartedAt = Get-Date; $st.Checks = 0; $st.Online = 0; $st.Outages = 0
    $st.OutageStart = $null; $st.LastOutageStart = $null; $st.LastOutageEnd = $null; $st.LastOutageSec = $null; $st.DowntimeSec = 0.0
    $sync.History.Clear(); $sync.HistoryVersion++
    $sync.Speed = $null; $sync.SpeedNote = $null
}
function Open-Folder { Start-Process explorer.exe -ArgumentList "`"$Root`"" }

# apply a changed configuration live (no restart needed)
function Apply-Config {
    foreach ($k in $cfg.Keys) { $sync.Config[$k] = $cfg[$k] }
    Save-Config
    $window.Opacity = [double]$cfg.Opacity
    $window.Topmost = [bool]$cfg.Topmost
    $script:trayPin.Checked = [bool]$cfg.Topmost
    $script:wpfPin.IsChecked = [bool]$cfg.Topmost
    # re-arm the speed timer so a shorter interval takes effect immediately
    $due = (Get-Date).AddSeconds([int]$cfg.SpeedIntervalSec)
    if ($sync.NextSpeedAt -gt $due) { $sync.NextSpeedAt = $due }
    Update-IntervalChecks
}
function Set-SpeedInterval([int]$sec) { $cfg.SpeedIntervalSec = $sec; Apply-Config }
function Set-CheckInterval([int]$sec) { $cfg.CheckIntervalSec = $sec; Apply-Config }

$SpeedPresets = @(@(60,'1 minute'), @(120,'2 minutes'), @(300,'5 minutes'), @(600,'10 minutes'), @(1800,'30 minutes'), @(3600,'1 hour'))
$CheckPresets = @(@(10,'10 seconds'), @(30,'30 seconds'), @(60,'1 minute'), @(300,'5 minutes'))
$script:intervalItems = @()   # (item, kind, seconds) for keeping the check marks in sync
function Update-IntervalChecks {
    foreach ($e in $script:intervalItems) {
        $on = if ($e.Kind -eq 'speed') { [int]$cfg.SpeedIntervalSec -eq $e.Sec } else { [int]$cfg.CheckIntervalSec -eq $e.Sec }
        if ($e.Item -is [System.Windows.Forms.ToolStripMenuItem]) { $e.Item.Checked = $on } else { $e.Item.IsChecked = $on }
    }
}

# settings dialog
[xml]$settingsXaml = @'
<Window xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation"
        xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
        Title="NetCoffee settings" Width="360" SizeToContent="Height" ResizeMode="NoResize"
        WindowStartupLocation="CenterOwner" Background="#1A1F24" Foreground="#E8EEF2" FontFamily="Segoe UI" FontSize="12">
  <Window.Resources>
    <Style TargetType="TextBlock"><Setter Property="Foreground" Value="#E8EEF2"/><Setter Property="VerticalAlignment" Value="Center"/></Style>
    <Style TargetType="TextBox"><Setter Property="Background" Value="#262D34"/><Setter Property="Foreground" Value="#FFFFFF"/><Setter Property="BorderBrush" Value="#3A434C"/><Setter Property="Padding" Value="4,2"/><Setter Property="Width" Value="70"/><Setter Property="HorizontalAlignment" Value="Left"/></Style>
    <Style TargetType="CheckBox"><Setter Property="Foreground" Value="#E8EEF2"/><Setter Property="Margin" Value="0,4,0,0"/></Style>
    <Style TargetType="Button"><Setter Property="Padding" Value="12,4"/><Setter Property="Margin" Value="6,0,0,0"/><Setter Property="MinWidth" Value="70"/></Style>
    <Style x:Key="Preset" TargetType="Button"><Setter Property="Padding" Value="7,2"/><Setter Property="Margin" Value="0,0,4,0"/><Setter Property="MinWidth" Value="0"/><Setter Property="FontSize" Value="11"/></Style>
    <Style x:Key="Hint" TargetType="TextBlock"><Setter Property="Foreground" Value="#8899A6"/><Setter Property="FontSize" Value="11"/><Setter Property="TextWrapping" Value="Wrap"/></Style>
  </Window.Resources>
  <StackPanel Margin="18">
    <TextBlock Text="Connectivity check" FontWeight="SemiBold" FontSize="13"/>
    <StackPanel Orientation="Horizontal" Margin="0,6,0,0">
      <TextBlock Text="Every" Width="44"/><TextBox x:Name="CheckSec"/><TextBlock Text=" seconds" Margin="6,0,0,0"/>
    </StackPanel>
    <StackPanel x:Name="CheckPresets" Orientation="Horizontal" Margin="44,6,0,0"/>

    <TextBlock Text="Speed test" FontWeight="SemiBold" FontSize="13" Margin="0,16,0,0"/>
    <StackPanel Orientation="Horizontal" Margin="0,6,0,0">
      <TextBlock Text="Every" Width="44"/><TextBox x:Name="SpeedSec"/><TextBlock Text=" seconds" Margin="6,0,0,0"/>
    </StackPanel>
    <StackPanel x:Name="SpeedPresets" Orientation="Horizontal" Margin="44,6,0,0"/>
    <StackPanel Orientation="Horizontal" Margin="0,8,0,0">
      <TextBlock Text="Download" Width="64"/><TextBox x:Name="DownMB"/><TextBlock Text=" MB per test" Margin="6,0,0,0"/>
    </StackPanel>
    <StackPanel Orientation="Horizontal" Margin="0,6,0,0">
      <TextBlock Text="Upload" Width="64"/><TextBox x:Name="UpMB"/><TextBlock Text=" MB per test" Margin="6,0,0,0"/>
    </StackPanel>
    <TextBlock x:Name="UsageText" Style="{StaticResource Hint}" Margin="0,8,0,0"/>
    <TextBlock Style="{StaticResource Hint}" Margin="0,4,0,0"
               Text="Cloudflare rate-limits very frequent tests (HTTP 429). When that happens the widget rests Cloudflare for 10 minutes and uses the backup server. Testing every 2-5 minutes avoids it."/>

    <TextBlock Text="Appearance" FontWeight="SemiBold" FontSize="13" Margin="0,16,0,0"/>
    <StackPanel Orientation="Horizontal" Margin="0,6,0,0">
      <TextBlock Text="Opacity" Width="64"/><Slider x:Name="OpacitySlider" Minimum="0.3" Maximum="1" Width="160" TickFrequency="0.05" IsSnapToTickEnabled="True"/>
      <TextBlock x:Name="OpacityText" Margin="8,0,0,0" Width="36"/>
    </StackPanel>
    <CheckBox x:Name="TopmostBox" Content="Keep the widget on top of other windows"/>
    <CheckBox x:Name="LogBox" Content="Write every result to netcoffee-log.csv"/>

    <StackPanel Orientation="Horizontal" HorizontalAlignment="Right" Margin="0,18,0,0">
      <Button x:Name="CancelBtn" Content="Cancel"/>
      <Button x:Name="SaveBtn" Content="Save" FontWeight="SemiBold"/>
    </StackPanel>
  </StackPanel>
</Window>
'@

function Show-Settings {
    $dlg = [Windows.Markup.XamlReader]::Load((New-Object System.Xml.XmlNodeReader $settingsXaml))
    $dlg.Owner = $window
    $f = @{}
    foreach ($n in 'CheckSec','SpeedSec','DownMB','UpMB','UsageText','OpacitySlider','OpacityText','TopmostBox','LogBox','CancelBtn','SaveBtn','CheckPresets','SpeedPresets') { $f[$n] = $dlg.FindName($n) }
    $f.CheckSec.Text = "$($cfg.CheckIntervalSec)"
    $f.SpeedSec.Text = "$($cfg.SpeedIntervalSec)"
    $f.DownMB.Text   = '{0:0.#}' -f ([double]$cfg.DownloadBytes / 1MB)
    $f.UpMB.Text     = '{0:0.#}' -f ([double]$cfg.UploadBytes / 1MB)
    $f.OpacitySlider.Value = [double]$cfg.Opacity
    $f.TopmostBox.IsChecked = [bool]$cfg.Topmost
    $f.LogBox.IsChecked = [bool]$cfg.LogToCsv

    $updateUsage = {
        try {
            $per = ([double]$f.DownMB.Text + [double]$f.UpMB.Text)
            $perDay = $per * (86400.0 / [Math]::Max(10, [double]$f.SpeedSec.Text)) / 1024
            $f.UsageText.Text = 'Data use: about {0:N1} MB per test, roughly {1:N1} GB per day if the PC stays on.' -f $per, $perDay
        } catch { $f.UsageText.Text = '' }
    }
    $f.SpeedSec.Add_TextChanged($updateUsage); $f.DownMB.Add_TextChanged($updateUsage); $f.UpMB.Add_TextChanged($updateUsage)
    & $updateUsage
    $f.OpacitySlider.Add_ValueChanged({ $f.OpacityText.Text = '{0:P0}' -f $f.OpacitySlider.Value })
    $f.OpacityText.Text = '{0:P0}' -f $f.OpacitySlider.Value

    foreach ($p in $CheckPresets) {
        $b = New-Object System.Windows.Controls.Button; $b.Content = $p[1]; $b.Tag = $p[0]; $b.Style = $dlg.FindResource('Preset')
        $b.Add_Click({ param($s, $e) $f.CheckSec.Text = "$($s.Tag)" }); [void]$f.CheckPresets.Children.Add($b)
    }
    foreach ($p in $SpeedPresets) {
        $b = New-Object System.Windows.Controls.Button; $b.Content = $p[1]; $b.Tag = $p[0]; $b.Style = $dlg.FindResource('Preset')
        $b.Add_Click({ param($s, $e) $f.SpeedSec.Text = "$($s.Tag)" }); [void]$f.SpeedPresets.Children.Add($b)
    }

    $f.CancelBtn.Add_Click({ $dlg.Close() })
    $f.SaveBtn.Add_Click({
        try {
            $chk = [int]$f.CheckSec.Text; $spd = [int]$f.SpeedSec.Text
            $dn = [double]$f.DownMB.Text; $up = [double]$f.UpMB.Text
            if ($chk -lt 5 -or $spd -lt 10 -or $dn -le 0 -or $up -le 0) { throw 'Check interval must be at least 5 s, speed interval at least 10 s, sizes above 0 MB.' }
            $cfg.CheckIntervalSec = $chk; $cfg.SpeedIntervalSec = $spd
            $cfg.DownloadBytes = [long]($dn * 1MB); $cfg.UploadBytes = [long]($up * 1MB)
            $cfg.Opacity = [Math]::Round($f.OpacitySlider.Value, 2)
            $cfg.Topmost = [bool]$f.TopmostBox.IsChecked; $cfg.LogToCsv = [bool]$f.LogBox.IsChecked
            Apply-Config
            $dlg.Close()
        } catch { [System.Windows.MessageBox]::Show($dlg, $_.Exception.Message, 'NetCoffee', 'OK', 'Warning') | Out-Null }
    })
    [void]$dlg.ShowDialog()
}

# tray (WinForms) menu
$menu = New-Object System.Windows.Forms.ContextMenuStrip
function Add-TrayItem([string]$text, [scriptblock]$onClick, [bool]$check = $false) {
    $it = New-Object System.Windows.Forms.ToolStripMenuItem $text
    if ($check) { $it.CheckOnClick = $true }
    $it.Add_Click($onClick)
    [void]$menu.Items.Add($it)
    return $it
}
[void](Add-TrayItem 'Show / hide widget'       { Toggle-Visible })
[void](Add-TrayItem 'Run speed test now'       { $sync.RunSpeedNow = $true })
[void](Add-TrayItem 'Check connection now'     { $sync.RunCheckNow = $true })
[void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
[void](Add-TrayItem 'Settings...'              { Show-Settings })
$traySpeedSub = New-Object System.Windows.Forms.ToolStripMenuItem 'Speed test every'
foreach ($p in $SpeedPresets) {
    $it = New-Object System.Windows.Forms.ToolStripMenuItem $p[1]; $it.Tag = $p[0]
    $it.Add_Click({ param($s, $e) Set-SpeedInterval ([int]$s.Tag) }); [void]$traySpeedSub.DropDownItems.Add($it)
    $script:intervalItems += @{ Item = $it; Kind = 'speed'; Sec = $p[0] }
}
[void]$menu.Items.Add($traySpeedSub)
$trayCheckSub = New-Object System.Windows.Forms.ToolStripMenuItem 'Check connection every'
foreach ($p in $CheckPresets) {
    $it = New-Object System.Windows.Forms.ToolStripMenuItem $p[1]; $it.Tag = $p[0]
    $it.Add_Click({ param($s, $e) Set-CheckInterval ([int]$s.Tag) }); [void]$trayCheckSub.DropDownItems.Add($it)
    $script:intervalItems += @{ Item = $it; Kind = 'check'; Sec = $p[0] }
}
[void]$menu.Items.Add($trayCheckSub)
$script:trayPin = Add-TrayItem 'Keep on top of other windows' { Set-Topmost (-not $cfg.Topmost) } $true
$script:trayPin.Checked = [bool]$cfg.Topmost
[void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
[void](Add-TrayItem 'Reset statistics'         { Reset-Stats })
[void](Add-TrayItem 'Open log / config folder' { Open-Folder })
[void]$menu.Items.Add((New-Object System.Windows.Forms.ToolStripSeparator))
[void](Add-TrayItem 'Exit NetCoffee'           { Exit-Widget })
$tray.ContextMenuStrip = $menu
$tray.Add_DoubleClick({ Toggle-Visible })

# widget (WPF) right-click menu
$cm = New-Object System.Windows.Controls.ContextMenu
function Add-WpfItem([string]$header, [scriptblock]$onClick, [bool]$check = $false) {
    $mi = New-Object System.Windows.Controls.MenuItem
    $mi.Header = $header; $mi.IsCheckable = $check
    $mi.Add_Click($onClick)
    [void]$cm.Items.Add($mi)
    return $mi
}
[void](Add-WpfItem 'Run speed test now'       { $sync.RunSpeedNow = $true })
[void](Add-WpfItem 'Check connection now'     { $sync.RunCheckNow = $true })
[void]$cm.Items.Add((New-Object System.Windows.Controls.Separator))
[void](Add-WpfItem 'Settings...'              { Show-Settings })
$wpfSpeedSub = New-Object System.Windows.Controls.MenuItem; $wpfSpeedSub.Header = 'Speed test every'
foreach ($p in $SpeedPresets) {
    $mi = New-Object System.Windows.Controls.MenuItem; $mi.Header = $p[1]; $mi.Tag = $p[0]
    $mi.Add_Click({ param($s, $e) Set-SpeedInterval ([int]$s.Tag) }); [void]$wpfSpeedSub.Items.Add($mi)
    $script:intervalItems += @{ Item = $mi; Kind = 'speed'; Sec = $p[0] }
}
[void]$cm.Items.Add($wpfSpeedSub)
$wpfCheckSub = New-Object System.Windows.Controls.MenuItem; $wpfCheckSub.Header = 'Check connection every'
foreach ($p in $CheckPresets) {
    $mi = New-Object System.Windows.Controls.MenuItem; $mi.Header = $p[1]; $mi.Tag = $p[0]
    $mi.Add_Click({ param($s, $e) Set-CheckInterval ([int]$s.Tag) }); [void]$wpfCheckSub.Items.Add($mi)
    $script:intervalItems += @{ Item = $mi; Kind = 'check'; Sec = $p[0] }
}
[void]$cm.Items.Add($wpfCheckSub)
$script:wpfPin = Add-WpfItem 'Keep on top of other windows' { Set-Topmost (-not $cfg.Topmost) } $true
$script:wpfPin.IsChecked = [bool]$cfg.Topmost
[void]$cm.Items.Add((New-Object System.Windows.Controls.Separator))
[void](Add-WpfItem 'Reset statistics'         { Reset-Stats })
[void](Add-WpfItem 'Open log / config folder' { Open-Folder })
[void](Add-WpfItem 'Hide widget (tray icon stays)' { $window.Hide() })
[void]$cm.Items.Add((New-Object System.Windows.Controls.Separator))
[void](Add-WpfItem 'Exit NetCoffee'           { Exit-Widget })
$window.ContextMenu = $cm

Update-IntervalChecks

# drag to move, remember position; gear opens settings
$window.Add_MouseLeftButtonDown({ try { $window.DragMove(); Save-Position } catch { } })
$SettingsBtn.Add_Click({ param($s, $e) $e.Handled = $true; Show-Settings })
$SettingsBtn.Add_PreviewMouseLeftButtonDown({ param($s, $e) $e.Handled = $true; Show-Settings })
$window.Add_Closing({ Invoke-Cleanup })

# ---------------------------------------------------------------- go
$script:workers = @((Start-Worker $ConnWorker), (Start-Worker $SpeedWorker))

$timer = New-Object System.Windows.Threading.DispatcherTimer
$timer.Interval = [TimeSpan]::FromSeconds(1)
$timer.Add_Tick({ try { Update-Ui } catch { $FooterText.Text = 'UI error: ' + $_.Exception.Message } })
$timer.Start()

$app = New-Object System.Windows.Application
$app.ShutdownMode = 'OnMainWindowClose'
try { [void]$app.Run($window) } finally {
    Invoke-Cleanup
    try { $mutex.ReleaseMutex() } catch { }
    $mutex.Dispose()
}
