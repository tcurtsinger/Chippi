# Input checks in Windows Sandbox

Real keyboard and mouse hooks are checked here, never on the owner's PC (docs/phase-6/architecture.md section 8). `run.ps1`
starts Windows Sandbox (networking and clipboard redirection off) with a published Chippi, a target window and a probe. The
probe sends input with `SendInput` and no Chippi marker, so Chippi takes it for a hand's, aims it at the target, and writes
what arrived.

## Run it

1. Build a self-contained Chippi into a folder of its own (the Sandbox has no .NET). `dotnet publish` needs `pwsh` for the
   soundboard tools; a self-contained build doesn't:

   ```powershell
   cmd /c "dotnet build src/Chippi.App/Chippi.App.csproj -c Release -r win-x64 --self-contained -p:OutDir=%TEMP%\chippi-sandbox\app\"
   ```

   Use `-c Debug` for the `watchdog` and `pause` checks: only Debug builds can drop their own hooks or add the probe's
   filter.
2. Run the checks. The Sandbox window comes to the front, so `run.ps1` refuses while a fullscreen app or Zoom is in front,
   and while another Sandbox runs (only one can):

   ```powershell
   powershell -ExecutionPolicy Bypass -File tests\Chippi.Input.Tests\Sandbox\run.ps1 -App $env:TEMP\chippi-sandbox\app -Out $env:TEMP\chippi-sandbox\out -Checks radial,cost
   ```

   It waits for the probe (about 2 minutes, 5 with `cost`), stops the Sandbox from the host (`wsb stop` with its own id; the guest never shuts itself down, and its config turns vGPU off: AGENTS.md says why) and prints `results.json`.

## Checks

