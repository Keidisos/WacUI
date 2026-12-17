# WacUI

A macOS-style shell for Windows 11: a **top menu bar** and a **Dock** that visually replace the Windows taskbar. WacUI runs on top of Explorer (it never replaces it), needs no administrator rights, and always restores the Windows taskbar when it exits or crashes.

> **Status:** phases 0 to 6 done: top bar, Dock, Launchpad, settings, glass look, notification center, control center, and an installer. See [docs/ROADMAP.md](docs/ROADMAP.md).

## Install
Download `WacUI-Setup.exe` from the [releases](https://github.com/Keidisos/WacUI/releases) and run it. It installs for your account only, with no administrator rights, in `%LOCALAPPDATA%\Programs\WacUI`. It adds WacUI to the Start menu and, if you tick the box, starts it when you sign in. The setup is not code-signed, so SmartScreen may warn the first time: choose **More info › Run anyway**.

Installing over a running WacUI closes it first, and so does uninstalling (Settings › Apps › Installed apps › WacUI); both put the Windows taskbar back. The uninstaller asks whether to delete your settings in `%LOCALAPPDATA%\WacUI` (Dock, menu bar layout, logs); keep them if you plan to reinstall.

## Features
- **Top bar**: WacUI menu (about, settings, restart or quit WacUI), power menu (sleep, restart, shut down, lock, sign out), active application name, icons of the apps running in the background (notification area), a control center (Wi-Fi/Ethernet with options to disconnect or forget a network, Bluetooth with the paired devices, do not disturb, the brightness of each display, sound and output, now playing), battery, clock with a calendar popup, notification center (the Windows notifications grouped by app, with a dot for new ones).
- **Dock**: pinned apps (imported from the taskbar), running apps with indicators, live window previews on hover, badges (notifications, progress, overlay icons), stacks (Downloads, and the Recycle Bin as a stack), Launchpad with every Start menu app (including Store apps), Recycle Bin, hover magnification.
- Glass look: the Windows 11 Acrylic material blurs what is behind the top bar, its menus, the Dock and the Launchpad, with a light rim. It follows the light/dark theme and the "Transparency effects" setting, and falls back to near-opaque surfaces when that setting is off.
- Light/dark theme and accent colour, per-monitor DPI, a menu bar and a Dock on every monitor.

## Requirements
- Windows 11 (22H2 or later)
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) to build
- [Inno Setup 6](https://jrsoftware.org/isinfo.php) to build the installer

## Repository layout
```
src/WacUI.App/          WPF app (WacUI.exe): windows, views, view models, hosting
src/WacUI.Core/         services, models and interfaces (no UI)
src/WacUI.Interop/      Win32 / DWM / AppBar / Shell interop (CsWin32)
tests/WacUI.Core.Tests/ xUnit tests
installer/WacUI.iss     Inno Setup script (WacUI-Setup.exe)
tools/                  dev scripts (run, stop, screenshot, taskbar restore, perf, installer, icon)
docs/                   roadmap and setup guide
```

## Development
```powershell
dotnet build -c Debug                                                      # build
dotnet test                                                                # unit tests
powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1                 # build, stop the previous instance, start WacUI in the background
powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -Stop           # stop WacUI (clean exit, taskbar restored)
powershell -ExecutionPolicy Bypass -File tools/screenshot.ps1 [path]       # full-screen PNG, default .\artifacts\screen.png
powershell -ExecutionPolicy Bypass -File tools/perf.ps1 [-Seconds 30]      # CPU, memory, handles and GDI/USER objects of WacUI (average and peak)
powershell -ExecutionPolicy Bypass -File tools/send-test-notification.ps1 -Count 3   # test notifications for the notification center
powershell -ExecutionPolicy Bypass -File tools/send-test-progress.ps1               # a window with a taskbar progress bar and overlay icon (Dock badges)
powershell -ExecutionPolicy Bypass -File tools/build-installer.ps1 [-Version 1.0.0] # publish one self-contained WacUI.exe, then publish\WacUI-Setup.exe
powershell -ExecutionPolicy Bypass -File tools/make-icon.ps1                       # redraw src/WacUI.App/Assets/WacUI.ico
```

Releases: pushing a tag `v1.2.3` runs `.github/workflows/release.yml`, which builds and tests WacUI, builds `WacUI-Setup.exe` with that version and publishes it as a GitHub release. Every pull request also builds the installer (artifact `WacUI-Setup`).

Logs are written to `%LOCALAPPDATA%\WacUI\logs` (one file per day, 7 days kept).

Pass `--dry-run-session` to log the lock / sleep / restart / shut down / sign out commands of the WacUI menu instead of executing them:
```powershell
powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -AppArgs '--dry-run-session'
```

Pass `--fake-providers` to simulate a battery, Wi-Fi networks, Bluetooth with paired devices, two displays with their own brightness and a media player (handy in a VM that has none). Sound and power mode stay real. Secured fake networks accept the password `wacui1234`:
```powershell
powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -AppArgs '--fake-providers'
```

### Undocumented Windows APIs
Two top-bar features rely on APIs Windows uses internally but does not document. Both are guarded: if a future Windows update breaks them, the feature degrades to a link to the Settings app.
- Power mode selector: `PowerGetEffectiveOverlayScheme` / `PowerSetActiveOverlayScheme` (powrprof.dll).
- Default audio output switching: the `IPolicyConfig` COM interface.

The notification area works the way alternative taskbars (RetroBar, ManagedShell) do: WacUI creates a hidden window of class `Shell_TrayWnd` above Explorer's, so the icons apps register with `Shell_NotifyIcon` reach WacUI first. Every message is passed on to Explorer, which keeps all its icons: if WacUI stops or crashes, nothing needs restoring. Turn it off with `TopBar.NotificationArea`.

## Settings
Open **Settings…** from the WacUI menu (the W logo): every option below is there, applied as soon as it changes. The settings window can also start WacUI with Windows, restart or quit it, and open the logs. Everything is stored in `%LOCALAPPDATA%\WacUI\settings.json`, created on first launch, which can also be edited by hand (read at start-up):
```json
{
  "Clock": {
    "Use24Hour": true,       // 15:01 instead of 3:01 PM
    "ShowSeconds": false,
    "ShowWeekday": true,     // "mar."
    "ShowDate": true,        // "15 déc."
    "CustomFormat": null     // .NET format string overriding the options above, e.g. "dddd d MMMM HH:mm"
  },
  "TopBar": {
    "AutoHide": true,        // overlap mode (see below); false reserves the bar's space
    "AllMonitors": true,     // a menu bar on every monitor; false: primary monitor only
    "NotificationArea": true // icons of background apps behind a chevron
  },
  "Dock": {
    "IconSize": 40,          // DIP, 24 to 96
    "Magnification": true,   // grow icons under the pointer
    "MagnifiedSize": 64,     // DIP, size of the icon under the pointer
    "AutoHide": true,        // overlap mode (see below); false reserves the Dock's space
    "AllMonitors": true,     // a Dock on every monitor; false: primary monitor only
    "WindowPreviews": true,  // live window previews while the pointer rests on a running app
    "Badges": true           // notification count, taskbar progress and overlay icons on app icons
  },
  "Taskbar": {
    "HideWindowsTaskbar": true  // hide the Windows taskbar while WacUI runs
  },
  "Appearance": {
    "BlurIntensity": 100,    // 0 to 100: how much of the Windows blur covers the desktop (lower shows it sharper)
    "TintOpacity": 0         // 0 to 100: moves the glass toward an opaque fill in the theme's colours
  }
}
```

While WacUI runs, the Windows taskbar is hidden: its "automatically hide" setting is turned on (your original setting is saved first in `HKCU\Software\WacUI`) and its windows are hidden on every monitor. Everything is put back when WacUI exits, crashes or the session ends, and the taskbar is hidden again if Explorer restarts. `WacUI.exe --restore-taskbar` stops WacUI and restores the taskbar (the installer uses it).

The **Launchpad** button, on the left of the Dock, opens a panel above the Dock, like the Windows 11 Start menu, with every Start menu app, Store apps included. Type to search (accents are ignored), press Enter to open the first result, and press Esc or click anywhere else to close it. Right-click an app for the Start menu's actions: Open, Keep in Dock / Remove from Dock, Run as administrator, Open file location and Uninstall (a Store app is removed after a confirmation; a classic program opens Settings › Installed apps), each only where it applies. The app list and icons are prepared by a short-lived helper process (`WacUI.exe --catalog`) and cached in `%LOCALAPPDATA%\WacUI\cache\launchpad`: the panel opens at once from the cache, which is refreshed in the background. Extracting Store app icons loads a large part of the Windows XAML stack, which would otherwise stay in WacUI's memory.

The **chevron** on the right of the top bar lists the icons of the apps running in the background, like the arrow of the Windows taskbar. Click, double-click and right-click work as on the taskbar.

The menu bar has three zones: left, centre (centred on the screen) and right. Drag any item (press, then move) to reorder it or move it to another zone; a plain click still opens its menu. Drag an icon out of the chevron list into the bar to pin it there, and drag it down out of the bar to send it back to the list. The layout is saved in `%LOCALAPPDATA%\WacUI\topbar.json`; Settings › Menu bar › "Rétablir" restores the default one. Drag an item down out of the bar to hide it (all but the WacUI menu); Settings › Menu bar lists the items and shows them again. By default the control center replaces the separate Wi-Fi, Bluetooth and sound icons. Right-click empty space of the bar to open Task Manager.

Overlap mode (the default): each bar stays on screen while no window overlaps it, slides away when one does (a maximised window, or one dragged over it), and comes back while the pointer rests on its screen edge: the top edge for the menu bar, the bottom edge under the Dock. The two bars work independently.

The Dock content lives in `%LOCALAPPDATA%\WacUI\dock.json`. It is filled once from the apps pinned to the Windows taskbar, then managed from the Dock: drag icons to reorder them, drag one off the Dock to remove it, drop an `.exe` or `.lnk` on it to add one, or use the right-click menu. Running apps can be dragged into place too, which keeps them in the Dock. When Windows' "End task" setting is on (Settings › System › Advanced), a running app's menu also offers "Fin de tâche", which ends its processes at once, as on the taskbar; it is never offered for WacUI or the Windows shell.

**Stacks** sit between the separator and the Recycle Bin: folders kept in the Dock, Downloads by default (the `Stacks` list of `dock.json`). A stack shows its newest items piled up, or the folder's icon. Click it to see its contents above the Dock: a fan of up to ten items, a grid or a list ("Automatic" picks the fan for ten items or fewer); in the grid and the list, a folder opens in place, with a back button. Click an item to open it, or drag it out to copy or move it as from File Explorer. Ctrl+click, Shift+click and Ctrl+A select several items; right-click an item for the selection's menu: Open, Open with, Show in File Explorer, Copy, Cut, Rename (in place), Delete (to the Recycle Bin), Properties, and "More options", File Explorer's own menu with the entries other apps add. Enter, F2 and Delete work too. Right-click the stack to sort it (date added, date modified, name, kind), show it as a stack or a folder, choose its view, open it in File Explorer or remove it. Drop a folder on the Dock to add a stack; drop files on a stack to move them into its folder (copied from another drive; Ctrl copies, Shift moves). When a file arrives in the folder (a finished download), the stack bounces.


The **Recycle Bin** opens the same way: its deleted items, newest first. A click selects them; their menu restores them, deletes them for good or shows their properties (Delete deletes for good, and dragging one into a folder restores it there). Its header empties the bin or opens it in File Explorer; right-clicking the bin sets its sort, its look (its own icon, or its newest items piled up) and its view (the `Trash` entry of `dock.json`).
Rest the pointer on a running app to see live previews of its windows above its icon (DWM thumbnails, the ones the taskbar uses; minimised windows show their last picture). Click a preview to bring that window forward, or its × to close it. Settings › Dock › "Aperçu des fenêtres au survol" turns them off.

App icons carry **badges**: the number of the app's notifications waiting in the notification center (top right, read every 15 s and when the panel opens), the progress bar its taskbar button shows (downloads, copies; yellow when paused, red on error) and its overlay icon (bottom right). Windows only tells the taskbar about progress and overlay icons, through an undocumented channel: an app's ITaskbarList3 sends them to the window named by the `TaskbandHWND` property of the first `Shell_TrayWnd`. WacUI's notification-area window names one of WacUI's own, which reads them and passes every call on to Explorer's taskbar; Explorer's windows are never changed, and when WacUI stops the apps simply reach Explorer again. Progress badges therefore need the notification area (TopBar.NotificationArea). Badges apply to every app in the Dock, pinned or only running. When a new notification arrives, its app's icon bounces and a hidden Dock shows itself for the bounce (not in Do Not Disturb); WacUI notices the toast at once, when the shell's "new notification" window is uncloaked (`EVENT_OBJECT_UNCLOAKED`), rather than at the next 15 s read. Progress never reveals the Dock. Settings › Dock › "Pastilles sur les icônes" turns badges off.

Debug builds accept `--simulate-crash=ui` or `--simulate-crash=thread` to check that the crash handlers log the error and restore the taskbar:
```powershell
powershell -ExecutionPolicy Bypass -File tools/run-dev.ps1 -AppArgs '--simulate-crash=ui'
```

## Emergency: taskbar missing or WacUI frozen
1. `Ctrl+Shift+Esc` → Task Manager → **Run new task**
2. Installed WacUI: `%LOCALAPPDATA%\Programs\WacUI\WacUI.exe --restore-taskbar`. From the repository: `powershell -ExecutionPolicy Bypass -File C:\dev\WacUI\tools\restore-taskbar.ps1`
3. Last resort: add `-RestartExplorer` to the script command above.

`restore-taskbar.ps1` does not depend on any WacUI code: it kills WacUI, shows the taskbar on every monitor and puts back the auto-hide setting WacUI saved in `HKCU\Software\WacUI` before changing it.

## Safety rules
- The Windows taskbar is restored on normal exit, on unhandled exceptions (UI and background threads) and when the Windows session ends.
- WacUI writes to the registry only under `HKCU\Software\WacUI` and, if you enable it, the `Run` key for auto-start.
- No administrator rights, and `explorer.exe` is never replaced.

## License
Not decided yet.
