# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) Chippi contributors

# Dot-sourced by the Sandbox runners. Only the host ends a Sandbox, by the id it started it with (AGENTS.md).

function Test-ChippiSandbox([string]$Id) {
    $list = wsb list --raw | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0) { return $null } # unknown
    $running = @($list.WindowsSandboxEnvironments) | ForEach-Object { $_ | ConvertTo-Json -Compress }
    return [bool](@($running) -match [regex]::Escape($Id))
}

# Stops the Sandbox with this id and waits until wsb no longer lists it: up to three stops, 60 s each. Returns $null once
# it's gone, or what went wrong; it never kills a Sandbox process.
function Stop-ChippiSandbox([string]$Id) {
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        wsb stop --id $Id | Out-Null
        $deadline = (Get-Date).AddSeconds(60)
        while ((Get-Date) -lt $deadline) {
            if ((Test-ChippiSandbox $Id) -eq $false) { return $null }
            Start-Sleep -Seconds 2
        }
    }
    return "Sandbox $Id is still running or its state can't be read. Stop it with: wsb stop --id $Id"
}

# Runs $Body, then always stops the Sandbox. Throws the body's error, the stop's, or both, so neither hides the other.
function Invoke-ChippiSandbox([string]$Id, [scriptblock]$Body) {
    $failure = $null
    try { & $Body }
    catch { $failure = $_ }
    $stopped = Stop-ChippiSandbox $Id
    if ($failure -and $stopped) { throw "$($failure.Exception.Message) Also: $stopped" }
    if ($failure) { throw $failure }
    if ($stopped) { throw $stopped }
}
