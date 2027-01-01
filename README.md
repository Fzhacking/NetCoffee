# NetCoffee

Always-on internet monitor for the Windows desktop. A small card shows live status, speed and
stats; the **History** window shows everything it has ever recorded: speed over time, online/offline
timeline, every outage, every IP or ISP change.

## How it works

<p align="center">
  <img src="docs/how-it-works.svg" width="100%" alt="Animation of how NetCoffee works: every 30 seconds it pings 1.1.1.1 and 8.8.8.8 and runs an HTTP probe, every 60 seconds it runs a speed test against Cloudflare, it detects and times outages, and it appends every result to a CSV log that the History window turns into charts.">
</p>

1. **Check**: every 30 s, a ping (with a TCP fallback) and an HTTP probe decide ONLINE, LIMITED or OFFLINE.
2. **Measure**: every 60 s, a speed test records download, upload, ping and jitter.
3. **Catch**: when the line drops, the card turns red, times the outage and counts it.
4. **Remember**: every result is appended to a CSV log, and the History window turns it into charts.

## Download (for friends)

Grab **NetCoffee-Setup.exe** from the latest release and run it:
<https://github.com/Fzhacking/NetCoffee/releases/latest>

Setup installs NetCoffee for your Windows account only, so it needs no administrator rights. It
copies the app to `%LOCALAPPDATA%\NetCoffee`, adds Start menu and Desktop shortcuts, starts it with
Windows (each optional) and lists it under *Settings > Apps > Installed apps*, where you can
uninstall it. Running a newer Setup over an old install updates it and keeps your settings and
history. Nothing else to install: it uses the .NET Framework already built into Windows 10/11.

Silent install, for scripts: `NetCoffee-Setup.exe /S` (add `/nodesktop`, `/noautostart` or
`/nolaunch` to skip a step). Uninstall: `Uninstall.exe /uninstall /S` in the install folder (add
`/removedata` to delete settings and history too).

Prefer no installer? **NetCoffee.exe** from the same release is portable: run it from anywhere and
it offers the same setup once.

Windows SmartScreen may warn about an unsigned app the first time: *More info* then *Run anyway*.
All source is here; `installer\build.ps1` rebuilds both exes.

## What it does

- **Connectivity check every 30 s** (adjustable): ping to 1.1.1.1 / 8.8.8.8 with a TCP fallback,
  then an HTTP probe, so a captive portal or dead upstream shows as **LIMITED**, not online.
- **Speed test every 60 s** (adjustable): single-stream download and upload against Cloudflare, plus
  5 pings for latency and jitter. If Cloudflare rate-limits you (HTTP 429) it rests Cloudflare for
  10 minutes and uses a backup server (Hetzner for download, Clouvider LibreSpeed for upload),
  picking the mirror that answers fastest from where you are.
- **The card**: status, download / upload in Mbps with a 30-test bar history, ping, jitter, uptime %,
  outage count with the last outage's time and length, live duration of an ongoing outage, ISP and
  public IP. Drag it anywhere; the position is remembered.
- **History window** (Desktop shortcut, the list icon on the card, *Open History* in the menu, or
  double-click the tray icon): Today / 7 days / 30 days / All ranges, summary tiles (uptime,
  outages and total downtime, average/min/max download and upload, ping, test count, current IP),
  a speed chart, an online/offline timeline, and tabs listing every speed test, every outage with
  its duration, every IP / ISP change and every connectivity check. *Open CSV* opens the raw log.
- **Download PDF** (button in the History window): saves a report of the selected range (pick *All*
  for everything): the summary, the speed chart, the online/offline timeline and every outage, IP / ISP
  change, speed test and connectivity check. For long ranges it asks whether to list every check or
  summarise them as online / offline periods.
- **Tray icon** coloured by status (green / amber / red). Right-click the card or the tray icon for
  the menu.
- **Settings** (gear icon or menu): check interval, speed test interval with presets
  (1 / 2 / 5 / 10 / 30 min, 1 h), download / upload size per test with a live data-use estimate,
  opacity, keep on top, start with Windows, Desktop shortcut, CSV logging. Changes apply at once.
- Every result is appended to `%LOCALAPPDATA%\NetCoffee\netcoffee-log.csv`.

## Two editions

