# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) Chippi contributors

# Dot-sourced by the Sandbox runners. Only the host ends a Sandbox, by the id it started it with (AGENTS.md).
# build/sandbox-stop-check.ps1 runs these against a stand-in wsb.

# $true while wsb lists the id, $false once a valid list lacks it, $null when the list can't be read or isn't one.
function Test-ChippiSandbox([string]$Id) {
    try {
        $raw = wsb list --raw
        if ($LASTEXITCODE -ne 0) { return $null }
        $list = ($raw -join "`n") | ConvertFrom-Json
        if ($null -eq $list -or $list.PSObject.Properties.Name -notcontains 'WindowsSandboxEnvironments') { return $null }
        $environments = $list.WindowsSandboxEnvironments
        if ($environments -isnot [array]) { return $null }
        # Each entry is its id, or an object with an Id; anything else isn't a list this can read.
        $ids = foreach ($entry in $environments) {
            if ($entry -is [string]) { $entry }
            elseif ($null -ne $entry -and $entry.PSObject.Properties.Name -contains 'Id' -and $entry.Id -is [string]) { $entry.Id }
            else { return $null }
        }
        return @($ids) -contains $Id
    }
    catch { return $null }
}

# Stops the Sandbox with this id and waits until a valid wsb list no longer has it: up to three stops, $Wait seconds each.
# Returns $null once it's gone, or what went wrong; it never kills a Sandbox process.
function Stop-ChippiSandbox([string]$Id, [int]$Wait = 60) {
    for ($attempt = 1; $attempt -le 3; $attempt++) {
        try { wsb stop --id $Id | Out-Null } catch { }
        $deadline = (Get-Date).AddSeconds($Wait)
        do {
            if ((Test-ChippiSandbox $Id) -eq $false) { return $null }
            Start-Sleep -Milliseconds 500
        } while ((Get-Date) -lt $deadline)
    }
    return "Sandbox $Id is still running or its state can't be read. Stop it with: wsb stop --id $Id"
}

# Runs $Body, then always stops the Sandbox, also when the runner is interrupted. Throws the body's error, the stop's, or
# both, so neither hides the other.
function Invoke-ChippiSandbox([string]$Id, [scriptblock]$Body, [int]$Wait = 60) {
    $failure = $null
    $stopped = $null
    try { & $Body }
    catch { $failure = $_ }
    finally { $stopped = Stop-ChippiSandbox $Id $Wait }
    if ($failure -and $stopped) { throw "$($failure.Exception.Message) Also: $stopped" }
    if ($failure) { throw $failure }
    if ($stopped) { throw $stopped }
}
