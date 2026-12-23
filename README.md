<p align="center"><img src="packaging/vintner.svg" width="112" alt="Vintner icon"></p>

<h1 align="center">Vintner</h1>

<p align="center">A modern game manager for Linux and Windows, with visual novels in mind.</p>

<p align="center">
  <a href="https://github.com/Guang233/Vintner/actions/workflows/ci.yml"><img src="https://github.com/Guang233/Vintner/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI status"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0--or--later-8E2C48" alt="License: GPL-3.0-or-later"></a>
  <img src="https://img.shields.io/badge/platform-Linux%20and%20Windows-8E2C48" alt="Platforms: Linux and Windows">
</p>

<p align="center"><b>English</b> &nbsp; <a href="README.zh-CN.md">简体中文</a></p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset=".github/screenshots/library-light.webp">
    <img src=".github/screenshots/library-dark.webp" alt="The Vintner library, showing a grid of game covers">
  </picture>
</p>

Vintner keeps your games in one library, starts them with the right settings and records how long you play. On Linux it runs Windows games with Proton or Wine, and takes care of the builds, prefixes, fonts and locales they need.

When a game does not start, Vintner helps you find out why. It keeps the log of every launch, explains the common causes and offers a fix where it knows one. Every setting it chose for you can be seen and changed.

> [!NOTE]
> Vintner is in early development (0.x) and has no stable release yet. Linux is the main platform. The Windows version passes the automated tests but has seen little real use.

## Contents

- [Features](#features)
- [Screenshots](#screenshots)
- [Installation](#installation)
- [Getting started](#getting-started)
- [When a game does not start](#when-a-game-does-not-start)
- [FAQ](#faq)
- [Building from source](#building-from-source)
- [Contributing](#contributing)
- [Credits](#credits)
- [License](#license)

## Features

### Library

- Add single games, scan whole folders, or install from setup programs, archives and disc images
- Import installed Steam games and the non-Steam games you added to Steam
- Organize with collections, tags, favorites and search
- Get covers, descriptions and tags from VNDB, Bangumi, Steam and SteamGridDB, and edit all of it

### Windows games on Linux

- Download and update GE-Proton, Proton-CachyOS and Wine builds, or use those already installed
- Give each game its own prefix, or share one between games
- Install dependencies, adjust DLL overrides, and use gamescope and MangoHud without memorizing their options
- Write launch options the way Steam does, with `%command%`

### Visual novels

- Run games in a Japanese locale
- Replace missing Chinese and Japanese fonts
- Save a working setup as a template and apply it to other games

### Play time and saves

- Play time is recorded automatically, shown in charts and a calendar, and can be corrected by hand
- Save files and registry saves are found, backed up after playing and restored when you need them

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

Packages will appear on the [releases page](https://github.com/Guang233/Vintner/releases) with the first release. Until then, [build from source](#building-from-source).

| System | Package |
|---|---|
| Linux | `Vintner-x86_64.AppImage`: make it executable and run it |
| Windows 10 1809 or later | `vintner-<version>-win-x64-setup.exe` to install, or `vintner-<version>-win-x64-portable.zip` to run from a folder |

Vintner needs a 64-bit x86 processor. The packages include .NET, so nothing else has to be installed for Vintner itself.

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

1. Open the game's **Logs** tab. Known problems are listed above the log, many with a button that fixes them.
2. Try **another runner**. Many crashes happen only with one Proton or Wine build. If the game ran well before, Vintner says with which one.
3. Use **Debug launch** to record a more detailed log.
4. Change what you need under **Runtime** and **Launch settings**: locale, dependencies, DLL overrides, environment variables and the launch line.

If you think Vintner itself is at fault, open an [issue](https://github.com/Guang233/Vintner/issues) and attach the diagnostics exported from Settings → Logs and diagnostics. Look through the file before you share it.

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

Vintner is built with [.NET](https://github.com/dotnet/runtime) and [Avalonia](https://github.com/AvaloniaUI/Avalonia), and relies on the work of [Wine](https://www.winehq.org), [Proton](https://github.com/ValveSoftware/Proton), [GE-Proton](https://github.com/GloriousEggroll/proton-ge-custom), [Proton-CachyOS](https://github.com/CachyOS/proton-cachyos), [Kron4ek's Wine builds](https://github.com/Kron4ek/Wine-Builds), [umu-launcher](https://github.com/Open-Wine-Components/umu-launcher) and [winetricks](https://github.com/Winetricks/winetricks). Metadata comes from [VNDB](https://vndb.org), [Bangumi](https://bgm.tv), [Steam](https://store.steampowered.com) and [SteamGridDB](https://www.steamgriddb.com).

The screenshots show a demonstration library with invented play times. The artwork belongs to the makers of the games: Battle for Wesnoth, Endless Sky, Mindustry, OpenTTD, Warzone 2100, Naev, Zero-K, Narcissu 1st & 2nd, Hedgewars and Shattered Pixel Dungeon.

Vintner is not affiliated with Valve, WineHQ or any of the projects and services named here.

## License

Vintner is free software under the [GNU General Public License v3.0 or later](LICENSE). The packages list the licenses of third-party components in `THIRD-PARTY-NOTICES.txt`.
