# 05 路线图与里程碑

里程碑按“每一步都能端到端使用”划分。时间规划由维护者根据人力另定。

## M0 基础框架 ✅（2026-12-05 完成）

- 工程拆分（src/tests）、DI/Hosting、日志、设置、SQLite + EF Core 迁移；
- 平台抽象骨架、目录约定（XDG / LOCALAPPDATA）；
- 任务队列与任务面板；
- 本地化基础设施（resx、运行时切换、CJK 字体回退）；
- 接入 SukiUI（移除 Fluent2），按 [UI 设计](06-ui-design.md) 搭建窗口、侧边导航、主题与强调色；
- CI。

**交付**：可启动的空壳应用，切换语言/主题，任务面板可运行演示任务。

## M0.5 UI 可运行原型

- 以假数据 ViewModel 实现游戏库、详情、统计、设置的主要页面与自定义控件（CoverCard、CoverGrid、HeroBanner、LaunchButton）；
- 评审后将结论回写 UI 设计文档。

**交付**：可交互的界面原型；之后各里程碑在此基础上接入真实服务。

> 开发方式：UI 设计先行且独立；各里程碑先完成后端服务，再按设计实现/接入对应页面，前后端以 ViewModel 为边界；1.0 前统一打磨。

## M1 游戏库 + 原生游戏 + 计时（MVP 核心）

- FR-LIB-01/02/03/04/06/08；
- 类型识别、主程序识别（M01）；
- 启动管线（不含运行器）、配置继承、启动日志（M05）；
- Linux cgroup/标记扫描追踪、Windows Job Object 追踪；
- 会话记录、心跳、崩溃恢复（M08 §1）。

**交付**：在 Linux 与 Windows 上添加原生游戏、启动、准确计时。

## M2 转译运行（Linux 核心能力）

- 运行器发现、GE-Proton/Proton-CachyOS 下载安装、umu 管理（M02）；
- Prefix 生命周期、默认独立 Prefix、Prefix 工具（M03）；
- winetricks 依赖安装、区域设置（Linux）；
- 包装器（gamemode、MangoHud、gamescope）与 `%command%`。

**交付**：UC-01 在 Linux 上完整可用。（**MVP = M0 + M1 + M2 + M3 中的 P0 项**）

## M3 元数据

- VNDB、Steam 商店、SteamGridDB 提供者；凭据安全存储；
- 规范化、打分、候选确认、字段合并与锁定（M06）；
- 封面选择器、NSFW 策略。

**交付**：添加游戏后自动出现封面与信息；用户可编辑任何字段。

## M4 Steam 集成

- Steam 定位、扫描、过滤、一键导入/移除/同步（M07）；
- Steam 启动与追踪；
- Steam 时长读取、快照差分、三种口径（M08 §3）。

**交付**：UC-03 可用。

## M5 安装与 galgame 特化

- 安装程序流程与快照差分、压缩包（编码检测）（M04）；
- 字体库与字体替换、Prefix 模板（Galgame）；
- Windows 转区包装器（Locale Emulator）；
- Bangumi、IGDB 提供者；
- 从 Steam 非 Steam 游戏迁移。

**交付**：UC-02 可用。

## M6 1.0 打磨

- 数据看板（M08 §4）；
- 收藏夹/智能收藏夹、批量添加、快捷方式、命令行与单实例；
- Wine 运行器与组件管理（DXVK/VKD3D-Proton）；
- 首次启动向导；导入导出；
- zh-Hans、ja 翻译完成，接入 Weblate；
- 兼容性矩阵全量测试，发布 1.0。

## 1.0 之后（P2 / TODO）

| 项 | 说明 |
|---|---|
| 其他游戏平台 | Heroic（Epic/GOG/Amazon）、Lutris、itch.io、GOG Galaxy（Windows）库的导入与启动 |
| 存档备份 | 集成 Ludusavi（基于 PCGamingWiki 的存档位置数据库） |
| 外部启动检测 | 对非 Steam 游戏按安装目录匹配 |
| 前台时长 | 仅统计窗口处于前台的时间（Windows 可行；Linux Wayland 下无通用方案，需调研） |
| 光盘镜像安装 | M04 §5 |
| Prefix 快照/备份 | M03 §11 |
| 更多元数据源 | DLsite、ErogameScape、PCGamingWiki |
| 大屏/手柄模式 | 手柄导航的全屏界面 |
| 拼音/罗马字搜索 | M01 §3 |
| RTL 语言正式支持 | M09 §4 |

## 风险与对策

| 风险 | 影响 | 对策 |
|---|---|---|
| Steam/Proton/umu 文件格式与行为变化 | 发现、追踪失效 | 数据驱动的规则 + 多重兜底 + 兼容性测试 |
| 元数据接口限流或变更（尤其非官方接口） | 匹配失败 | 缓存、限流、提供者隔离，单个失效不影响整体 |
| 进程追踪在特殊环境下失效（无 systemd、容器清空环境） | 计时不准 | 多种追踪方式，日志标注所用方式，提供手动修正会话 |
| locale/字体等需 root 或外部资源 | 转区失败 | 清晰的可修复提示，不自动执行特权操作 |
| 单人维护工作量大 | 进度延迟 | 严格按里程碑交付，P2 项开放给社区贡献 |
