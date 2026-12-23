<p align="center"><img src="packaging/vintner.svg" width="112" alt="Vintner 图标"></p>

<h1 align="center">Vintner</h1>

<p align="center">Linux 和 Windows 上的现代游戏管理器，尤其照顾视觉小说。</p>

<p align="center">
  <a href="https://github.com/Guang233/Vintner/actions/workflows/ci.yml"><img src="https://github.com/Guang233/Vintner/actions/workflows/ci.yml/badge.svg?branch=main" alt="CI 状态"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/license-GPL--3.0--or--later-8E2C48" alt="许可证：GPL-3.0-or-later"></a>
  <img src="https://img.shields.io/badge/platform-Linux%20and%20Windows-8E2C48" alt="平台：Linux 和 Windows">
</p>

<p align="center"><a href="README.md">English</a> &nbsp; <b>简体中文</b></p>

<p align="center">
  <picture>
    <source media="(prefers-color-scheme: light)" srcset=".github/screenshots/library-light.webp">
    <img src=".github/screenshots/library-dark.webp" alt="Vintner 的游戏库，以网格显示游戏封面">
  </picture>
</p>

Vintner 把你的游戏放进同一个游戏库，用合适的设置启动它们，并记录游玩时长。在 Linux 上，它用 Proton 或 Wine 运行 Windows 游戏，并管理所需的版本、Prefix、字体和区域设置。

游戏无法启动时，Vintner 会帮你找出原因：它保存每次启动的日志，解释常见的问题，并在知道解决办法时提供一键修复。它替你选择的每一项设置，你都可以查看和修改。

> [!NOTE]
> Vintner 处于早期开发阶段（0.x），还没有稳定版本。Linux 是主要平台；Windows 版通过了自动测试，但实际使用还不多。

## 目录

