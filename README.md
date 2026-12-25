# TDP Overlay

A tray app with an always-on-top overlay for the AMD TDP toolkit (`TDP_UV_MENU_FAST.bat`,
`TDP_APP_PROFILES.ps1`). It watches which application is in front, lets you pick or create a
TDP / CPU / GPU profile for it with the **1-9 and 0** keys, applies it with the same commands,
delays and read-back verification the toolkit scripts use, and shows the values that are
currently applied.

It shares `TDP_APP_PROFILES.json` with `TDP_APP_PROFILES.bat`, so both managers see the same
profiles and the same recently-used order.

## Install

1. Build the zip (see [Build](#build)) and extract it **into the toolkit folder** — the folder
   that holds `TDP_UV_MENU_FAST.bat` and `_files\`. It auto-detects that folder from the
   executable's location (up to three levels up); Settings lets you point at another folder.
2. Start `TdpOverlay.exe` once. Windows asks for elevation (UAC), because RyzenAdj and
   `powercfg` writes need an administrator token.
3. Tick **Start with Windows** in Settings if you want it at logon. That registers a Task
   Scheduler logon task with highest privileges, so the logon itself shows no UAC prompt. The task
   is created with *start on battery allowed*, *do not stop on battery* and *no execution time
   limit* — Windows would otherwise default it to "only start if the computer is on AC power" and
   "stop the task if it runs longer than three days".

## Using it

- **Shortcut (default `Ctrl+Alt+T`, changeable in Settings)** opens the overlay over the
  focused application's monitor, above every other window.
- In the overlay:
  - **1-9 / 0** apply the listed profile immediately.
  - **N** creates a new profile for the focused application.
  - **C** saves the settings that are live on the machine right now as a profile for the focused
    application; the dialog offers that app's existing profiles to overwrite, or a new name.
  - **M** opens the manual TDP / CPU / GPU dropdowns (TDP 5-30 W in 1 W steps, CPU cap 4700-800 MHz,
    static GPU clock 200-3000 MHz, each list ending in a custom value).
  - **B** opens `TDP_UV_MENU_FAST.bat`.
  - **S** opens Settings.
  - **Esc** closes the overlay; focus returns to the app you came from.
- The first entry is always the stored default profile for the focused app, marked
  *app default*. It is followed by that app's other profiles, then by your most recently used
  profiles (marked *recent*).
- **Picking a profile also stores it as that app's default** (toggleable in Settings). With
  automatic switching on, that profile is applied again whenever the app comes to the front.
- **When a fullscreen application closes**, the machine default profile is applied.
- **Switch profiles automatically** can be turned off in Settings. Nothing is then applied
  automatically, and the overlay still lists the app's default profile as its first entry.
- The main window shows the currently applied TDP (read back from RyzenAdj), the powercfg
  maximum processor frequency for AC and DC, the remembered static GPU clock, a manual apply
  row, and the whole profile list (apply, new, edit, delete, set app default, set machine
  default).

## What an apply does

Identical to `TDP_APP_PROFILES.ps1`'s `Apply-Profile`, in the same order:

1. `ryzenadj.exe -i --stapm-limit=W --fast-limit=W --slow-limit=W --apu-slow-limit=W`, run from
   the toolkit root. All four limits are read back and must match within 0.1 W, otherwise the
   apply stops before CPU/GPU commands are sent.
2. `powercfg` minimum processor state fixes for any scheme whose floor would exceed the cap,
   then the toolkit's two-second CPU pause.
3. `powercfg` `PROCFREQMAX` / `PROCFREQMAX1` for AC and DC on every scheme (all installed
   schemes when `_files\schemeall.bat` exists), plus the per-profile indexes and the active
   overlay schemes.
4. `ryzenadj.exe -i --gfx-clk=MHz` when a static GPU clock is set. `0` means *GPU Disable*
   (menu A): no clock command is sent at all.
5. `_files\_sleep_fix.bat`, `powercfg -OverlaySetActive OVERLAY_SCHEME_MAX` / `_NONE`,
   `powercfg -S scheme_current`.
6. On success the toolkit's remembered values are rewritten (`_files\_amdclock.bat`,
   `_files\_gpu_state1.bat`) and `TDP_SLEEP.bat` is updated to restore the new TDP/GPU values
   on resume (its previous version is kept as `TDP_SLEEP.bat.app-profiles.bak`).

RyzenAdj failures are appended to `TDP_APP_PROFILES_APPLY.log` exactly like the batch manager.
The app's own log is `%LocalAppData%\TdpOverlay\app.log`.

## Behaviour worth knowing

- **Fullscreen detection** compares the foreground window's rectangle with its monitor. That
  covers borderless fullscreen (what almost every modern game uses). A game running in
  *exclusive* fullscreen mode takes the display away from the desktop, so no ordinary topmost
  window can be drawn over it — switch the game to borderless/windowed fullscreen if the overlay
  does not appear.
- **Automatic switching** reacts to the foreground application: when an app with a stored
  default profile comes to the front, that profile is applied. When an app the current settings
  were applied for is closed - a game, or any app you picked a profile for - the app that now has
  the foreground takes over: its own default profile if it has one, otherwise the machine default.
  Detection uses the app's process, so it also works when you had already alt-tabbed away before
  closing it. Nothing is applied while the option is off.
- **Profiles created without an executable path** (imported presets) match by executable name
  only, like the batch manager.
- **Settings file**: `%AppData%\TdpOverlay\settings.json` (atomic save, previous version kept as
  `.bak`). Profiles stay in the toolkit folder.
- Closing the window keeps the app in the notification area when *Close to tray* is on (default).

## Build

CI is the build authority (`.github/workflows/build.yml`, `windows-latest`), and it publishes
two flavors:

- `TdpOverlay-win-x64` — self-contained single file (no .NET runtime needed).
- `TdpOverlay-win-x64-framework` — framework dependent (needs the .NET 8 desktop runtime).

Locally: `dotnet publish TdpOverlay.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true`.
The icon is generated by `python3 tools/generate-icon.py` (committed as `Assets/app.ico`).
