<p align="center"><img src="packaging/vintner.svg" width="96" alt=""></p>

<h1 align="center">Vintner</h1>

<p align="center">Linux 和 Windows 上的游戏管理器，尤其照顾视觉小说</p>

<p align="center"><a href="README.en.md">English</a></p>

Vintner 把你的游戏放进同一个游戏库，用合适的设置启动它们，并记录游玩时长。在 Linux 上，Windows 游戏通过 Proton 或 Wine 运行，版本下载、Prefix、字体和区域设置都由 Vintner 管理。

> 目前是 0.x 测试版。Linux 是主要平台；Windows 版通过了自动测试，但实际使用还不多，欢迎反馈问题。

## 功能

- **游戏库**：添加单个游戏、扫描文件夹，或从安装程序、压缩包和光盘镜像安装；支持收藏夹、标签和搜索
- **Steam**：导入已安装的 Steam 游戏和手动添加的非 Steam 游戏
- **游戏信息**：从 VNDB、Bangumi、Steam 和 SteamGridDB 获取封面、简介和标签，所有内容都可以自己修改
- **运行 Windows 游戏**（Linux）：下载和更新 GE-Proton、Proton-CachyOS 与 Wine，每个游戏使用独立或共享的 Prefix
- **Galgame**（Linux）：日文区域设置、中日文字体替换，以及常用依赖的模板
- **游玩时长**：自动记录，提供图表和日历，可以手动更正
- **存档备份**：查找存档，游戏结束后自动备份，可随时恢复
- **排查问题**：保存每次启动的日志，并指出常见的崩溃原因

Vintner 不会修改游戏目录里的文件，不附带任何游戏、字体或第三方密钥，也不收集数据。

## 安装

从[发布页面](https://github.com/Guang233/Vintner/releases)下载：

| 系统 | 文件 |
|---|---|
| Linux | `Vintner-x86_64.AppImage`，下载后赋予执行权限即可运行 |
| Windows 10 1809 及以上 | `…-setup.exe` 安装程序，或 `…-portable.zip` 便携版 |

仅支持 64 位 x86 处理器。Windows 版没有代码签名，首次运行时 SmartScreen 可能会提示，选择“更多信息”后可以继续运行。

## 从源码构建

需要 .NET 11 SDK。

```bash
git clone https://github.com/Guang233/Vintner.git
cd Vintner
dotnet run --project src/Vintner
dotnet test --solution Vintner.slnx
```

设计文档见 [docs](docs/README.md)，打包方法见 [packaging](packaging/README.md)。

## 反馈问题

请在 [Issues](https://github.com/Guang233/Vintner/issues) 中说明遇到的情况，并附上“设置 → 日志与诊断”中导出的诊断信息。如果只是某个 Proton 版本运行不了游戏，请先换一个版本试试。

## 许可证

[GPL-3.0-or-later](LICENSE)。所用第三方组件的许可证见发布文件中的 `THIRD-PARTY-NOTICES.txt`。
