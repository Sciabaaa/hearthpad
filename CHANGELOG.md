# Changelog

## 1.0.1

- Games installed with the Rockstar Games Launcher are found, even without a Start menu entry.
- They have a cover and a wide picture, downloaded once from Steam's image server.

## 1.0.0

First complete release: console mode, instant start, silenced Windows pop-ups and a start screen.
Same app as 0.21.0.

## 0.21.0

- Restart and shut down from Hearthpad no longer show the Windows "you are about to be signed out" message.
- Console mode also switches off Windows Update messages (restart warnings included), privacy and welcome pages after
  updates, the network discovery question, sticky keys prompts, "this app is preventing shutdown", the new-app alert,
  the compatibility assistant and the Edge first run. Security prompts are left alone.

## 0.20.0

- Console mode also switches off what Windows opens on its own: setup reminders, tips, the Game Bar on the Xbox button,
  AutoPlay, error dialogs and reopening programs after a restart.
- Quiet start: for 90 seconds after sign-in, windows opened by startup programs are minimized behind Hearthpad.
- New start screen with the Hearthpad mark, which fades into the app.
- build.ps1 switches console mode and instant start on again after building.

## 0.19.1

- Instant start (with Console mode): a small starter replaces the desktop at sign-in, shows Hearthpad's screen at once and
  loads Windows underneath. The app is precompiled to open faster.

## 0.19.0

- Console mode (Settings > System > Power): taskbar, desktop icons, wallpaper and notifications are hidden while Hearthpad
  is on screen, and come back when it is minimized, closed or crashes.
- Sign in automatically: no password at start and after sleep.
- Start with Windows: no delay, normal priority, no three-day limit.

## 0.18.0
- Pad as a mouse: the controller moves the pointer outside Hearthpad, with clicks, scrolling, arrow keys and
  the on-screen keyboard. Hold View to switch it on or off per program; View + D-pad sets the speed.
- Off by default in full-screen programs, the Xbox app, Battle.net, Ubisoft Connect and Minecraft Launcher.

## 0.17.0
- Console mode (experimental): when Hearthpad replaces the Windows desktop, games, apps and pages are started by the console
  shell script with normal rights, and "Go to Windows desktop" opens the desktop.

## 0.16.3
- Wi-Fi: "Add a network" never deletes a profile that was already saved under that name.
- Top bar: one network adapter that does not answer no longer hides the others.

## 0.16.2
- Home: richer colors (panel, background and glow take more of the selected item's color), and the three cards now have a colored
  pictogram and a shade of the selected item's color.

## 0.16.1
- New look for every section: a calm colored panel for the selected program, game or app, and a status strip at the bottom
  (space used, Safe Vault size, free space on C:, startup risk, repair steps, library by launcher or category, connections).
- The status strip now sits on the same line as the key hints, so it no longer takes room from the lists; Settings has no strip.
- Home: panel with three information cards beside it (Updates, Connections, Storage; click one to open it), then the Recent and
  Favorite apps shelves. "Your games" only appears while Recent is empty. Windows Update is asked once in the background when the Home is first shown.

## 0.15.0
- Top bar: separate pictograms for Ethernet, Wi-Fi and Bluetooth (only those that exist on the PC; dim when off), then controller and clock.
- Home: calm, muted panel color taken from the selected game or app (light text); Bluetooth now asks Windows for access before reading.

## 0.14.0
- Clean section now has five areas (LB / RB): Uninstall, Safe Vault, Temp files, Startup, System Repair.
- Safe Vault: restore or delete removed items, how long they are kept (7 / 14 / 30 / 90 days), expired items are
  deleted when the vault is opened. The vault is shared with CleanWin.
- Temp files: temporary files, caches, logs, crash dumps and the Recycle Bin, with the size of each kind.
- Startup: switch apps and (Expert mode) services on or off; nothing is deleted.
- System Repair: disk health, Windows Update health, recent errors, DISM, SFC, CHKDSK, Windows Update reset.

## 0.13.0
- Clean Uninstall (CleanWin step 1), opened with the Menu button: list of installed programs,
  uninstall with the app's own uninstaller, search for leftovers, remove only the ticked ones
  (they go to the Safe Vault). Guided / Expert mode as in CleanWin. Engine copied from CleanWin
  with its safety rules unchanged.

## 0.12.2
- New app icon (white controller with a flame, black and white).

## 0.12.1
- Settings lists now scroll up as well as down.

## 0.12.0
- Wi-Fi signal strength, flat background in Settings, error log, "Start with Windows",
  installer (Inno Setup), MIT license.

## 0.11.x
- On-screen keyboard, Wi-Fi join, Bluetooth pairing, PlayStation and generic pads,
  Settings > Maintenance. Wi-Fi network list fix (location hint).

## 0.10.x
- Hearthpad name and icon. Settings merged into one tab (System, Connections, Updates).

## 0.9.0 and earlier
- Audio, display and power settings; countdown before launch; Windows and driver updates;
  Connections; Home with shelves; launchers and categories.