| Check | What the probe does | What passes |
|---|---|---|
| `radial` | A dev profile with only the Radial menu (Middle and Back open it; four Text slices type `up`, `right`, `down`, `left`). A quick middle click; a middle hold, flick up and let go; a Back hold, flick right and let go; a middle drag; a middle hold with Esc | The click reaches the target down then up; the flicks type `up` and `right` and nothing of the wheel's reaches the target; the drag reaches it down then up; Esc types nothing and reaches nothing |
| `debounce` | A dev profile with only Debounce (clicks 25 ms, keys 20 ms; `CHIPPI_DEBOUNCE_INJECTED=1` so it acts on `SendInput`). Left clicks and key taps with 2 ms and 60 ms between a release and the next press, a slow hold with a second press, other keys 2 ms apart, a held key repeating, 20 fast taps | The 2 ms pair reaches the target once and the 60 ms pair twice, for clicks and keys; the other key, the repeats, and the slow second press all arrive |
| `scroll` | Smooth scrolling on `SendInput` (`CHIPPI_SMOOTH_INJECTED=1`), against `scroll-target.ps1`: a topmost window of 2,000 lines that logs every wheel message (time, delta, first visible line). One Chippi run per setting: off, Smooth, Linear, both, an app left alone, an app at 200%. Notches 10 ms and 300 ms apart, a reversal, Ctrl+wheel, a sideways notch, a fine delta (30), the pointer leaving the window mid-glide, Ctrl pressed mid-glide, a game coming to the front mid-glide | The same notch count gives the same total delta, fast or slow. A glide is many small messages. Ctrl+wheel, the fine delta and a notch over the game arrive whole and at once. Nothing reaches the window after the pointer leaves, Ctrl goes down mid-glide or the game comes forward. Linear turns a 480 message into 120. An app left alone gets its notch whole; at 200% it gets 240 |
| `shortcuts` | A dev profile with only Shortcuts and eight bindings (Back, Forward, Middle, wheel tilt right and left, Ctrl+Alt+K, Win+J, Win+Y; `CHIPPI_SHORTCUTS_PROBE` makes a fired binding write its name to a file, as the shared action runner isn't in the shell yet). Another process holds Win+Y first, so Chippi's `RegisterHotKey` for it is refused. Back, Forward and Middle clicks, a Back held 600 ms, a Left click, a tilt of one notch, two notches left and four 30s, the keys, a plain K, Win alone. Then again with the target's app on the mouse section's list | Each binding fires once and the target hears none of it (no click, no key); Left and the plain K reach the target; Win+J opens no Start; Win+Y fires nothing and the other app hears it; Win alone still does; in the listed app the buttons and tilt reach the target and nothing fires, while Ctrl+Alt+K still does |
| `caps` | The Shortcuts fixture plus Caps+K bound, Ctrl+Alt+Shift held for unbound keys, tap Nothing. Bound K and its repeat, unbound M, a solo tap and a 600 ms solo hold | K fires once and reaches no target; M arrives with Ctrl+Alt+Shift; solo presses send nothing; `capsBefore` and `capsAfter` remain equal. Toggle state is sampled on the target UI thread. |
| `editor` | Settings > Shortcuts driven through UI Automation with real input: a dev profile with Shortcuts (one binding, Ctrl+Alt+K) and the Radial menu holding Middle; another process holds Win+Y. Opens Settings, picks Snap right from the dropdown (searching "snap"), records Ctrl+Alt+K, Win+Y and Ctrl+Alt+J, presses the saved keys, then records Middle and Back; with combos off, taps Caps Lock then M in the Caps Lock door; toggles the Alt chip through UI Automation | Ctrl+Alt+K shows "KeyAct already uses this", Win+Y "Another app uses this", Middle "The Radial menu uses this", each with Save off; Ctrl+Alt+J and Back leave no line and Save on; Save writes the binding to settings.json; Ctrl+Alt+J then logs "Snap right|InFront"; Caps Lock then M records M (the held key isn't the combo's key); the Alt chip's toggle saves `capsModifiers` as "ctrl, shift"; screenshots of each step in `editor-*.png` |
| `snippets` | Text snippets alone, expansion on, against `target.ps1` (and `password-target.ps1`): `;em` right away, `;go` then Space and then Enter, an accent, an emoji and a new line, a 200 character snippet, `{{clipboard}}` with a sentinel on the clipboard, an unmatched trigger, Backspace, a click mid-trigger, keys typed the moment a trigger completes, Ctrl held past the one-second wait, a password box | Each expands to its text once; nothing typed is lost; the clipboard still holds the sentinel; a click mid-trigger and a password box expand nothing; keys typed right after a trigger are never deleted (the expansion is dropped or lands whole); Ctrl held past the wait types and deletes nothing; `snippetLog` has the time from the last trigger key to the finished text |
| `switcher` | The App switcher on Ctrl+Alt+J and the Radial menu's up slice, between the target and a second window (`target.ps1 -Other`, "Probe other" at 400,0). Shortcut then Enter; shortcut then Esc; shortcut, type "targ", Enter; shortcut, Left, Enter; the Radial slice then Enter; the Radial slice then Esc. After each, a letter is typed. Then five more shortcut opens for their times. Screenshots of the open overlay in `switcher-*.png` | Each step ends with the expected window in front and the letter in it. Enter, Esc, Left and the search letters reach neither window (only the shortcut's Ctrl and Alt do, before the hotkey). `overlayInFrontMs` (key or release to the overlay in front) is set for every step, the Radial ones included, since they need the overlay's tap and retry. The shots show live previews in the cards |
| `capture` | `capture.ps1`, needing a Debug build: the capture layer before any capture feature exists. `CHIPPI_CAPTURE_PROBE` gives each mode a shortcut (Ctrl+Alt+1 Region, 2 Window, 3 Screen, 4 All displays, 5 Freeform, 6 Last region, 7 Pick a point, 8 Region after 3 s, 9 Region as a swallowed press, Print Screen Region), stands in for a feature (two plain bars; Enter finishes, Esc cancels) and logs each event to `capture-probe.log`. Chippi runs in the Sandbox's normal profile, so Windows' Print Screen setting there is the real one. `capture-fixture.ps1` is the known pixels: "Capture fixture" at 200,150, left half #FF2050, right half #20C060. A drag, a click on the window, Esc, a Ctrl drag, arrows and Ctrl+A, each mode, a pick and a right click, the delay and its cancel by the starter, Print Screen with the fixture in front; ten timed opens and thirty handle releases; then Windows' switch set back to 1 and Print Screen again, then to 0 and Print Screen once more. Screenshots in `capture-*.png`, timings in `capture-timings.txt` (`CHIPPI_CAPTURE_TIMINGS`) | `settingWhileHeld` is 0 (`settingBefore` unset). Every `frozen` has the fixture's colours at 300,300 and 650,300 (no overlay in the read), and `foreground` "Chippi capture". The drag's `cut` matches its rectangle; a click and Window mode take "Capture fixture"; Window mode's drag selects nothing; Ctrl drag has `fastPath`; Right moves the selection a pixel, Shift+Down grows it a pixel and Ctrl+A takes the display. Each scenario's `after` is "Capture fixture". The pick reads #FF2050; the right click cancels. The delay keeps the fixture in front while counting, then freezes; cancelled, it never freezes. Print Screen freezes with no Windows clipper running. With Windows' switch back on (the value, then the settings-change broadcast), `usedByWindows` shows "Used by Windows" with `held=False`, the setting stays 1 and Chippi doesn't freeze. Windows' clipper didn't open there in the Sandbox (2026-11-06, `windowsClipper` empty, two presses): once Chippi has turned the switch off, a flip from outside doesn't bring Windows' own Print Screen back in that session, so the owner's live check covers the real Settings switch. Turned off again, `afterTurnedOff` has no "Used by Windows" and Print Screen freezes with no clipper |
| `results` | `results.ps1`, needing a Debug build with Color picker and Text and QR installed. Real picks, text reads, QR scans and page fallbacks on the real overlay, over `results-fixture.ps1`'s window and the images `results-qr.png` and `results-qr-damaged.png`. Each copy is read back inside the Sandbox. Screenshots in `results-*.png`, timings in `capture-timings.txt` | Color picker copies the fixture's colour; a QR code opens the QR page and a damaged one reads "That code can't be read"; Esc after a tiny drag or after Reselect ends the capture. No OCR language is installed there, so text reads show "No OCR language installed"; real OCR is the owner's live check |
| `timestamps` | Its own mouse hook logs each move's timestamp beside a `Stopwatch` reading, 400 moves 2 ms apart (`hook-clock.csv`) | How often the hook's own timestamp ticks, against the clock Debounce uses |
| `cost` | Moves the pointer in circles, up to 1,000 moves a second, for 60 s, three times, with the Radial menu's hooks in | `cost` lists Chippi's CPU milliseconds per run; compare with a build of `main` |
| `watchdog` | A Debug build drops both hooks 45 s after start (`CHIPPI_INPUT_DROP_HOOKS`); the probe moves the pointer and presses Shift for 10 s, then flicks up | The flick types `up` again, and `hubLog` has the hub putting both hooks back |
| `pause` | A Debug build adds a filter that pauses and keeps F24 (`CHIPPI_INPUT_PROBE_FILTER`). `target.ps1 -Fullscreen` is the game: a borderless window over the screen that logs to `fullscreen.log`. F24 windowed and over the game; a middle flick over the game and windowed, with Open over fullscreen apps off; F24 held while the game comes to the front. Then again with Always on, with `powershell.exe` (the target) on Pause in these apps, and with no Radial menu | Windowed, F24 reaches nothing; over the game it does, down and up. The flick over the game reaches the game and opens nothing; windowed it types `up`. The held F24's up reaches nobody. With Always on, F24 over the game reaches nothing; with the target listed, F24 reaches it. With no Radial menu, `hubLog` has the keyboard hook coming off for the game and going back in after it |

