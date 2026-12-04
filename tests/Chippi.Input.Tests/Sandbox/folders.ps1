# SPDX-License-Identifier: GPL-3.0-or-later
# Copyright (C) Chippi contributors

# Open folders in Finder, inside the isolated Sandbox harness only: the real profile's Chippi.exe in this disposable Windows
# session changes the guest's own HKCU folder classes. Checks the take, a folder opened with Windows landing in Finder, a
# special shell folder staying in Explorer, a killed Chippi's verb put back by the next start, and --restore. No clipboard.
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
$uia = [System.Windows.Automation.AutomationElement]
$answer = [ordered]@{ checks = [ordered]@{}; timingsMs = [ordered]@{}; limits = @('"Show in folder" from other apps (SHOpenFolderAndSelectItems) is recorded, not required: Windows may open Explorer itself') }
$classes = 'HKCU:\Software\Classes'
$journal = Join-Path $env:LOCALAPPDATA 'Chippi\data\finder\folder-verbs.json'
$settingsFile = Join-Path $env:APPDATA 'Chippi\settings.json'

function Shot([string]$name) {
    $screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
    $bitmap = New-Object System.Drawing.Bitmap $screen.Width, $screen.Height
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    try { $graphics.CopyFromScreen($screen.Left, $screen.Top, 0, 0, $bitmap.Size); $bitmap.Save("C:\results\folders-$name.png") }
    finally { $graphics.Dispose(); $bitmap.Dispose() }
}
function Check([string]$name, [bool]$ok) {
    $answer.checks[$name] = $ok
    Note "folders $name : $ok"
    if (-not $ok) { Shot 'failed'; throw "Folders check failed: $name" }
}
function DefaultVerb([string]$key) { (Get-ItemProperty -LiteralPath "$classes\$key" -ErrorAction SilentlyContinue).'(default)' }
function Taken { (DefaultVerb 'Directory\shell') -eq 'ChippiFinder' -and (DefaultVerb 'Drive\shell') -eq 'ChippiFinder' }
function WaitFor([scriptblock]$condition, [int]$seconds = 30) {
    $end = (Get-Date).AddSeconds($seconds)
    do { if (& $condition) { return $true }; Start-Sleep -Milliseconds 200 } while ((Get-Date) -lt $end)
    return $false
}
function TopWindow([string]$name, [int]$processId) {
    $condition = New-Object System.Windows.Automation.PropertyCondition ($uia::NameProperty), $name
    foreach ($window in $uia::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children, $condition)) {
        if ($processId -eq 0 -or $window.Current.ProcessId -eq $processId) { return $window }
    }
    $null
}
# Explorer's own windows and where each one is (Shell.Application): Windows 11 titles them "<place> - File Explorer", with
# tabs, so a title says little. Each entry is the location's name and its file:// URL ('' for a shell place).
function ExplorerPlaces {
    $found = @()
    foreach ($window in @((New-Object -ComObject Shell.Application).Windows())) {
        try {
            if ([IO.Path]::GetFileName([string]$window.FullName) -ne 'explorer.exe') { continue }
            $found += [pscustomobject]@{ Name = [string]$window.LocationName; Url = [string]$window.LocationURL }
        } catch { }
    }
    $found
}
function ExplorerAt([string]$folder) {
    $url = ([Uri]$folder).AbsoluteUri.TrimEnd('/')
    @(ExplorerPlaces | Where-Object { $_.Url.TrimEnd('/') -eq $url }).Count -gt 0
}
function Seed([bool]$on) {
    New-Item -ItemType Directory -Force -Path (Split-Path $settingsFile) | Out-Null
    # The macOS shell is on (it hides this guest's taskbar, which only a Sandbox may), with Finder installed.
    $settings = @{ version = 1; app = @{ islandEnabled = $false }
        modules = @{ 'mac-desktop' = @{ style = 'macStyle'; island = $false }; finder = @{ opensFolders = $on } }
        features = @{ preset = 'custom'; installed = @('mac-desktop', 'finder'); capabilitiesUsed = @() } }
    $settings | ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $settingsFile -Encoding UTF8
}
function StartChippi { Start-Process 'C:\chippi\Chippi.exe' -PassThru }

