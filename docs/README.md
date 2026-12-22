# Vintner 开发文档

> 文档语言：简体中文（便于开发）｜ 软件本身面向全球用户，支持多语言，见 [国际化与本地化](modules/09-i18n.md)

## 文档索引

| 编号 | 文档 | 内容 | 主要读者 |
|---|---|---|---|
| 01 | [软件需求规格说明书](01-requirements.md) | 产品定位、用户、功能需求（FR）、非功能需求（NFR）、范围边界 | 全体 |
| 02 | [总体架构设计](02-architecture.md) | 技术选型、分层与工程结构、平台抽象、横切关注点、目录约定 | 开发 |
| 03 | [数据模型设计](03-data-model.md) | 实体与关系、配置继承模型、存储布局、迁移策略 | 开发 |
| 04 | [开发规范](04-development-guide.md) | 代码规范、分支与提交、测试、发布流程 | 开发 |
| 05 | [路线图与里程碑](05-roadmap.md) | 版本规划、里程碑交付物、TODO 列表 | 全体 |
| 06 | [UI/UX 设计](06-ui-design.md) | 设计原则、视觉语言（液滴 + 浮岛）、信息架构、页面与交互、组件与动效 | 全体 |

### 模块设计

| 编号 | 模块 | 对应需求 |
|---|---|---|
| M01 | [游戏库与游戏添加](modules/01-library.md) | 基础游戏库、添加游戏、分类/标签/收藏夹 |
| M02 | [运行器管理（Proton / Wine）](modules/02-runners.md) | Proton/Wine 版本管理、组件（DXVK/VKD3D）管理 |
| M03 | [Prefix 与运行环境管理](modules/03-prefix.md) | Prefix 生命周期、依赖、字体、区域设置 |
| M04 | [游戏安装](modules/04-installation.md) | 安装程序、压缩包、光盘镜像、主程序识别 |
| M05 | [游戏启动与进程追踪](modules/05-launch-and-tracking.md) | 启动管线、自定义参数、进程生命周期 |
| M06 | [元数据获取与匹配](modules/06-metadata.md) | 自动获取信息、匹配算法、用户自定义信息 |
| M07 | [Steam 集成](modules/07-steam.md) | 一键导入 Steam 游戏、Steam 启动、Steam 时长 |
| M08 | [游玩时长统计与数据看板](modules/08-playtime.md) | 会话记录、统计口径、看板 |
| M09 | [国际化与本地化](modules/09-i18n.md) | 界面多语言、元数据语言、字体回退 |
| M10 | [存档备份](modules/10-saves.md) | 查找、备份、恢复存档 |

## 推荐阅读顺序

1. 先读 01 了解“做什么”和“不做什么”；
2. 读 02、03 了解整体结构与数据；
3. 按开发任务阅读对应模块文档；M05（启动与追踪）是多个模块的交汇点，建议所有开发者阅读。

## 术语表

| 术语 | 说明 |
|---|---|
| **游戏（Game）** | Vintner 库中的一个条目，对应一个可启动的游戏 |
| **游戏类型（GameKind）** | `Native`（原生）、`Translated`（需转译，仅 Linux）、`Steam`（由 Steam 管理） |
| **运行器（Runner）** | 让 Windows 程序在 Linux 上运行的兼容层，分为 Proton 与 Wine 两类 |
| **Proton** | Valve 基于 Wine 的兼容层，内含 DXVK、VKD3D-Proton 等；常见分支有 GE-Proton、Proton-CachyOS |
| **umu-launcher（umu）** | 在 Steam 之外运行 Proton 的统一启动器，会在 Steam Linux Runtime 容器中运行游戏 |
| **Wine** | Windows 兼容层本体；系统 Wine、Kron4ek 等构建 |
| **组件（Component）** | 可安装到 Wine Prefix 的翻译层，如 DXVK、VKD3D-Proton、DXVK-NVAPI |
| **Prefix（前缀）** | 一个独立的“虚拟 Windows 环境”目录（含 `drive_c` 与注册表） |
| **包装器（Wrapper）** | 套在启动命令外层的程序，如 `gamemoderun`、`mangohud`、`gamescope`、Locale Emulator |
| **启动项（LaunchProfile）** | 一个游戏的一种启动方式（主程序、设置程序等），一个游戏可有多个 |
| **会话（Session）** | 一次从启动到完全退出的游玩记录，时长统计的最小单位 |
| **元数据提供者（Provider）** | 外部信息源，如 VNDB、Bangumi、Steam、IGDB、SteamGridDB |
| **转区** | 以指定区域设置（通常为日语）运行程序，避免乱码 |
| **AppID** | Steam 应用 ID |
