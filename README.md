# Dawn of War IV Mod Assistant

A small Windows app that installs the [BepInEx](https://github.com/BepInEx/BepInEx) mod loader into Dawn of War IV and lets you manage mods without touching the game folder by hand.

## Features

- **Finds the game automatically** by checking your Steam libraries. If it can't find it, you can browse to `DawnOfWar4.exe` yourself.
- **One-click BepInEx install.** You can also repair, reinstall or uninstall it, and choose whether to keep your mods when you uninstall.
- **Turn mods on or off** without uninstalling anything, so you can play the unmodded game when you want.
- **Add mods by drag and drop.** Drop a mod's `.zip` or `.dll` onto the window, or click *Add mod…*. Each mod can be enabled, disabled or deleted on its own.
- **Start the game** through Steam with the mods you have enabled.
- **Hide the BepInEx console** after the first start, and open the BepInEx log with one click.
- **Asks for admin rights only when needed**, for example when the game is installed somewhere Windows protects.

## Download and use

1. Download the latest zip from the [Releases](https://github.com/nogioski/DoW4-Mod-Assistant/releases) page.
2. Unzip the whole folder somewhere permanent, such as Documents or your Desktop. Don't run it from inside the zip.
3. Run `DoW4-Mod-Assistant.exe` and follow steps 1 → 3 in the window.

Nothing else needs to be installed: Windows 10/11 already includes .NET Framework 4.8.
If Windows SmartScreen shows "Windows protected your PC", click **More info → Run anyway**.

> **The first game launch after installing BepInEx takes a few minutes** while it sets itself up. The game may look frozen. This only happens once.

## Building from source

Requirements: the [.NET SDK](https://dotnet.microsoft.com/download) (6 or newer), on Windows.

```
dotnet publish Installer.csproj -c Release
```

The output is a single `DoW4-Mod-Assistant.exe` with the BepInEx pack built into it.

To ship a newer BepInEx version, replace `payload/BepInExPack.zip` with a newer BepInEx 6 IL2CPP build and rebuild.

## Credits and licences

- `payload/BepInExPack.zip` contains **BepInEx 6.0.0-be.793 (IL2CPP)**, made by the [BepInEx team](https://github.com/BepInEx/BepInEx) and licensed under the [LGPL-2.1](https://github.com/BepInEx/BepInEx/blob/master/LICENSE). It is included unchanged.
- Dawn of War IV is a trademark of its respective owners. This project is not affiliated with or endorsed by them.

## Disclaimer

Mods change the game client. Using them online may be against the game's EULA, so use them at your own risk.
