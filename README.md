<p align="center"><img src="packaging/vintner.svg" width="112" alt="Vintner icon"></p>

<h1 align="center">Vintner</h1>

<p align="center">A modern game manager for Linux and Windows, with built-in support for visual novels.</p>

<p align="center">
  <a href="https://github.com/Guang233/Vintner/actions/workflows/ci.yml"><img src="https://github.com/Guang233/Vintner/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0--or--later-8E2C48" alt="License: GPL-3.0-or-later"></a>
  <img src="https://img.shields.io/badge/platform-Linux%20and%20Windows-8E2C48" alt="Platforms: Linux and Windows">
</p>

<p align="center"><b>English</b> &nbsp; <a href="docs/README.zh-CN.md">简体中文</a></p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset=".github/screenshots/library-light.webp">
    <img src=".github/screenshots/library-dark.webp" alt="The Vintner library, showing a grid of game covers">
  </picture>
</p>

Vintner keeps your games in one library, starts them with the right settings and records how long you play. On Linux it runs Windows games with Proton or Wine, and takes care of the builds, prefixes, fonts and locales they need.

> [!NOTE]
> Vintner is in early development (0.x), and the packages are test releases. Linux is the main platform. The Windows version passes the automated tests but has seen little real use.

## Contents

- [Why Vintner](#why-vintner)
- [Features](#features)
- [Screenshots](#screenshots)
- [Installation](#installation)
- [Getting started](#getting-started)
- [When a game does not start](#when-a-game-does-not-start)
- [FAQ](#faq)
- [Project status](#project-status)
- [Building from source](#building-from-source)
- [Contributing](#contributing)
- [Credits](#credits)
- [License](#license)

## Why Vintner

**It helps when a game does not start.** Most launchers leave you with a window that closes and nothing else. Vintner keeps the log of every launch, reads it for you and says in plain words what went wrong. Where it knows a fix, there is a button for it.

**Nothing happens behind your back.** Vintner picks a locale, fonts and a launch command that should work, and shows you what it picked. You can change every one of these, or switch the automatic handling off for a game. Files in the game's folder are not touched.

**Visual novels are well supported.** Japanese locales, missing fonts, old video codecs and titles that only VNDB or Bangumi know are everyday cases here.

**One place for everything.** Steam games, games from a disc image and native Linux games share one library, with play time and save backups for all of them.

## Features

### Library

- Add single games, scan whole folders, or import from Steam, including the non-Steam games you added there
- Install from setup programs, archives (`zip`, `7z`, `rar`, also in several parts) and disc images (`iso`, `mdf`/`mds`, `bin`/`cue`, `img`)
- Organize with collections, tags, favorites and search
- Get covers, descriptions and tags from VNDB, Bangumi, Steam and SteamGridDB, and edit all of it
- Point Vintner to a game folder that was moved or renamed, without adding the game again
- Export the library and import it on another computer, with new folders for the games

### Windows games on Linux

- Download and update Proton and Wine builds from many sources: GE-Proton, Proton-CachyOS, DW-Proton, Proton-EM, Kron4ek's Wine builds and more. Builds that are already installed work too
- Give each game its own prefix, or share one between games
- Manage DXVK, VKD3D-Proton and DXVK-NVAPI in Wine prefixes
- Install dependencies with winetricks and edit DLL overrides
- Enlarge old low-resolution games to a sharp full-screen picture with a single choice
- Switch on gamescope, MangoHud and Proton options without memorizing them, find them by what they do, or write the launch line yourself, with `%command%` as in Steam

### Visual novels

- Run games in a Japanese or Chinese locale
- Replace missing Chinese and Japanese fonts with ones you have
- Apply a template that sets up locale, fonts and dependencies in one step; save, export and share your own

### Play time

- Recorded automatically while a game runs, also with Vintner in the tray
- Charts by game, tag and time of day, a calendar and streaks
- Sessions can be corrected or added by hand

### Saves

- Finds save files and saves kept in the registry
- Backs them up after playing and restores any earlier backup

### Interface

- Light and dark themes, with accent colors
- English, Simplified Chinese and Japanese

## Screenshots

| Game page | Statistics |
|---|---|
| ![A game page with artwork, description and recent sessions](.github/screenshots/game.webp) | ![Charts of play time by month, game and hour](.github/screenshots/stats.webp) |
| **Runtime settings** | **Launch diagnosis** |
| ![Prefix, runner, template and launch options of a game](.github/screenshots/runtime.webp) | ![A launch log with explained problems and buttons that fix them](.github/screenshots/logs.webp) |

## Installation

Download a package from the [releases page](https://github.com/Guang233/Vintner/releases), or [build from source](#building-from-source).

| System | Package |
|---|---|
| Any Linux distribution | `Vintner-x86_64.AppImage`: make it executable and run it |
| Debian 12, Ubuntu 22.04 or later | `vintner_<version>_amd64.deb`, from version 0.1.1: `sudo apt install ./vintner_<version>_amd64.deb` |
| Fedora | `vintner-<version>-1.x86_64.rpm`, from version 0.1.1: `sudo dnf install ./vintner-<version>-1.x86_64.rpm` |
| openSUSE Tumbleweed | The same `.rpm`: `sudo zypper install --allow-unsigned-rpm ./vintner-<version>-1.x86_64.rpm` |
| Windows 10 1809 or later | `vintner-<version>-win-x64-setup.exe` to install, or `vintner-<version>-win-x64-portable.zip` to run from a folder |

Vintner needs a 64-bit x86 processor. The packages include .NET, so nothing else has to be installed for Vintner itself.

Vintner tells you when a new version is out (this can be turned off under Settings → About). It does not install it by itself: install the new package over the old one; your data is kept.

The Windows files are not signed. SmartScreen may warn at the first start; choose "More info" to continue.

### Optional programs on Linux

| Program | Used for |
|---|---|
| Steam | Steam games and Steam's own Proton versions |
| umu-launcher | Running Proton outside Steam; downloaded by Vintner when missing |
| winetricks | Installing dependencies into Wine prefixes; downloaded by Vintner when missing |
| gamescope, MangoHud, GameMode | Scaling, performance overlay and performance settings |

## Getting started

1. **Add a game.** Choose "Add game" in the library and pick its program or folder, or open the Steam page to import from Steam.
2. **Get a runner** (Windows games on Linux). Download a Proton or Wine build on the Runtime page. GE-Proton is a good first choice.
3. **Play.** Vintner creates the prefix at the first launch and starts counting your play time.

## When a game does not start

Open the game's **Logs** tab. What Vintner found in the log is listed above it. Some examples:

| What Vintner notices | What it offers |
|---|---|
| A DLL is missing | Install the component that provides it |
| The game ran well before, with another runner | Go back to that runner |
| Wine crashed | Change the runner, or launch again with detailed logging |
| The game cannot handle the characters in its folder's path | Start it through an English path, without moving or renaming the folder |
| A video cannot be played | An explanation of which codecs are missing and where to get them |
| No usable Vulkan device | The driver packages to check |
| The game showed an error message, or wrote its own log | The message or the log, next to the launch log |

If nothing is found, you can go on yourself:

1. Try **another runner**. Many crashes happen only with one Proton or Wine build.
2. Use **Debug launch** to record a more detailed log.
3. Change the locale, dependencies, DLL overrides, environment variables or launch line under **Runtime** and **Launch settings**.

If you think Vintner itself is at fault, open an [issue](https://github.com/Guang233/Vintner/issues) and attach the diagnostics exported from Settings → Logs and diagnostics. Passwords and keys are masked, but look through the file before you share it.

## FAQ

**Does Vintner change my game files?**
No. It does not modify the files in a game's folder to make the game run. Settings live in Vintner's own data and in the prefix.

**Does it include games, fonts or API keys?**
No. Metadata from VNDB and Steam works without a key. You can add your own Bangumi token to find adult titles there, and your own SteamGridDB key for more artwork.

**Does it collect data?**
No. Vintner goes online for metadata, artwork, runners and other components, and your library stays on your computer.

**Where is my data?**

| System | Location |
|---|---|
| Linux | `~/.local/share/vintner` for the library, runners and prefixes, `~/.config/vintner` for settings (the XDG variables are respected) |
| Windows | `%LOCALAPPDATA%\Vintner`, or `UserData` beside the program in the portable version |

**Do I need Steam?**
No. Vintner runs Proton through umu-launcher. Only games that belong to Steam need Steam.

## Project status

Vintner is usable day to day on Linux, but still changing. Not available yet:

- Installing updates of Vintner itself automatically
- Installing from several discs
- 32-bit prefixes (32-bit games run in the usual 64-bit ones)
- Processors other than 64-bit x86

## Building from source

You need the [.NET 11 SDK](https://dotnet.microsoft.com/download).

```bash
git clone https://github.com/Guang233/Vintner.git
cd Vintner
dotnet run --project src/Vintner
```

[packaging/README.md](packaging/README.md) describes how the AppImage, the AUR package and the Windows installer are made.

## Contributing

Bug reports, fixes and translations are welcome. [CONTRIBUTING.md](CONTRIBUTING.md) explains how the code is organized and what a change needs. For larger features, please open an issue first.

## Credits

Vintner is built with [.NET](https://github.com/dotnet/runtime) and [Avalonia](https://github.com/AvaloniaUI/Avalonia), and relies on the work of [Wine](https://www.winehq.org), [Proton](https://github.com/ValveSoftware/Proton), [GE-Proton](https://github.com/GloriousEggroll/proton-ge-custom), [Proton-CachyOS](https://github.com/CachyOS/proton-cachyos), [Kron4ek's Wine builds](https://github.com/Kron4ek/Wine-Builds), [umu-launcher](https://github.com/Open-Wine-Components/umu-launcher) and [winetricks](https://github.com/Winetricks/winetricks). Metadata comes from [VNDB](https://vndb.org), [Bangumi](https://bgm.tv), [Steam](https://store.steampowered.com) and [SteamGridDB](https://www.steamgriddb.com), and the addresses of Steam logos from [steamcmd.net](https://www.steamcmd.net).

The screenshots show a demonstration library with invented play times. The artwork belongs to the makers of the games: Battle for Wesnoth, Endless Sky, Mindustry, OpenTTD, Warzone 2100, Naev, Zero-K, Narcissu 1st & 2nd, Hedgewars and Shattered Pixel Dungeon.

Vintner is not affiliated with Valve, WineHQ or any of the projects and services named here.

## License

Vintner is free software under the [GNU General Public License v3.0 or later](LICENSE). The packages list the licenses of third-party components in `THIRD-PARTY-NOTICES.txt`.
