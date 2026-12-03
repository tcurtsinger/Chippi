# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) Chippi contributors

# Checks build/sandbox-stop.ps1 against a stand-in wsb: starts no Sandbox. Exits 1 when a case fails.
$ErrorActionPreference = 'Stop'
. (Join-Path $PSScriptRoot 'sandbox-stop.ps1')

$script:id = 'aaaaaaaa-1111-2222-3333-444444444444'
$script:stops = 0
$script:list = $null # what "wsb list --raw" prints for each call, in turn; the last repeats
$script:calls = 0
function wsb {
    if ($args[0] -eq 'stop') { $script:stops++; $global:LASTEXITCODE = 0; return }
    $global:LASTEXITCODE = 0
    $answer = $script:list[[Math]::Min($script:calls, $script:list.Count - 1)]
    $script:calls++
    if ($answer -eq 'FAIL') { $global:LASTEXITCODE = 1; return 'error' }
    return $answer
}
function Reset([string[]]$lists) { $script:stops = 0; $script:calls = 0; $script:list = $lists }

$listed = "{`"WindowsSandboxEnvironments`":[{`"Id`":`"$id`"}]}"
$gone = '{"WindowsSandboxEnvironments":[]}'
$failed = @()
function Case([string]$name, [bool]$ok) { if ($ok) { "ok   $name" } else { "FAIL $name"; $script:failed += $name } }

Reset @("{`"WindowsSandboxEnvironments`":[`"$id`"]}", $gone)
Case 'listed as a bare id, then gone' ($null -eq (Stop-ChippiSandbox $id 1) -and $script:stops -eq 1)

Reset @("{`"WindowsSandboxEnvironments`":[{`"Id`":`"another`"}]}")
Case 'another Sandbox listed: this one is gone' ($false -eq (Test-ChippiSandbox $id))

Reset @($listed, $gone)
Case 'listed, then gone after one stop' ($null -eq (Stop-ChippiSandbox $id 1) -and $script:stops -eq 1)

Reset @($listed)
$result = Stop-ChippiSandbox $id 1
Case 'still listed after three stops fails with the id' ($result -match [regex]::Escape($id) -and $script:stops -eq 3)

foreach ($bad in @('', 'not json', '{}', '{"Other":[]}', 'FAIL', '{"WindowsSandboxEnvironments":"unavailable"}', '{"WindowsSandboxEnvironments":[{"Name":"x"}]}', '{"WindowsSandboxEnvironments":[7]}')) {
    Reset @($bad)
    Case "unreadable list ('$bad') never counts as gone" ($null -eq (Test-ChippiSandbox $id) -and $null -ne (Stop-ChippiSandbox $id 1))
}

Reset @($gone)
try { Invoke-ChippiSandbox $id { throw 'guest failed' } 1; $message = '' } catch { $message = $_.Exception.Message }
Case 'a guest error is thrown after the stop' ($message -eq 'guest failed' -and $script:stops -eq 1)

Reset @($listed)
try { Invoke-ChippiSandbox $id { throw 'guest failed' } 1; $message = '' } catch { $message = $_.Exception.Message }
Case 'a guest error and a failed stop are both reported' ($message -match 'guest failed' -and $message -match [regex]::Escape($id))

Reset @($gone)
$ran = $false
Invoke-ChippiSandbox $id { $script:ran = $true } 1
Case 'a body that succeeds runs and the Sandbox is stopped' ($script:ran -and $script:stops -eq 1)

if ($failed.Count -gt 0) { exit 1 }