`hook-timings.csv` (from `CHIPPI_INPUT_TIMINGS`) has the hooks' time per event: count, median, p99, p99.9 and the longest,
in microseconds. A build without the hub writes none.

## Adding a check

Add it to `probe.ps1` under its own name in `checks.txt`, aim its input at the target (100,100, 800 by 600, a text box
that logs every button and key reaching it), and put what it found in `$found`. Seed the dev profile with only the
features the check needs.

## Snap

Pass -Checks snap with a self-contained Release x64 app. This check installs only Snap, Shortcuts and Quick actions
in the sandbox dev profile. It creates two text files in the results folder and opens them in separate Notepad windows
(standard WinForms editors when Notepad is absent). The guest launcher uses a restricted medium-integrity token
with the guest console, so native GUI startup works even when the Sandbox image has UAC disabled.
It exercises placement and Restore through the shared action runner, creates and assigns a layout in Settings through
UI Automation, then drives native Shift+drag, Escape and Shift release. Its screenshots, assertions and DWM-sampled
placement timings are written to the output folder. It never accesses the clipboard.

The Sandbox supplies only one display and DPI. Physical mixed-DPI, multiple-monitor placement and disconnect still
need a suitable isolated desktop or the owner's live check. Plain top-edge Windows Snap and app-specific fixed/minimum
sizes also remain live checks unless explicitly recorded in the probe result.
## Arrangements

