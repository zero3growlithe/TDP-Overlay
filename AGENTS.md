# AGENTS.md — TDP Overlay

Agent-facing project notes. Read this before changing anything here.

## What this repo is

A **WPF net8.0-windows tray app** (`TdpOverlay.exe`) that puts an always-on-top overlay over a
fullscreen game so a TDP / CPU / GPU profile can be picked with 1-9 and 0. It is a *companion* to
the AMD TDP toolkit (`TDP_UV_MENU_FAST.bat`, `TDP_APP_PROFILES.ps1`): it lives inside the toolkit
folder and shares `TDP_APP_PROFILES.json` with the batch manager.

## Build rules

- No local .NET SDK on the user's build host: **CI is the only compiler**. Push to `main` and
  watch `.github/workflows/build.yml`.
- `dotnet publish` produces two artifacts: `TdpOverlay-win-x64` (self-contained single file) and
  `TdpOverlay-win-x64-framework` (needs .NET 8 desktop runtime).
- A green run proves compilation only. Runtime behaviour (tray icon, overlay topmost, hotkey,
  RyzenAdj read-back) cannot be exercised on the Linux build host.
- The manifest is `requireAdministrator`: applying TDP limits needs an elevated token, so
  "start on login" must be a logon **scheduled task** with `/RL HIGHEST`
  (`Services/AutostartService.cs`), never the `Run` registry key (which would prompt UAC at logon).

## Architecture map

| File | Role |
| --- | --- |
| `App.xaml.cs` | Lifecycle, single instance (mutex + named event), services, async apply queue (`SemaphoreSlim`), auto-switch rules, tray/hotkey wiring |
| `Services/ToolkitPaths.cs` | Every path inside the toolkit folder; auto-detects the root from the exe location |
| `Services/ProfileStore.cs` | `TDP_APP_PROFILES.json` (Version/Profiles/RecentProfileIds), atomic save + `.bak`, legacy `TDP_PRESETS.CSV` import |
| `Services/TdpApplyService.cs` | The apply routine: a faithful port of `Apply-Profile` from `TDP_APP_PROFILES.ps1` (order, delays, read-back, `TDP_SLEEP.bat` update) |
| `Services/HardwareStatusService.cs` | Read-back for the UI: `ryzenadj -i` limits, `powercfg /q` PROCFREQMAX, remembered GPU state |
| `Services/ForegroundMonitor.cs` | 1 s `DispatcherTimer`: foreground app, fullscreen detection, fullscreen-app-closed event |
| `Services/HotkeyService.cs` | `RegisterHotKey` on a message-only `HwndSource` (works with no window alive) |
| `Services/TrayService.cs` | `NotifyIcon` on its own STA thread with its own WinForms message loop; balloon tips via a polled flag |
| `Services/AutostartService.cs` | Logon task via the ScheduledTasks module (`Register-ScheduledTask`) — single writer for "start with Windows"; `schtasks` only for query/delete. See invariant 11 |
| `Services/SettingsStore.cs` | `%AppData%\TdpOverlay\settings.json`, tmp → flush → `File.Replace` + `.bak` |
| `OverlayWindow.xaml(.cs)` | The overlay: numbered slots, N/C/M/B/S/Esc, manual panel, positioned with `SetWindowPos` over the focused window's monitor |
| `MainWindow.xaml(.cs)` | Dashboard: current values, manual apply, profile list, footer buttons, close-to-tray |
| `SettingsWindow.xaml(.cs)` | Hotkey capture, startup/tray flags, auto-switch flags, machine default picker, toolkit folder |
| `ProfileEditorWindow.xaml(.cs)` | Create/edit a profile (validation mirrors `Assert-Profile` in the PS script) |
| `Models/` | `TdpProfile`, `AppSettings`, `ProfileSlot`, `ProfileRow`, `ProfileChoice`, `HardwareStatus`, `ApplyOutcome` |

## Invariants that must not drift