- [功能](#功能)
- [截图](#截图)
- [安装](#安装)
- [开始使用](#开始使用)
- [游戏无法启动时](#游戏无法启动时)
- [常见问题](#常见问题)
- [从源码构建](#从源码构建)
- [参与贡献](#参与贡献)
- [致谢](#致谢)
- [许可证](#许可证)

## 功能

### 游戏库

- 添加单个游戏、扫描整个文件夹，或从安装程序、压缩包和光盘镜像安装
- 导入已安装的 Steam 游戏，以及你添加到 Steam 的非 Steam 游戏
- 用收藏、收藏夹、标签和搜索整理游戏
- 从 VNDB、Bangumi、Steam 和 SteamGridDB 获取封面、简介和标签，所有内容都可以修改

### 在 Linux 上运行 Windows 游戏

- 下载和更新 GE-Proton、Proton-CachyOS 与 Wine，也可以使用系统中已有的版本
- 每个游戏使用独立的 Prefix，或多个游戏共享一个
- 安装依赖、调整 DLL 覆盖，使用 gamescope 和 MangoHud 时不必记住参数
- 启动选项的写法与 Steam 相同，支持 `%command%`

### 视觉小说

- 以日文区域设置运行游戏
- 替换缺少的中日文字体
- 把可用的配置保存为模板，应用到其他游戏

### 时长与存档

- 自动记录游玩时长，提供图表和日历，可以手动更正
- 查找存档文件和注册表存档，游戏结束后备份，需要时恢复

### 界面

- 浅色与深色主题，可以选择主题色
- 英文、简体中文和日文

## 截图

| 游戏页面 | 统计 |
|---|---|
| ![游戏页面，包含图片、简介和最近的游玩记录](.github/screenshots/game.webp) | ![按月份、游戏和时段统计的游玩时长](.github/screenshots/stats.webp) |
| **运行环境** | **启动诊断** |
| ![游戏的 Prefix、运行器、模板和启动选项](.github/screenshots/runtime.webp) | ![启动日志，以及对问题的解释和修复按钮](.github/screenshots/logs.webp) |

## 安装

首个版本发布后，可以从[发布页面](https://github.com/Guang233/Vintner/releases)下载。在此之前请[从源码构建](#从源码构建)。

| 系统 | 文件 |
|---|---|
| Linux | `Vintner-x86_64.AppImage`，赋予执行权限后运行 |
| Windows 10 1809 及以上 | `vintner-<版本>-win-x64-setup.exe` 安装程序，或 `vintner-<版本>-win-x64-portable.zip` 便携版 |

仅支持 64 位 x86 处理器。安装包自带 .NET，Vintner 本身不需要另外安装其他组件。

Windows 版没有代码签名，首次运行时 SmartScreen 可能会提示，选择“更多信息”后可以继续。

### Linux 上的可选程序

| 程序 | 用途 |
|---|---|
| Steam | Steam 游戏，以及 Steam 自带的 Proton |
| umu-launcher | 在 Steam 之外运行 Proton；缺少时由 Vintner 下载 |
| winetricks | 为 Wine Prefix 安装依赖；缺少时由 Vintner 下载 |
| gamescope、MangoHud、GameMode | 画面缩放、性能监视和性能设置 |

## 开始使用

1. **添加游戏**：在游戏库中选择“添加游戏”，指定程序或文件夹；也可以在 Steam 页面导入。
2. **准备运行器**（在 Linux 上运行 Windows 游戏）：在“运行环境”页面下载 Proton 或 Wine，建议先试 GE-Proton。
3. **开始游戏**：Vintner 在首次启动时创建 Prefix，并开始记录时长。

## 游戏无法启动时

1. 打开游戏的**日志**标签页。已知的问题列在日志上方，其中许多可以一键修复。
2. **换一个运行器**。许多崩溃只出现在某个 Proton 或 Wine 版本上。如果游戏以前正常运行过，Vintner 会告诉你当时用的是哪个版本。
3. 使用**调试启动**，记录更详细的日志。
4. 在**运行环境**和**启动设置**中修改区域设置、依赖、DLL 覆盖、环境变量和启动命令。

如果你认为是 Vintner 自身的问题，请提交 [Issue](https://github.com/Guang233/Vintner/issues)，并附上在“设置 → 日志与诊断”中导出的诊断信息。分享之前请先看一遍文件内容。

## 常见问题

**Vintner 会修改游戏文件吗？**
不会。它不会为了让游戏运行而修改游戏目录里的文件，设置只保存在 Vintner 自己的数据和 Prefix 中。

**是否附带游戏、字体或 API 密钥？**
不附带。VNDB 和 Steam 不需要密钥。你可以填写自己的 Bangumi 令牌来查找成人作品，填写自己的 SteamGridDB 密钥来获取更多图片。

**会收集数据吗？**
不会。Vintner 联网是为了获取游戏信息、图片、运行器和其他组件，游戏库只保存在你的电脑上。

**数据保存在哪里？**

| 系统 | 位置 |
|---|---|
| Linux | 游戏库、运行器和 Prefix 在 `~/.local/share/vintner`，设置在 `~/.config/vintner`（遵循 XDG 环境变量） |
| Windows | `%LOCALAPPDATA%\Vintner`；便携版在程序旁边的 `UserData` 中 |

**必须安装 Steam 吗？**
不必。Vintner 通过 umu-launcher 运行 Proton，只有 Steam 游戏才需要 Steam。

## 从源码构建

需要 [.NET 11 SDK](https://dotnet.microsoft.com/download)。

```bash
git clone https://github.com/Guang233/Vintner.git
cd Vintner
dotnet run --project src/Vintner
```

AppImage、AUR 包和 Windows 安装程序的制作方法见 [packaging/README.md](packaging/README.md)（英文）。

## 参与贡献

欢迎反馈问题、提交修复和改进翻译。[CONTRIBUTING.md](CONTRIBUTING.md)（英文）介绍了代码结构和提交要求。较大的功能请先开 Issue 讨论。

## 致谢

Vintner 使用 [.NET](https://github.com/dotnet/runtime) 和 [Avalonia](https://github.com/AvaloniaUI/Avalonia) 开发，并依赖以下项目：[Wine](https://www.winehq.org)、[Proton](https://github.com/ValveSoftware/Proton)、[GE-Proton](https://github.com/GloriousEggroll/proton-ge-custom)、[Proton-CachyOS](https://github.com/CachyOS/proton-cachyos)、[Kron4ek 的 Wine 构建](https://github.com/Kron4ek/Wine-Builds)、[umu-launcher](https://github.com/Open-Wine-Components/umu-launcher) 和 [winetricks](https://github.com/Winetricks/winetricks)。游戏信息来自 [VNDB](https://vndb.org)、[Bangumi](https://bgm.tv)、[Steam](https://store.steampowered.com) 和 [SteamGridDB](https://www.steamgriddb.com)。

截图使用演示用的游戏库，其中的时长是虚构的。图片版权归各游戏的作者所有：Battle for Wesnoth、Endless Sky、Mindustry、OpenTTD、Warzone 2100、Naev、Zero-K、Narcissu 1st & 2nd、Hedgewars 和 Shattered Pixel Dungeon。

Vintner 与 Valve、WineHQ 以及上述项目和服务没有从属关系。

## 许可证

Vintner 是自由软件，采用 [GNU 通用公共许可证第 3 版或更新版本](LICENSE)。第三方组件的许可证见安装包中的 `THIRD-PARTY-NOTICES.txt`。
