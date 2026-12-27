<p align="center">
  <img src="docs/banner.png" alt="Hearthpad. Your gaming PC, like a console. Everything from the controller." width="100%">
</p>

<p align="center">
  <a href="https://github.com/Sciabaaa/hearthpad/releases/latest"><img alt="Latest release" src="https://img.shields.io/github/v/release/Sciabaaa/hearthpad?style=flat-square"></a>
  <a href="LICENSE"><img alt="License: MIT" src="https://img.shields.io/github/license/Sciabaaa/hearthpad?style=flat-square"></a>
  <img alt="Windows 11" src="https://img.shields.io/badge/Windows-11-0078D4?style=flat-square">
  <img alt=".NET 10" src="https://img.shields.io/badge/.NET-10-512BD4?style=flat-square">
</p>

<p align="center">
  A console-style layer on top of Windows 11 for PC gaming.<br>
  All your games in one full-screen library, and you keep every advantage of the PC.
</p>

<p align="center">
  <a href="https://github.com/Sciabaaa/hearthpad/releases/latest"><b>⬇ Download Hearthpad-Setup.exe</b></a>
</p>

<p align="center">
  <a href="#console-mode">Console mode</a> ·
  <a href="#screenshots">Screenshots</a> ·
  <a href="#features">Features</a> ·
  <a href="#controls">Controls</a> ·
  <a href="#install">Install</a> ·
  <a href="#known-limitations">Limitations</a>
</p>

## Console mode

Turn the PC on and you are in Hearthpad. No desktop, no taskbar, no pop-ups.

<p align="center">
  <img src="docs/screenshots/start.png" alt="Hearthpad start screen" width="720">
</p>

All in **Settings > System > Power**, each one optional and reversible:

| Option | What it does |
|---|---|
| **Console mode** | Hides taskbar, desktop icons, wallpaper and notifications, and silences what Windows opens on its own. |
| **Instant start** (experimental) | Hearthpad's start screen comes before the Windows desktop. Needs Console mode. |
| **Sign in automatically** | No password at start and after sleep. Anyone with the PC gets into your account. |

Windows keeps running underneath, so Store apps and launchers work as usual. "Go to Windows desktop", closing Hearthpad
or switching the mode off brings everything back; a small second process does the same if Hearthpad crashes.

<details>
<summary><b>What gets silenced</b></summary>

- Setup reminders, tips, privacy and welcome pages, the network question
- Windows Update messages, **restart warnings included**
- Game Bar on the Xbox button, AutoPlay, sticky keys prompts, error dialogs
- Reopening programs after a restart, the new-app alert, the compatibility assistant, the Edge first run
- "This app is preventing shutdown": apps are closed, so **save your work first**
- For 90 seconds after sign-in, windows of startup programs are minimized behind Hearthpad

UAC, SmartScreen, firewall and antivirus prompts are **left on**.
</details>

<details>
<summary><b>If something goes wrong</b></summary>

If the desktop stays hidden, run `Hearthpad.exe --restore-desktop`. If sign-in stops on a black screen (Instant start),
press Ctrl+Shift+Esc, choose "Run new task" and run `"C:\Program Files\Hearthpad\Hearthpad.exe" --restore-desktop`
(use your own path if you did not use the installer).
</details>

## Screenshots
<table>
  <tr>
    <td colspan="2"><img src="docs/screenshots/home.png" alt="Home"><br><sub><b>Home</b>: continue where you left off, with updates, connections and free space at a glance.</sub></td>
  </tr>
  <tr>
    <td width="50%"><img src="docs/screenshots/apps.png" alt="Apps"><br><sub><b>Apps</b>: every program of the Start menu, in categories, with a library bar at the bottom.</sub></td>
    <td width="50%"><img src="docs/screenshots/settings.png" alt="Settings"><br><sub><b>Settings</b>: audio, display and power, all with the controller.</sub></td>
  </tr>
  <tr>
    <td><img src="docs/screenshots/clean.png" alt="Clean Uninstall"><br><sub><b>Clean Uninstall</b>: uninstall, then remove what is left behind; space used by your programs below.</sub></td>
    <td><img src="docs/screenshots/temp.png" alt="Temp files"><br><sub><b>Temp files</b>: see what you can free on drive C: before you clean.</sub></td>
  </tr>
  <tr>
    <td colspan="2"><img src="docs/screenshots/repair.png" alt="System Repair" width="50%"><br><sub><b>System Repair</b>: Windows' own health tools, one after the other.</sub></td>
  </tr>
</table>

## Features
- **Home**: a large panel in the colors of the selected game or app, three cards beside it (updates, connections,
  free space) and shelves below: Recent and Favorite apps. The top bar shows Ethernet, Wi-Fi, Bluetooth and
  controller status as small pictograms.
- **Games**: Steam, Epic Games, GOG, Ubisoft, Xbox, EA, Battle.net, Rockstar and Riot, in one place.
  Any other program can be added by hand.
- **Apps**: the programs of your Start menu, sorted in categories (Favorites, Internet, Media, Creative,
  Launchers, Tools, All apps).
