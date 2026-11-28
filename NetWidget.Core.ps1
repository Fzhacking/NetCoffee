# NetWidget.Core.ps1
# Network measurement functions shared by the widget's background workers.
# Can also be dot-sourced on its own for testing:  . .\NetWidget.Core.ps1; Test-Connectivity

Add-Type -AssemblyName System.Net.Http
try {
    [Net.ServicePointManager]::SecurityProtocol = [Net.ServicePointManager]::SecurityProtocol -bor [Net.SecurityProtocolType]::Tls12
} catch { }

function New-Http([int]$timeoutSec) {
    $handler = [System.Net.Http.HttpClientHandler]::new()
    $client  = [System.Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds($timeoutSec)
    $client.DefaultRequestHeaders.UserAgent.ParseAdd('NetWidget/1.0')
    return $client
}

function Get-PingMs([string]$target, [int]$timeoutMs = 2000) {
    try {
        $p = [System.Net.NetworkInformation.Ping]::new()
        $r = $p.Send($target, $timeoutMs)
        if ($r.Status -eq 'Success') { return [int]$r.RoundtripTime }
    } catch { }
    return $null
}

function Test-TcpMs([string]$target, [int]$port, [int]$timeoutMs = 3000) {
    $sw = [System.Diagnostics.Stopwatch]::StartNew()
    $c  = [System.Net.Sockets.TcpClient]::new()
    try {
        $t = $c.ConnectAsync($target, $port)
        if ($t.Wait($timeoutMs) -and $c.Connected) { $sw.Stop(); return [int]$sw.ElapsedMilliseconds }
    } catch { } finally { $c.Dispose() }
    return $null
}

function Test-HttpReach {
    # Returns $true when the public web is actually reachable (not just a captive portal / LAN).
    $client = $null
    try {
        $client = New-Http 6
        $body = $client.GetStringAsync('http://www.msftconnecttest.com/connecttest.txt').GetAwaiter().GetResult()
        if ($body -match 'Microsoft Connect Test') { return $true }
    } catch { } finally { if ($client) { $client.Dispose() } }
    try {
        $client = New-Http 6
        $resp = $client.GetAsync('https://www.google.com/generate_204').GetAwaiter().GetResult()
        return ([int]$resp.StatusCode -eq 204)
    } catch { return $false } finally { if ($client) { $client.Dispose() } }
}

function Test-Connectivity {
    # Returns @{ Status = 'Online' | 'Limited' | 'Offline'; PingMs = [int] or $null; Time = [datetime] }
    $ping = Get-PingMs '1.1.1.1'
    if ($null -eq $ping) { $ping = Get-PingMs '8.8.8.8' }
    $tcp = $null
    if ($null -eq $ping) {
        $tcp = Test-TcpMs '1.1.1.1' 443
        if ($null -eq $tcp) { $tcp = Test-TcpMs '8.8.8.8' 443 }
    }
    $reachable = ($null -ne $ping) -or ($null -ne $tcp)
    $web = $false
    if ($reachable) { $web = Test-HttpReach }

    $status = if ($web) { 'Online' } elseif ($reachable) { 'Limited' } else { 'Offline' }
    $ms = if ($null -ne $ping) { $ping } else { $tcp }
    return @{ Status = $status; PingMs = $ms; Time = (Get-Date) }
}

function Measure-Latency([int]$count = 5) {
    $vals = @()
    for ($i = 0; $i -lt $count; $i++) {
        $m = Get-PingMs '1.1.1.1' 1500
        if ($null -ne $m) { $vals += $m }
        Start-Sleep -Milliseconds 100
    }
    if ($vals.Count -eq 0) { return @{ Avg = $null; Jitter = $null } }
    $avg = ($vals | Measure-Object -Average).Average
    $jit = 0.0
    if ($vals.Count -gt 1) {
        for ($i = 1; $i -lt $vals.Count; $i++) { $jit += [Math]::Abs($vals[$i] - $vals[$i - 1]) }
        $jit = $jit / ($vals.Count - 1)
    }
    return @{ Avg = [Math]::Round($avg, 1); Jitter = [Math]::Round($jit, 1) }
}

# ---- speed test servers -------------------------------------------------------
# Primary: Cloudflare. It rate-limits clients that test too often (HTTP 429), so after a 429 the
# primary is rested for a cooldown period and the backup server (Tele2, Sweden) is used instead.
$Global:NetWidgetCfCooldownUntil = [datetime]::MinValue
$NetWidgetCfCooldownMinutes = 10

function Get-SpeedServer {
    if ((Get-Date) -lt $Global:NetWidgetCfCooldownUntil) { return 'Backup' }
    return 'Cloudflare'
}

# Backup mirrors. The fastest-responding one is picked the first time it is needed and then reused.
$BackupDownloadMirrors = @('https://sin-speed.hetzner.com/100MB.bin', 'https://nbg1-speed.hetzner.com/100MB.bin', 'https://ash-speed.hetzner.com/100MB.bin')
$BackupUploadMirrors   = @('https://fra.speedtest.clouvider.net/backend/empty.php', 'https://lon.speedtest.clouvider.net/backend/empty.php',
                           'https://nyc.speedtest.clouvider.net/backend/empty.php', 'https://la.speedtest.clouvider.net/backend/empty.php')
$Global:NetWidgetBackupDown = $null
$Global:NetWidgetBackupUp   = $null

function Select-FastestMirror([string[]]$urls) {
    $best = $null; $bestMs = [int]::MaxValue
    foreach ($u in $urls) {
        $client = $null
        try {
            $client = New-Http 6
            $sw = [System.Diagnostics.Stopwatch]::StartNew()
            $resp = $client.GetAsync($u, [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
            $sw.Stop()
            $resp.Dispose()
            if ($sw.ElapsedMilliseconds -lt $bestMs) { $bestMs = $sw.ElapsedMilliseconds; $best = $u }
        } catch { } finally { if ($client) { $client.Dispose() } }
    }
    if ($null -eq $best) { $best = $urls[0] }
    return $best
}

function Get-DownloadUrl([string]$server, [long]$bytes) {
    if ($server -eq 'Cloudflare') { return "https://speed.cloudflare.com/__down?bytes=$bytes" }
    if (-not $Global:NetWidgetBackupDown) { $Global:NetWidgetBackupDown = Select-FastestMirror $BackupDownloadMirrors }
    return $Global:NetWidgetBackupDown
}
function Get-UploadUrl([string]$server) {
    if ($server -eq 'Cloudflare') { return 'https://speed.cloudflare.com/__up' }
    if (-not $Global:NetWidgetBackupUp) { $Global:NetWidgetBackupUp = Select-FastestMirror $BackupUploadMirrors }
    return $Global:NetWidgetBackupUp
}

function Assert-NotRateLimited($resp) {
    if ([int]$resp.StatusCode -eq 429) {
        $Global:NetWidgetCfCooldownUntil = (Get-Date).AddMinutes($NetWidgetCfCooldownMinutes)
        throw 'RATE_LIMITED'
    }
    [void]$resp.EnsureSuccessStatusCode()
}

function Measure-Download([string]$server, [long]$bytes, [int]$timeoutSec = 45) {
    # Single-stream download. Returns Mbps. Throws 'RATE_LIMITED' on HTTP 429.
    $client = New-Http $timeoutSec
    try {
        $resp = $client.GetAsync((Get-DownloadUrl $server $bytes), [System.Net.Http.HttpCompletionOption]::ResponseHeadersRead).GetAwaiter().GetResult()
        Assert-NotRateLimited $resp
        $stream = $resp.Content.ReadAsStreamAsync().GetAwaiter().GetResult()
        $buf = New-Object byte[] 131072
        $total = 0L
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        while (($n = $stream.Read($buf, 0, $buf.Length)) -gt 0) {
            $total += $n
            if ($server -ne 'Cloudflare' -and $total -ge $bytes) { break }   # backup files are fixed-size
        }
        $sw.Stop()
        $stream.Dispose()
        $sec = [Math]::Max($sw.Elapsed.TotalSeconds, 0.001)
        return [double](($total * 8) / $sec / 1e6)
    } finally { $client.Dispose() }
}

function Measure-Upload([string]$server, [long]$bytes, [int]$timeoutSec = 45) {
    # Single-stream upload of random bytes. Returns Mbps. Throws 'RATE_LIMITED' on HTTP 429.
    $client = New-Http $timeoutSec
    try {
        $data = New-Object byte[] $bytes
        [System.Random]::new().NextBytes($data)
        $content = [System.Net.Http.ByteArrayContent]::new($data)
        $content.Headers.ContentType = [System.Net.Http.Headers.MediaTypeHeaderValue]::new('application/octet-stream')
        $sw = [System.Diagnostics.Stopwatch]::StartNew()
        $resp = $client.PostAsync((Get-UploadUrl $server), $content).GetAwaiter().GetResult()
        $sw.Stop()
        Assert-NotRateLimited $resp
        $sec = [Math]::Max($sw.Elapsed.TotalSeconds, 0.001)
        return [double](($bytes * 8) / $sec / 1e6)
    } finally { $client.Dispose() }
}

function Get-NetMeta {
    # Public IP / ISP / location via ipinfo.io (no key needed; the widget calls this every 10 min). Returns $null on failure.
    $client = $null
    try {
        $client = New-Http 8
        $json = $client.GetStringAsync('https://ipinfo.io/json').GetAwaiter().GetResult()
        $m = $json | ConvertFrom-Json
        $isp = "$($m.org)" -replace '^AS\d+\s+', ''     # "AS12345 Some ISP" -> "Some ISP"
        return @{ Ip = $m.ip; Isp = $isp; City = $m.city; Country = $m.country }
    } catch { return $null } finally { if ($client) { $client.Dispose() } }
}

function Invoke-SpeedTest([long]$downBytes, [long]$upBytes) {
    # Result: Time, Down, Up (Mbps), Latency, Jitter (ms), Server ('Cloudflare'|'Backup'), Error.
    # A 429 from Cloudflare switches to the backup server for the rest of this test and for the cooldown.
    $r = @{ Time = (Get-Date); Down = $null; Up = $null; Latency = $null; Jitter = $null; Server = (Get-SpeedServer); Error = $null }
    try {
        $lat = Measure-Latency 5
        $r.Latency = $lat.Avg
        $r.Jitter  = $lat.Jitter
        try { $r.Down = [Math]::Round((Measure-Download $r.Server $downBytes), 1) }
        catch { if ($_.Exception.GetBaseException().Message -ne 'RATE_LIMITED') { throw }; $r.Server = 'Backup'; $r.Down = [Math]::Round((Measure-Download 'Backup' $downBytes), 1) }
        try { $r.Up = [Math]::Round((Measure-Upload $r.Server $upBytes), 1) }
        catch { if ($_.Exception.GetBaseException().Message -ne 'RATE_LIMITED') { throw }; $r.Server = 'Backup'; $r.Up = [Math]::Round((Measure-Upload 'Backup' $upBytes), 1) }
    } catch {
        $r.Error = $_.Exception.GetBaseException().Message
    }
    return $r
}

function Write-NetLog([string]$path, [string]$type, [string]$status, $ping, $jitter, $down, $up, [string]$note) {
    $m = New-Object System.Threading.Mutex($false, 'Local\NetWidget_Log')
    try {
        [void]$m.WaitOne(3000)
        if (-not (Test-Path $path)) {
            [System.IO.File]::WriteAllText($path, "timestamp,type,status,ping_ms,jitter_ms,down_mbps,up_mbps,note`r`n")
        }
        $line = '{0},{1},{2},{3},{4},{5},{6},"{7}"' -f (Get-Date -Format 'yyyy-MM-dd HH:mm:ss'), $type, $status, $ping, $jitter, $down, $up, ($note -replace '"', '""')
        [System.IO.File]::AppendAllText($path, $line + "`r`n")
    } catch { } finally { try { $m.ReleaseMutex() } catch { }; $m.Dispose() }
}
