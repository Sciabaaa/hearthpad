# Hearthpad

A console-style layer on top of Windows 11 for PC gaming: all your games in one full-screen
library, fully usable with a controller. You keep every advantage of the PC.

![Home](docs/screenshots/home.png)

## Features
- **Home**: a large panel in the colors of the selected game or app (with the wide Steam picture when
  Steam has one on this PC) and shelves below: Recent, Your games, Favorite apps.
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
- **Controller first**: Xbox pads via XInput; PlayStation pads (built-in layout) and other pads as
  generic controllers. Keyboard and mouse work too.
- **3-second countdown** (cancellable) before any game or app starts.
- **Privacy**: no data is collected or sent. The only file it writes is its own settings
  (`%LOCALAPPDATA%\Hearthpad\preferences.json`) and a local error log (`log.txt`, max 512 KB).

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

## Install
Download `Hearthpad-Setup.exe` from the [Releases](../../releases) page and run it.
It installs to Program Files, adds a Start menu entry and, optionally, a desktop shortcut and
start-up with Windows. Windows asks for administrator rights each time Hearthpad starts
(needed for updates, drivers and network switches). Games and apps are always started with normal rights.

## Requirements
Windows 11 (64-bit). The installer and the stand-alone exe include .NET, nothing else to install.

## Build from source
Requires the .NET 10 SDK.

    dotnet publish src/ConsoleUI.App -c Release -o publish

One stand-alone `Hearthpad.exe` (default output `C:\Dev\ConsoleUI-Test`), built and started:

    powershell -ExecutionPolicy Bypass -File build.ps1

Add `-Setup` to also build `Hearthpad-Setup.exe` (needs Inno Setup: `winget install JRSoftware.InnoSetup`).
The source folders still use the former project name, ConsoleUI.

## Known limitations
- Cover art only for Steam games; others show an icon or their name.
- EA, Battle.net, Rockstar and Riot games appear only if they have a Start menu entry.
  Xbox games are found only in the default `XboxGames` folder.
- Launcher paths are verified on Steam and Ubisoft; Epic, GOG, EA and Battle.net need more testing.
- The generic controller layout and Switch Pro pads are untested. No pad battery for non-Xbox pads.
- Bluetooth: new devices can be paired, but already paired ones cannot be connected from here.
- Updates cannot be cancelled once started. Windows Update graphics drivers can be older than the
  ones from NVIDIA, AMD or Intel.
- Only the main display is handled in Settings. Audio output switching uses an undocumented
  Windows interface and may not work everywhere.
- There is no in-game overlay and no way to close or resume a running game.
- Categories are guessed from names and can be wrong; change them with Options.

## Uninstall
Use Windows "Installed apps" (the uninstaller also removes the start-up task).
Settings left in `%LOCALAPPDATA%\Hearthpad` can be deleted by hand.

## License
MIT, see [LICENSE](LICENSE).