- **Clean Uninstall** (Menu button): uninstall a program with its own uninstaller, then remove its leftovers
  (files, folders, registry) safely. Removed items are kept in a Safe Vault, not deleted. The same section
  also has Temp files cleaning, Startup items and System Repair (LB / RB to change area).
- **Settings**
  - *System*: audio (volume, mute, output), display (resolution and refresh rate, with a 15-second
    "Keep?" check), power (sleep, restart, shut down, power plan, start with Windows).
  - *Connections*: Ethernet, Wi-Fi and Bluetooth on/off, Wi-Fi join (saved, new and hidden networks,
    with an on-screen keyboard), Bluetooth pairing.
  - *Updates*: Windows and driver updates, install history, install with progress inside the app.
  - *Maintenance*: app updates (winget), graphics driver info, games found per launcher,
    controllers seen, error log.
- **Pad as a mouse**: when another program is in front (desktop, browser, launchers) the controller moves
  the pointer. It is off in full-screen programs and in the launchers that read the controller themselves.
- **Console mode**: the PC starts and behaves like a console ([details](#console-mode)).
- **Controller first**: Xbox pads via XInput; PlayStation pads (built-in layout) and other pads as
  generic controllers. Keyboard and mouse work too.
- **3-second countdown** (cancellable) before any game or app starts.
- **Privacy**: no data is collected or sent. For Rockstar games, the cover pictures are downloaded once from Steam's
  image server. Settings and a local error log (`log.txt`, max 512 KB)
  stay in `%LOCALAPPDATA%\Hearthpad`.

## Controls
| Action | Controller | Keyboard | Mouse |
|---|---|---|---|
| Move | D-pad / left stick | Arrows | |
| Switch tab | LB / RB | Tab, Page Up / Down | Click the tab |
| Open / confirm | A | Enter | Click |
| Options | X | O | Right click |
| Back / out of a list | B | Backspace | |
| Previous / next category or Settings section | LT / RT | Q / E | Click it |
| Rescan / refresh / check | Y | F5 | |

## Pad as a mouse
| Controller | Does |
|---|---|
| Left stick | Move the pointer (LT slower, RT faster) |
| Right stick, LB / RB | Scroll |
| A / X | Left / right click |
| B | Esc |
| D-pad | Arrow keys |
| Y | Windows on-screen keyboard |
| Hold View | On / off for the program in front (remembered) |
| View + D-pad up / down | Pointer speed, 5 levels |

It is off by default in the Xbox app, Battle.net, Ubisoft Connect and the Minecraft Launcher.
With PlayStation and other non-Xbox pads it is untested and may not work at all.

## Install
Download `Hearthpad-Setup.exe` from the [Releases](../../releases) page and run it.
It installs to Program Files, adds a Start menu entry and, optionally, a desktop shortcut and
start-up with Windows. Console mode is switched on from inside the app. Windows asks for administrator rights each time Hearthpad starts
(needed for updates, drivers and network switches). Games and apps are always started with normal rights.

## Requirements
Windows 11 (64-bit). The installer and the stand-alone exe include .NET, nothing else to install.

## Build from source
Requires the .NET 10 SDK.

    dotnet publish src/ConsoleUI.App -c Release -o publish

Instant start also needs `HearthpadStart.exe`, which only `build.ps1` compiles.

One stand-alone `Hearthpad.exe` (default output `C:\Dev\ConsoleUI-Test`), built and started:

    powershell -ExecutionPolicy Bypass -File build.ps1

Add `-Setup` to also build `Hearthpad-Setup.exe` (needs Inno Setup: `winget install JRSoftware.InnoSetup`).
The source folders still use the former project name, ConsoleUI.

## Known limitations
- Cover art only for Steam and Rockstar games; others show an icon or their name.
- EA, Battle.net and Riot games appear only if they have a Start menu entry.
  Xbox games are found only in the default `XboxGames` folder.
- Launcher paths are verified on Steam and Ubisoft; Epic, GOG, EA and Battle.net need more testing.
- The generic controller layout and Switch Pro pads are untested. No pad battery for non-Xbox pads.
- Bluetooth: new devices can be paired, but already paired ones cannot be connected from here.
- Updates cannot be cancelled once started. Windows Update graphics drivers can be older than the
  ones from NVIDIA, AMD or Intel.
- Only the main display is handled in Settings. Audio output switching uses an undocumented
  Windows interface and may not work everywhere.
- Rockstar Games Launcher: the pad pointer is not smooth there (a real mouse is). Hold View to switch it off.
- Steam's own desktop controller layout can move the pointer twice: turn it off in Steam if that happens.
- Instant start is experimental: it changes the shell of your user account.
- There is no in-game overlay and no way to close or resume a running game.
- Categories are guessed from names and can be wrong; change them with Options.

## Uninstall
Use Windows "Installed apps" (the uninstaller also switches console mode and instant start off
and removes the start-up task). If you run the stand-alone exe, switch Console mode off before deleting it.
Settings left in `%LOCALAPPDATA%\Hearthpad` can be deleted by hand.

## License
MIT, see [LICENSE](LICENSE).
