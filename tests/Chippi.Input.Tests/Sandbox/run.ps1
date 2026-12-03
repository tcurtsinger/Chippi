# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) Chippi contributors

<#
.SYNOPSIS
Runs the input hub's real-hook checks in Windows Sandbox (docs/phase-6/architecture.md section 8). See README.md here.

.PARAMETER App
A folder holding a published, self-contained Chippi.exe (the Sandbox has no .NET).

.PARAMETER Out
A folder for the results; emptied first. The Sandbox writes probe.log, results.json, the target's log, Chippi's logs and,
when the build has the hub, hook-timings.csv there.

.PARAMETER Checks
Any of: radial (the Radial menu's hold, flick, click, drag and Esc), cost (Chippi's CPU over 60 s of the mouse moving, three
times), watchdog (Debug builds of the hub only: both hooks are dropped behind the hub's back 45 s after start, and the
Radial menu must work again after the mouse and keys have moved), pause (Debug builds only: a borderless window over
the screen stands in for a game; the pause, Always on, Pause in these apps and the Radial menu's Open over fullscreen apps), debounce (Debounce on SendInput: pairs 2 ms and 60 ms apart), timestamps (the hook's own timestamp against Stopwatch), shortcuts (Shortcuts: Back, Forward and Middle, the side wheel's tilts, a key, Win combinations, an app left alone), scroll (Smooth scrolling: notch totals, glide, Ctrl+wheel, leaving the window, a game in front, Linear, per-app speeds), switcher (the App switcher by shortcut and Radial slice: Enter, Esc, search, arrows, where focus lands), scrolling (a Release build: scrolling capture by hand and with Auto over an Edge page, a long text window, Notepad and Settings, every saved PNG checked row for row; scrolling.ps1; waits up to 25 minutes), capture (Debug builds only: the capture layer's freeze, modes, keys, delay and Print Screen, with Windows' Print Screen setting; capture.ps1).
#>
param(
    [Parameter(Mandatory)][string]$App,
    [Parameter(Mandatory)][string]$Out,
    [string[]]$Checks = @('radial', 'cost'),
    [int]$TimeoutMinutes = 15
)

$ErrorActionPreference = 'Stop'
$App = (Resolve-Path -LiteralPath $App).Path
if (-not (Test-Path -LiteralPath (Join-Path $App 'Chippi.exe'))) { throw "No Chippi.exe in $App" }
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot '..\..\..')).Path

# The Sandbox's window comes to the front: never over a game or a call.
& powershell -NoProfile -ExecutionPolicy Bypass -File (Join-Path $repo 'build\fullscreen-check.ps1')
if ($LASTEXITCODE -ne 0) { throw 'A fullscreen app or Zoom is in front. Run this later.' }
$running = wsb list --raw | ConvertFrom-Json
if ($LASTEXITCODE -ne 0 -or @($running.WindowsSandboxEnvironments).Count -gt 0) {
    throw 'Windows Sandbox is already running, or its state could not be read. Wait for it to close.'
}

if (($Checks | ForEach-Object { $_ -split ',' }) -contains 'scrolling' -and $TimeoutMinutes -lt 25) { $TimeoutMinutes = 25 }
New-Item -ItemType Directory -Force -Path $Out | Out-Null
$Out = (Resolve-Path -LiteralPath $Out).Path
Get-ChildItem -LiteralPath $Out -Force | Remove-Item -Recurse -Force
Set-Content -LiteralPath (Join-Path $Out 'checks.txt') -Value (($Checks | ForEach-Object { $_ -split ',' }) -join ',') -Encoding ASCII

$escape = { param($value) [Security.SecurityElement]::Escape($value) }
# vGPU off: the guest renders in software. Shutting a Sandbox down that shares the host's GPU hung the owner's PC twice
# (2026-12-03, no bugcheck or dump), so no config here lends it the GPU.
$config = @"
<Configuration>
  <vGPU>Disable</vGPU>
  <Networking>Disable</Networking>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <AudioInput>Disable</AudioInput>
  <VideoInput>Disable</VideoInput>
  <PrinterRedirection>Disable</PrinterRedirection>
  <MappedFolders>
    <MappedFolder><HostFolder>$(& $escape $App)</HostFolder><SandboxFolder>C:\chippi</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(& $escape $PSScriptRoot)</HostFolder><SandboxFolder>C:\probe</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$(& $escape $Out)</HostFolder><SandboxFolder>C:\results</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell.exe -NoProfile -ExecutionPolicy Bypass -File C:\probe\probe.ps1</Command></LogonCommand>
</Configuration>
"@

# The host starts and stops the Sandbox by its own id with wsb: the guest never shuts itself down, and no Sandbox process
# is ever killed, since an abrupt end is what hung the host.
$sandboxId = [Guid]::NewGuid().ToString()
Set-Content -LiteralPath (Join-Path $Out 'sandbox-id.txt') -Value $sandboxId -Encoding ASCII
$started = Get-Date
try {
    wsb start --id $sandboxId --config $config
    if ($LASTEXITCODE -ne 0) { throw 'Sandbox start failed.' }
    # The probe drives real windows, so the session is shown: connect opens its window.
    Start-Process -FilePath wsb.exe -ArgumentList "connect --id $sandboxId"
    $done = Join-Path $Out 'done.txt'
    while (-not (Test-Path -LiteralPath $done)) {
        if ((Get-Date) - $started -gt [TimeSpan]::FromMinutes($TimeoutMinutes)) { throw "No result after $TimeoutMinutes minutes; see $Out\probe.log" }
        Start-Sleep -Seconds 5
    }
    # Let the guest finish writing its results before it's stopped.
    Start-Sleep -Seconds 5
}
finally {
    # Stop only the id this run made, also after a failure.
    wsb stop --id $sandboxId
    if ($LASTEXITCODE -ne 0) { Write-Warning "Sandbox stop failed for $sandboxId; run: wsb stop --id $sandboxId" }
}
$reportPath = Join-Path $Out 'results.json'
Get-Content -LiteralPath $reportPath
if (($Checks | ForEach-Object { $_ -split ',' }) -contains 'arrangements') {
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if ($report.error -or $report.arrangements.passed -ne $true) { throw 'Arrangements Sandbox check failed; see results.json' }
}
if (($Checks | ForEach-Object { $_ -split ',' }) -contains 'screen-capture') {
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if ($report.error -or $report.screenCapture.passed -ne $true) { throw 'Screen capture Sandbox check failed; see results.json' }
}
if (($Checks | ForEach-Object { $_ -split ',' }) -contains 'scrolling') {
    $report = Get-Content -LiteralPath $reportPath -Raw | ConvertFrom-Json
    if ($report.error -or $report.scrolling.passed -ne $true) { throw 'Scrolling capture Sandbox check failed; see results.json' }
}