| | **NetCoffee.exe** (recommended) | **PowerShell edition** |
|---|---|---|
| Needs | Nothing (built-in .NET Framework) | Windows PowerShell 5.1 (built in) |
| History window | Yes | No (same CSV log; open it in Excel, or run the exe to view it) |
| Install | `NetCoffee-Setup.exe`, or run the exe and answer Yes | `Install-Startup.ps1` |
| Source | `app/` (C# / WPF) | `NetCoffee.ps1`, `NetCoffee.Core.ps1` |

Both write the same settings file and log, so you can switch between them without losing anything.

## Build the exe yourself

No Visual Studio or .NET SDK needed. The C# compiler that ships with Windows does the job:

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\app\build.ps1
```

Output: `app\dist\NetCoffee.exe`. To build the installer as well (`app\dist\NetCoffee-Setup.exe`, with the app embedded in it), run `installer\build.ps1` instead. `app\NetCoffee.csproj` is also provided for Visual Studio or
`dotnet build`.

Command-line switches: `NetCoffee.exe --history` opens the History window (what the Desktop shortcut
does; if NetCoffee is already running it just brings History up). `NetCoffee.exe --setup` does the
first-run setup silently. `NetCoffee.exe --pdf report.pdf all` writes the PDF report without opening
anything (`today`, `7`, `30` or `all`; add `--summary` to collapse the connectivity checks into periods;
with no file name it goes to Documents).

## PowerShell edition

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\Install-Startup.ps1
```

Copies the scripts to `%LOCALAPPDATA%\NetCoffee`, adds Startup and Desktop shortcuts (hidden
console via `Start-NetCoffee.vbs`) and starts the widget. `Uninstall-Startup.ps1` removes either
edition's shortcuts and autostart (`-RemoveData` also deletes the folder, settings and log).

## Settings file

`%LOCALAPPDATA%\NetCoffee\config.json`. Edit from the Settings dialog, or by hand and restart:

| Key                | Default    | Meaning                                          |
|--------------------|------------|--------------------------------------------------|
| `CheckIntervalSec` | 30         | seconds between connectivity checks              |
| `SpeedIntervalSec` | 60         | seconds between speed tests (start to start)     |
| `DownloadBytes`    | 10000000   | bytes downloaded per test (10 MB)                |
| `UploadBytes`      | 2000000    | bytes uploaded per test (2 MB)                   |
| `Topmost`          | true       | float above other windows                        |
| `Opacity`          | 0.95       | card opacity 0..1                                |
| `LogToCsv`         | true       | append results to `netcoffee-log.csv`            |

### Log format

```
timestamp,type,status,ping_ms,jitter_ms,down_mbps,up_mbps,note
```
`type` is `check` (status + ping), `speed` (latency, jitter, download, upload; note says
`backup server` or the error) or `meta` (note `ip=...;isp=...;loc=...`, written whenever the public
IP or ISP changes).

### Data usage

A speed test costs real bandwidth. With the defaults (12 MB per test, one per minute) that is about
**17 GB per day** while the PC is on, and Cloudflare will rate-limit you now and then. On a metered
connection, or to stay off the backup server, pick *Speed test every 5 minutes* (about 3.5 GB/day).

### Accuracy

Single-stream tests read lower than a multi-stream browser speed test on very fast lines (500 Mbps+),
and backup-server results depend on your distance to the mirror. Trends and drops are what NetCoffee
is good at.

## Layout

```
app/                  C# WPF edition
  src/                Program, MainWindow (card), HistoryWindow, SettingsWindow, NetCore, LogReader, Config, Setup
  xaml/               card, settings and history layouts (embedded as resources)
  build.ps1           builds dist/NetCoffee.exe with the in-box csc.exe
  make-icon.ps1       draws app.ico (coffee cup + wifi steam, 16-256 px) used by the exe, shortcut, title bar and tray
  NetCoffee.csproj    optional, for Visual Studio / dotnet build
installer/            NetCoffee-Setup.exe: Installer.cs (install, update, uninstall) and its build.ps1
NetCoffee.ps1         PowerShell edition: UI, tray icon, scheduling, settings
NetCoffee.Core.ps1    PowerShell edition: ping, reachability, download, upload, ISP lookup, CSV log
Start-NetCoffee.vbs   hidden launcher for the PowerShell edition
Install-Startup.ps1 / Uninstall-Startup.ps1
```

MIT licensed. Formerly called NetWidget; both editions import a NetWidget log automatically.
