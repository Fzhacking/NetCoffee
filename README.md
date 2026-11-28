# NetWidget

A small always-on desktop widget for Windows 10/11 that watches your internet connection:
is it up, how fast is it, how often does it drop.

- **Connectivity check every 30 s** (adjustable): ping to 1.1.1.1 / 8.8.8.8 with a TCP fallback, then
  an HTTP probe to Microsoft's connect-test URL (Google's 204 endpoint as fallback), so a captive
  portal or a dead upstream shows as **LIMITED** instead of online.
- **Speed test every 60 s** (adjustable): single-stream download and upload against Cloudflare, plus
  5 pings for latency and jitter. If Cloudflare rate-limits you (HTTP 429) it rests Cloudflare for
  10 minutes and uses a backup server (Hetzner for download, Clouvider LibreSpeed for upload), picking
  the mirror that answers fastest from where you are.
- **Shows**: status, download / upload in Mbps with a 30-test bar history, ping, jitter, uptime %,
  outage count with the last outage's time and length, live duration of an ongoing outage, ISP and
  public IP.
- **Tray icon** whose colour follows the status (green / amber / red). Right-click the widget or the
  tray icon for the menu. Click the gear on the card for Settings.
- **Settings** (gear icon or menu): check interval, speed test interval with one-click presets
  (1 / 2 / 5 / 10 / 30 min, 1 h), download / upload size per test with a live data-use estimate,
  opacity, keep-on-top, start with Windows, CSV logging. Changes apply immediately.
- Drag the card anywhere; the position is remembered. Every result is appended to a CSV log.

Two editions, same look and the same settings file:

| | **NetWidget.exe** (recommended) | **PowerShell edition** |
|---|---|---|
| Needs | Nothing (uses the .NET Framework built into Windows) | Windows PowerShell 5.1 (built in) |
| Install | Download, run, say yes to "start with Windows" | Run `Install-Startup.ps1` |
| Source | `app/` (C# / WPF) | `NetWidget.ps1`, `NetWidget.Core.ps1` |

## Download (for friends)

Grab **NetWidget.exe** from the latest release:
<https://github.com/Fzhacking/NetWidget/releases/latest>

Run it. The widget appears at the top-right of your screen and asks once whether it should start with
Windows. That is all. It is portable (no installer); settings and the log live in
`%LOCALAPPDATA%\NetWidget`.

Windows SmartScreen may warn about an unsigned app the first time: click *More info* then *Run anyway*.
The source is all here, and you can build the identical exe yourself with `app\build.ps1`.

## Build the exe yourself

No Visual Studio or .NET SDK needed. The C# compiler that ships with Windows does the job:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\app\build.ps1
```

Output: `app\dist\NetWidget.exe` (about 60 KB). `app\NetWidget.csproj` is also provided for people
who prefer Visual Studio or `dotnet build`.

## PowerShell edition

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-Startup.ps1
```

Copies the scripts to `%LOCALAPPDATA%\NetWidget`, adds a Startup-folder shortcut (hidden console
via `Start-NetWidget.vbs`) and starts the widget. `Uninstall-Startup.ps1` removes it
(`-RemoveData` also deletes the folder, settings and log). To run once without installing,
double-click `Start-NetWidget.vbs`.

## Settings file

`%LOCALAPPDATA%\NetWidget\config.json` (the PowerShell edition keeps it next to its scripts, which is
the same folder once installed). Edit from the Settings dialog, or by hand and restart:

| Key                | Default    | Meaning                                          |
|--------------------|------------|--------------------------------------------------|
| `CheckIntervalSec` | 30         | seconds between connectivity checks              |
| `SpeedIntervalSec` | 60         | seconds between speed tests (start to start)     |
| `DownloadBytes`    | 10000000   | bytes downloaded per test (10 MB)                |
| `UploadBytes`      | 2000000    | bytes uploaded per test (2 MB)                   |
| `Topmost`          | true       | float above other windows                        |
| `Opacity`          | 0.95       | card opacity 0..1                                |
| `LogToCsv`         | true       | append results to `netwidget-log.csv`            |

### Data usage

A speed test costs real bandwidth. With the defaults (12 MB per test, one per minute) that is about
**17 GB per day** while the PC is on, and Cloudflare will rate-limit you now and then. On a metered
connection, or to stay off the backup server, pick *Speed test every 5 minutes* (about 3.5 GB/day).

### Accuracy

Single-stream tests read lower than a multi-stream browser speed test on very fast lines (500 Mbps+),
and backup-server results depend on your distance to the mirror. Trends and drops are what the
widget is good at.

## Layout

```
app/                 C# WPF edition
  src/               Program.cs, MainWindow.cs, SettingsWindow.cs, NetCore.cs, Config.cs
  xaml/              card and settings layouts (embedded as resources)
  build.ps1          builds dist/NetWidget.exe with the in-box csc.exe
  NetWidget.csproj   optional, for Visual Studio / dotnet build
NetWidget.ps1        PowerShell edition: UI, tray icon, scheduling, settings
NetWidget.Core.ps1   PowerShell edition: ping, reachability, download, upload, ISP lookup, CSV log
Start-NetWidget.vbs  hidden launcher for the PowerShell edition
Install-Startup.ps1 / Uninstall-Startup.ps1
```

MIT licensed.