1. **The apply order is the toolkit's.** TDP limits (verified within 0.1 W) → min-state fixes →
   2 s pause → PROCFREQMAX AC/DC → gfx-clk → `_sleep_fix.bat` → overlay refresh → remembered
   files → `TDP_SLEEP.bat`. A failed TDP step must stop before CPU/GPU commands.
2. **`ryzenadj` always gets `-i`.** The bundled v0.18.0 build crashes during cleanup
   (0xC0000005) when a settings command omits monitoring initialization.
3. **`GpuMHz == 0` means "send no GPU command"** (menu A) — do not "clear" a static clock.
4. **App identity is `name|path`, case folded.** Profiles with an empty path match by name only;
   `ResolveAppDefaultProfileId` also falls back to the name-only key.
5. **Profile JSON stays compatible with `TDP_APP_PROFILES.ps1`** (same property names, `Version`
   1, `RecentProfileIds`). An unreadable file is never overwritten.
6. **`--tray` keeps the window hidden; `--show` forces it.** The autostart task passes no
   arguments at all, so the saved setting and the task cannot disagree.
7. **Automatic switching tracks the app the settings were applied for**
   (`_appliedProfileAppKey` + `_appliedProfileProcessId`, set before the apply runs so an exit
   during the apply still counts). `ForegroundMonitor.WatchApplication` registers that process;
   when it dies `ApplicationClosed` fires and App applies the now-focused app's default profile,
   or the machine default when that app has none. Do **not** clear the state merely because a
   profile-less app came to the front - that is exactly the case where the closure has to restore
   the machine default. A foreground app that does have a default profile is applied by
   `OnForegroundChanged`; the closure handler must skip its own fallback in that case or the two
   would apply back to back.
8. **Close-to-tray**: `OnClosing` cancels and hides; with the option off it queues
   `ShutdownApplication()` on the dispatcher instead of tearing the tray down inside `Closing`.
9. **"Save current settings" reads the machine first** (`App.ReadStatusNowAsync`), never the cached
   `LastStatus`, which can be up to five seconds old. The editor's `_existing` field is what makes
   an overwrite an overwrite: `PrepareFromCurrent` sets it to the picked profile so the save keeps
   that profile's Id instead of creating a new one.
10. **One writer per setting**: everything funnels through `App.SaveSettings`, which re-registers
   the hotkey, writes the autostart task and saves the file.
11. **The logon task is registered with PowerShell, never `schtasks /Create`.** `schtasks` has no
   switch for the two defaults Windows stamps on a new task: "start the task only if the computer
   is on AC power" and "stop the task if it runs longer than three days". A logon app has to start
   on battery and stay up, so `AutostartService.Enable` runs
   `New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries
   -ExecutionTimeLimit ([TimeSpan]::Zero) -MultipleInstances IgnoreNew` +
   `Register-ScheduledTask -Force` via `powershell.exe -EncodedCommand` (base64 avoids every
   quoting problem in a path). `schtasks` stays for `/Query` and `/Delete` only.

## Pitfalls already paid for

- `Profiles.All()` is this project's own method — do not add `using System.Linq` for it.
- `Keyboard.Focus` / `System.Text` are not XAML `x:Name`s; the static audit's XNAME check flags
  them and that is expected.
- `Theme` keys live in `Themes/Dark.xaml` only (single dark theme, no light palette), so the
  audit's `App.xaml` resource check reports every key — also expected.
- WPF `PreviewKeyDown` reports `Key.System` while Alt is held; read `e.SystemKey` for chords.
- The overlay must not swallow digits typed into the manual fields: bail out when
  `Keyboard.FocusedElement is TextBox` (and hand focus back to the backdrop on Esc).

## Known limits

- Exclusive-fullscreen games hide every topmost window; borderless fullscreen works.
- The overlay is not a UIAccess process (it would need an Authenticode signature plus a
  Program Files location), so it cannot sit above the Start menu or the secure desktop.
- `powercfg` optional settings that the firmware rejects are counted and reported, not treated
  as failure — same as the batch manager.