`-Checks arrangements` uses the same self-contained app and medium-integrity guest launcher as Snap. It creates twelve
standard editor windows across three disposable fixture executables, closes six, and launches three seeded arrangements
through their shared shortcuts. It checks reuse without duplicates, restored bounds on the same display, missing-display
fallback, normal/maximized/minimized state, minimized-from-maximized restoration, and foreground retention when all
windows already exist. It compares GetWindowRect after saved maximize with a real Windows maximize and saves both
screenshots. It also captures an app-cloaked window and two shortcuts with different arguments to verify that the
hidden window is excluded and capture never guesses a shortcut. Completion timings include app startup.

The completed script also uses real Settings capture and Save, checks Cancel and the fixed 60-second deadline, and
checks executable manifests and Run as administrator shortcuts without a UAC prompt. A launched fullscreen fixture is
skipped without stopping the following row. No fixture touches the clipboard, network, Sound modules or host windows.
Physical display changes, packaged activation and app-specific fixed/minimum sizes remain owner checks.
Screen capture's feature check is `run.ps1 -App <self-contained folder> -Out <new temp folder> -Checks screen-capture`. It runs the real module against capture-fixture.ps1: redaction and source-resolution copy, object edits, text Escape, crop, Save as Cancel, Save, Settings Recent and Annotate. Clipboard access and disposable output files stay inside the Sandbox. Evidence is screen-capture-*.png and screen-capture-timings.txt.

## Scrolling capture

| Check | What the probe does | What passes |
|---|---|---|
| `scrolling` | `scrolling.ps1`, a Release self-contained build (the Sandbox has no .NET; allow 25 minutes). The real Screen capture module with "Capture scrolling area" on Ctrl+Alt+0, over four fixtures. An Edge page (`--force-renderer-accessibility`; sticky header and footer, fixed sidebar, 2,000 rows of 40 px, each with a four-cell index stripe in eight colors) captured by hand twice, the content alone and then the whole page with its sidebar and scrollbar: wheel `SendInput` slow (1 notch), medium (2 notches 30 ms apart), fast (3 notches 8 ms apart), a step back up, one burst of 40 notches in 120 ms ("Too fast"), then back up until it clears, then on. "Long text" (`scrolling-fixture.ps1`: 1,000 striped lines in a rich text box) by hand and then with Auto to its end. Notepad (1,000 numbered lines) and Windows Settings (About) with Auto where it is offered, recorded only: they have no stripe | `scrolling-verify.ps1` reads each saved PNG: every row once, in order, none missing or cut, starting at row 0; the sticky header once at the top and the footer once at the bottom; the page color between rows untouched (no overlay frame, dim, bar or preview in the frames). Auto is offered on Edge (the posted wheel scrolls the page: the check runs it to "End reached" or Stop after 15 s, and requires the bar to have left "Scroll"), and on Long text, where it ends with "End reached" with rows 0 to at least 998. Too fast shows after the burst and clears on catching up |
| `folders` | `folders.ps1`, a self-contained build, the guest's real profile (a disposable session): seeds the macOS shell and Finder with Open folders in Finder on, opens a fixture folder with Windows (ShellExecute), opens the Recycle Bin, records "Show in folder" (`explorer /select`), kills Chippi, starts it with the switch off, then turns it on again and runs `Chippi.exe --restore` | The folders' default verb (HKCU `Directory\shell`, `Drive\shell`) becomes `ChippiFinder` only after `folder-verbs.json` holds the originals; the fixture opens in a Finder window and no Explorer window; the Recycle Bin opens in Explorer; after the kill the verb and journal stay, and the next start puts the originals back and removes the verb; `--restore` does the same with Chippi running; timings in `folders-partial.json`, screenshots `folders-*.png` |

Evidence is `scrolling-*.png` (screens at each step, and the saved results: `scrolling-edge-content.png`, `scrolling-edge-whole.png`, `scrolling-text-hand.png`, `scrolling-text-auto.png`, `scrolling-notepad.png`, `scrolling-settings.png`), `scrolling-timings.txt` (release to bar and Done to the result as the probe sees them, Auto's total time; the app's own spans, `scroll-start`, `scroll-done`, `scroll-shown` and `auto-step`, are in `scrolling-capture-timings.txt`) and the per-image verdicts in `results.json` and `probe.log` (`VERIFY` lines). The verifier also runs on the host over any PNG: dot-source `scrolling-verify.ps1` and call `[ScrollVerify]::Check($png, $header, $footer, $background)` (an `int[3]` each, or `$null`); it reads only the file. The brief's target is five clean runs per fixture, so run the check five times. Notepad and Settings aren't verified row for row; their results are looked at.
