<p align="center"><img src="packaging/vintner.svg" width="96" alt=""></p>

<h1 align="center">Vintner</h1>

<p align="center">A game manager for Linux and Windows, with visual novels in mind</p>

<p align="center"><a href="README.md">简体中文</a></p>

Vintner keeps your games in one library, starts them with the right settings and records how long you play. On Linux, Windows games run with Proton or Wine; Vintner downloads the builds and looks after prefixes, fonts and locales.

> This is a 0.x test version. Linux is the main platform. The Windows version passes the automated tests but has seen little real use; reports are welcome.

## Features

- **Library**: add single games, scan folders, or install from setup programs, archives and disc images; collections, tags and search
- **Steam**: import installed Steam games and the non-Steam games you added there
- **Game information**: covers, descriptions and tags from VNDB, Bangumi, Steam and SteamGridDB, all of it editable
- **Windows games** (Linux): download and update GE-Proton, Proton-CachyOS and Wine; a prefix of its own for each game, or a shared one
- **Visual novels** (Linux): Japanese locale, replacements for Chinese and Japanese fonts, and templates for common dependencies
- **Play time**: recorded automatically, with charts and a calendar, and can be corrected by hand
- **Save backups**: finds save files, backs them up after playing and restores them
- **Troubleshooting**: keeps the log of every launch and points out common causes of crashes

Vintner does not change files in game folders, ships no games, fonts or third-party keys, and collects no data.

## Install

Download from the [releases page](https://github.com/Guang233/Vintner/releases):

| System | File |
|---|---|
| Linux | `Vintner-x86_64.AppImage`; make it executable and run it |
| Windows 10 1809 or later | `…-setup.exe` to install, or `…-portable.zip` to run from a folder |

Only 64-bit x86 processors are supported. The Windows files are not signed, so SmartScreen may warn at the first start; choose "More info" to go on.

## Build from source

Needs the .NET 11 SDK.

```bash
git clone https://github.com/Guang233/Vintner.git
cd Vintner
dotnet run --project src/Vintner
dotnet test --solution Vintner.slnx
```

Design documents are in [docs](docs/README.md) (Chinese), packaging is described in [packaging](packaging/README.md) (Chinese).

## Report a problem

Open an [issue](https://github.com/Guang233/Vintner/issues) and attach the diagnostics exported from Settings → Logs and diagnostics. If a game only fails with one Proton build, try another build first.

## License

[GPL-3.0-or-later](LICENSE). The licenses of third-party components are in `THIRD-PARTY-NOTICES.txt` in the downloads.