$chippi = $null
try {
    # The guest's own originals: Drive\shell carries a verb of the user's, Directory\shell none.
    New-Item -Path "$classes\Drive\shell" -Force | Out-Null
    Set-ItemProperty -LiteralPath "$classes\Drive\shell" -Name '(default)' -Value 'find'
    $fixture = 'C:\folders-fixture\Alpha'
    New-Item -ItemType Directory -Force -Path $fixture | Out-Null
    Set-Content -LiteralPath (Join-Path $fixture 'note.txt') -Value 'Finder fixture' -Encoding ASCII

    # 1. The switch on: the verb is taken, the originals saved first.
    Seed $true
    $watch = [Diagnostics.Stopwatch]::StartNew()
    $chippi = StartChippi
    Check 'start-takes-the-folders' (WaitFor { Taken })
    $answer.timingsMs.startToTaken = $watch.ElapsedMilliseconds
    Check 'journal-saved' (Test-Path -LiteralPath $journal)
    $saved = Get-Content -LiteralPath $journal -Raw | ConvertFrom-Json
    Check 'journal-has-the-originals' ($saved.'Drive\shell' -eq 'find' -and $null -eq $saved.'Directory\shell')
    $command = (Get-ItemProperty -LiteralPath "$classes\Directory\shell\ChippiFinder\command").'(default)'
    Note "command: $command"
    Check 'verb-runs-chippi-with-finder' ($command -like '*Chippi.exe" --finder "%1"')

    # 2. A folder opened with Windows (ShellExecute, as the desktop and Run do) opens in Finder.
    $watch.Restart()
    Start-Process -FilePath $fixture
    Check 'folder-opens-in-finder' (WaitFor { $null -ne (TopWindow 'Alpha' $chippi.Id) } 15)
    $answer.timingsMs.openToFinderWindow = $watch.ElapsedMilliseconds
    Shot 'finder'
    Note "explorer places: $((ExplorerPlaces | ForEach-Object { "$($_.Name)|$($_.Url)" }) -join '; ')"
    Check 'no-explorer-window-for-it' (-not (ExplorerAt $fixture))

    # 3. A special shell folder isn't a directory: it stays Explorer's.
    Start-Process -FilePath 'shell:RecycleBinFolder'
    # The Recycle Bin has no file:// location: Explorer reports it by name, with an empty URL.
    Check 'recycle-bin-opens-in-explorer' (WaitFor { @(ExplorerPlaces | Where-Object { $_.Name -eq 'Recycle Bin' -and $_.Url -eq '' }).Count -gt 0 } 15)
    Shot 'recycle-bin'

    # 4. "Show in folder" from another app: recorded only.
    # A folder of its own, so the Finder window step 2 left open on Alpha can't be taken for this one's.
    $selectFolder = 'C:\folders-fixture\Beta'
    New-Item -ItemType Directory -Force -Path $selectFolder | Out-Null
    Set-Content -LiteralPath (Join-Path $selectFolder 'pick.txt') -Value 'Show in folder fixture' -Encoding ASCII
    Start-Process -FilePath explorer.exe -ArgumentList "/select,`"$selectFolder\pick.txt`""
    Start-Sleep -Seconds 3
    $answer.showInFolder = if (ExplorerAt $selectFolder) { 'Explorer' } elseif (TopWindow 'Beta' $chippi.Id) { 'Finder' } else { 'none found' }

    # 5. Chippi killed while holding them: the verb stays until the next start, which (switch off) puts them back.
    Stop-Process -Id $chippi.Id -Force
    $chippi.WaitForExit(10000) | Out-Null
    Check 'killed-leaves-the-journal' ((Taken) -and (Test-Path -LiteralPath $journal))
    Seed $false
    $chippi = StartChippi
    Check 'next-start-puts-them-back' (WaitFor { -not (Test-Path -LiteralPath $journal) })
    Check 'directory-original-back' ($null -eq (DefaultVerb 'Directory\shell'))
    Check 'drive-original-back' ((DefaultVerb 'Drive\shell') -eq 'find')
    Check 'verb-removed' (-not (Test-Path -LiteralPath "$classes\Directory\shell\ChippiFinder"))
    Stop-Process -Id $chippi.Id -Force
    $chippi.WaitForExit(10000) | Out-Null

    # 6. --restore with Chippi running and holding them: put back at once.
    Seed $true
    $chippi = StartChippi
    Check 'taken-again' (WaitFor { Taken })
    $watch.Restart()
    Start-Process 'C:\chippi\Chippi.exe' -ArgumentList '--restore' -Wait
    Check 'restore-puts-them-back' (WaitFor { -not (Taken) -and -not (Test-Path -LiteralPath $journal) } 15)
    $answer.timingsMs.restore = $watch.ElapsedMilliseconds
    Check 'restore-drive-original' ((DefaultVerb 'Drive\shell') -eq 'find')
    Shot 'after'
    $answer.passed = $true
}
finally {
    $answer | ConvertTo-Json -Depth 8 | Set-Content C:\results\folders-partial.json -Encoding UTF8
    Get-Process Chippi -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
    $logs = Join-Path $env:LOCALAPPDATA 'Chippi\logs'
    if (Test-Path $logs) { Copy-Item -LiteralPath $logs -Destination C:\results\chippi-logs -Recurse -Force }
}
$answer
