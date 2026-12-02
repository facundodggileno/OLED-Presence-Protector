<p align="center"><img src="assets/icon.png" width="128" alt="OLED Presence Protector icon"></p>

# OLED Presence Protector

A lightweight, unofficial Windows companion for Tobii Aware that helps reduce OLED burn-in risk by turning its dimming overlay into a fully black screen when you step away.

**Version 1.5 — first public source release**

## What it does

- Uses the presence detection already provided by an installed, compatible Tobii Aware application.
- Draws its own opaque RGB (0, 0, 0) overlay over the screen that Tobii dims; removes it when Tobii hides its dimming window.
- Runs as a console-free Windows application with a notification-area icon and automatic startup at sign-in.
- Automatically waits for Tobii and rediscovers its overlay after restarts.
- Offers a single toggle to enable or disable protection and a single toggle to request 0% or 100% brightness on the laptop's internal display.
- Stores the protection toggle locally and logs diagnostic messages without displaying brightness-change alerts.

No additional camera, eye-tracking hardware, Tobii SDK, DLL injection, or modifications to Tobii's binaries are required.

## Requirements and compatibility

- Windows 11, Windows PowerShell 5.1, and the built-in .NET Framework C# compiler.
- A legitimately installed, working Tobii Aware / EyeX Interaction stack with the **Dim Screen** presence feature enabled.
- The display that should be protected must already be dimmed by Tobii. Some laptops require their integrated screen to remain logically active in Extend mode.
- Administrator permissions for installation or removal, using the same Windows account that will run the application. The resident application runs with limited privileges.

Development hardware: Lenovo Legion Pro 7i Gen 8 (16IRX8H), with an external ASUS ROG Strix OLED. The original overlay proof of concept was confirmed working on this setup; other devices and driver versions are not yet independently verified. The public packaging changes have not been tested on Windows.

## Installation

1. Download or clone this repository. Review `Install.ps1` and the C# source before executing it.
2. Open **Windows PowerShell as Administrator** in the extracted repository directory.
3. Run:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Install.ps1
```

The installer compiles a local Windows executable (no prebuilt binary or download is needed), installs the icon, registers a sign-in task, and starts the protector. On success you may close PowerShell. The installer and menu currently include Spanish labels.

For an update from an earlier Tobii OLED Protector version, run the same installer. Legacy internal folder, executable and task names are intentionally retained to replace the previous installation rather than start a second instance.

## Usage

Enable Tobii Aware's Dim Screen feature and set its presence timeout to your preferred value. Right-click the OLED Presence Protector notification-area icon to enable/disable protection, change internal display brightness, or exit until the next sign-in. Double-click the icon or press **Ctrl + Alt + F12** to toggle protection. If the screen remains black unexpectedly, use that keyboard shortcut or close the protector from Task Manager.

## Uninstallation

From an elevated Windows PowerShell in the repository directory:

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Uninstall.ps1
```

Alternatively, run `Install.ps1 -Uninstall` with the same permissions. The installer removes its task, executable, icon, state and shortcut. It does not uninstall or change Tobii; the diagnostic log and installer copy are retained.

## How it works

The C# application enumerates top-level windows through standard Win32 APIs and identifies a unique full-monitor layered WPF window owned by `Tobii.EyeX.Interaction`. It uses window visibility as a signal and creates its own non-activating black window. If no unique target is found, it hides its overlay and waits. It does not read Tobii process memory, camera frames, gaze coordinates or biometric data.

### Limitations

- The monitor stays logically active; this is not a physical standby/power-off command and does not guarantee panel maintenance cycles or prevent burn-in.
- The overlay may not cover exclusive fullscreen applications or other higher-priority system surfaces.
- The detection heuristic depends on Tobii's window implementation and may stop working after a driver update.
- The internal brightness toggle uses WMI and depends on the display driver; requested 0% may be physically brighter than zero. Nonzero WMI return codes are logged rather than shown as alerts.
- Local diagnostic logs in `%LOCALAPPDATA%\TobiiOLEDProtector\status.log` can contain timestamps of presence-related state changes. No telemetry is sent by this utility. Review/redact logs before sharing.

## Source layout

- `src/OLEDPresenceProtector.cs` — readable resident application source (also embedded in the self-contained installer).
- `assets/icon.png` and `assets/icon.ico` — application artwork.
- `Install.ps1` / `Uninstall.ps1` — installation and removal.
- `CHANGELOG.md` — version history.

## License and disclaimer

MIT — see [LICENSE](LICENSE).

OLED Presence Protector is an independent, unofficial project. It is not affiliated with, endorsed by, or sponsored by Tobii AB, Lenovo, or ASUS. Tobii and other product names are used solely to identify compatible products; trademarks belong to their respective owners.

This project uses standard Windows APIs to observe window visibility and display an independent overlay. It does not modify, redistribute, decompile or inject code into Tobii software. A compatible, legitimately installed version of Tobii Aware is required. Users remain responsible for complying with applicable third-party terms.
